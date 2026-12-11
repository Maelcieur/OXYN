using System.Runtime.InteropServices;

namespace Oxyn.ConsoleMode.Cheats;

/// <summary>
/// Chemin de pointeurs vers une valeur : p = [main + MainOffset], puis p = [p + Offsets[i]] pour chaque décalage
/// sauf le dernier, et l'adresse de la valeur = p + dernier décalage. Le jeu le reconstruit à chaque lancement :
/// le code reste valable même quand la valeur change de place dans le tas.
/// </summary>
public sealed class PointerChain
{
    public long MainOffset { get; set; }
    public long[] Offsets { get; set; } = Array.Empty<long>();

    public int Depth => Offsets.Length;

    /// <summary>Forme lisible (« main+1A2B30 > 48 > 10 »), aussi clé de doublon.</summary>
    public override string ToString() => $"main+{MainOffset:X}" + string.Concat(Offsets.Select(o => $" > {o:X}"));
}

/// <summary>
/// Recherche de pointeurs (comme le « Pointer Search » d'EdiZon) dans la mémoire du jeu émulé : on part de l'adresse
/// de la valeur et on remonte, niveau par niveau, les cases qui pointent un peu avant (décalage ≤ 0x1000), jusqu'à
/// une case du code du jeu (main et modules suivants), fixe d'un lancement à l'autre (64 Mio permis au 1er niveau). Chaque niveau relit toute la
/// mémoire du jeu (en parallèle).
/// </summary>
public static class PointerScanner
{
    public const int MaxDepth = 4;
    public const long MaxOffset = 0x1000;
    /// <summary>
    /// Les pointeurs peuvent porter une étiquette dans l'octet du haut (ignorée par le processeur, « TBI ») :
    /// ex. 0x8000002185A00010 = 0x2185A00010. On compare et on suit les pointeurs sans cet octet.
    /// </summary>
    public const long PointerMask = 0x00FF_FFFF_FFFF_FFFF;
    /// <summary>Décalage permis au 1er niveau : la valeur est souvent loin dans un grand objet ou un tableau (le sac...).</summary>
    public const long FirstMaxOffset = 0x400_0000;
    /// <summary>Adresses gardées par niveau pour le niveau suivant (les plus petits décalages d'abord).</summary>
    public const int MaxNodes = 10000;
    public const int MaxChains = 64;
    private const int MaxHitsPerLevel = 2_000_000, MaxRoots = 100_000, Chunk = 4 << 20;

    /// <summary>Lecture dans l'émulateur : adresse, tampon, longueur (ProcessMemory.Read).</summary>
    public delegate bool HostReader(long hostAddr, byte[] buffer, int length);

    private readonly record struct Node(long Addr, int Parent, long Offset);

    /// <summary>
    /// Chemins vers l'une des <paramref name="targets"/> (adresses de la Switch), les plus courts et aux plus petits
    /// décalages d'abord ; chacun est vérifié à la fin (il mène bien à sa cible). Liste vide si rien.
    /// </summary>
    public static List<PointerChain> Scan(HostReader read, GuestMemory guest, LoadedProgram program, IReadOnlyList<long> targets,
        Action<double>? progress, CancellationToken ct, int maxDepth = MaxDepth, long firstMaxOffset = FirstMaxOffset, int maxChains = MaxChains)
    {
        targets = targets.Where(t => guest.IsMapped(t)).Distinct().ToList();
        if (targets.Count == 0 || guest.CodeCluster(program.MainBase, program.MainSize) is not { } code) return new();
        var rootStart = program.MainBase;
        var rootEnd = code.End;
        var levels = new List<Node[]> { targets.Select(t => new Node(t, -1, 0)).ToArray() };
        var roots = new List<(int Level, Node Hit)>();
        var totalBytes = Math.Max(1, guest.Mapped.Sum(r => r.End - r.Start));
        for (var level = 1; level <= maxDepth; level++)
        {
            var current = levels[level - 1];
            if (current.Length == 0) break;
            var (hits, levelRoots) = ScanLevel(read, guest, current, level == 1 ? firstMaxOffset : MaxOffset, rootStart, rootEnd, totalBytes,
                p => progress?.Invoke((level - 1 + p) / maxDepth), ct);
            roots.AddRange(levelRoots.Select(h => (level, h)));
            if (roots.Count >= maxChains * 4 || level == maxDepth) break;
            // Niveau suivant : une seule fois chaque adresse, les plus petits décalages d'abord.
            levels.Add(hits.OrderBy(h => h.Offset).DistinctBy(h => h.Addr).Take(MaxNodes).ToArray());
        }
        progress?.Invoke(1);
        var chains = roots
            .Select(r => Build(r.Level, r.Hit, levels, program.MainBase))
            // Petit dernier décalage d'abord (un champ d'objet) : un grand décalage dans un énorme bloc est moins sûr
            // (Pokopia : « main+34713C8 > 20 > 16E1C » tient d'un lancement à l'autre, « main+35C93C8 > 41FD24 » pas toujours).
            .OrderBy(c => c.Offsets[^1]).ThenBy(c => c.Depth).ThenBy(c => c.Offsets.Sum())
            .DistinctBy(c => c.ToString())
            .Take(maxChains * 4)
            .ToList();
        var targetSet = targets.ToHashSet();
        return chains.Where(c => Resolve(read, guest, program, c) is { } a && targetSet.Contains(a)).Take(maxChains).ToList();
    }

    private static (List<Node> Hits, List<Node> Roots) ScanLevel(HostReader read, GuestMemory guest, Node[] current, long maxOffset,
        long rootStart, long rootEnd, long totalBytes, Action<double> progress, CancellationToken ct)
    {
        var order = Enumerable.Range(0, current.Length).OrderBy(i => current[i].Addr).ToArray();
        var sorted = order.Select(i => current[i].Addr).ToArray();
        var lo = sorted[0] - maxOffset;
        var hi = sorted[^1];
        var chunks = guest.Mapped.SelectMany(r => Split(r.Start, r.End)).ToList();
        var hits = new List<Node>();
        var roots = new List<Node>();
        var hitCount = 0;
        long done = 0;
        var gate = new object();
        Parallel.ForEach(chunks, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
            () => (Buf: new byte[Chunk], Hits: new List<Node>(), Roots: new List<Node>()),
            (c, _, local) =>
            {
                var len = (int)(c.End - c.Start);
                if (read(guest.Base + c.Start, local.Buf, len))
                {
                    var words = MemoryMarshal.Cast<byte, long>(local.Buf.AsSpan(0, len));
                    for (var i = 0; i < words.Length; i++)
                    {
                        var v = words[i] & PointerMask;
                        // Un pointeur vers un objet est aligné : les valeurs impaires sont des données qui tombent près par hasard.
                        if ((v & 7) != 0 || v < lo || v > hi) continue;
                        var k = Array.BinarySearch(sorted, v);
                        if (k < 0) k = ~k;
                        if (k >= sorted.Length || sorted[k] - v > maxOffset) continue;
                        var src = c.Start + i * 8L;
                        if (src == sorted[k]) continue;
                        var node = new Node(src, order[k], sorted[k] - v);
                        if (src >= rootStart && src < rootEnd) { if (local.Roots.Count < MaxRoots) local.Roots.Add(node); }
                        else if (Interlocked.Increment(ref hitCount) <= MaxHitsPerLevel) local.Hits.Add(node);
                    }
                }
                var d = Interlocked.Add(ref done, len);
                progress(d / (double)totalBytes);
                return local;
            },
            local =>
            {
                lock (gate)
                {
                    hits.AddRange(local.Hits);
                    roots.AddRange(local.Roots);
                }
            });
        return (hits, roots);
    }

    private static IEnumerable<(long Start, long End)> Split(long start, long end)
    {
        start = (start + 7) & ~7L;
        for (var a = start; a < end; a += Chunk) yield return (a, Math.Min(end, a + Chunk) & ~7L);
    }

    /// <summary>Chemin depuis la racine : décalage de la case racine, puis ceux de chaque niveau jusqu'à la cible.</summary>
    private static PointerChain Build(int level, Node hit, List<Node[]> levels, long mainBase)
    {
        var offsets = new List<long> { hit.Offset };
        var node = levels[level - 1][hit.Parent];
        for (var l = level - 1; l >= 1; l--)
        {
            offsets.Add(node.Offset);
            node = levels[l - 1][node.Parent];
        }
        return new PointerChain { MainOffset = hit.Addr - mainBase, Offsets = offsets.ToArray() };
    }

    /// <summary>Adresse (de la Switch) où mène le chemin maintenant ; null si un pointeur sort de la mémoire du jeu.</summary>
    public static long? Resolve(HostReader read, GuestMemory guest, LoadedProgram program, PointerChain chain)
    {
        if (chain.Depth == 0) return null;
        var buf = new byte[8];
        long? Deref(long at) => guest.IsMapped(at, 8) && read(guest.Base + at, buf, 8) ? BitConverter.ToInt64(buf, 0) & PointerMask : null;
        if (Deref(program.MainBase + chain.MainOffset) is not { } p) return null;
        for (var i = 0; i < chain.Depth - 1; i++)
            if (Deref(p + chain.Offsets[i]) is { } next) p = next;
            else return null;
        return p + chain.Offsets[^1];
    }
}
