using System.Buffers.Binary;
using System.IO;
using System.Text.RegularExpressions;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode.Cheats;

/// <summary>Programme lancé par l'émulateur, lu dans son journal : identifiant, version (build ID), module « main ».</summary>
public sealed record LoadedProgram(string TitleId, string BuildId, long MainBase, long MainSize)
{
    public bool InMain(long guest) => guest >= MainBase && guest < MainBase + MainSize;
}

/// <summary>
/// Mémoire de la Switch émulée telle que la voit l'émulateur (famille yuzu : Lichii, Eden, Citron... avec « fastmem ») :
/// une réservation de 2^39 octets qui EST l'espace d'adresses du jeu (pages du jeu projetées dedans), à côté d'une vue
/// sur la RAM physique (4 Gio sur Switch 1, 14 Gio sur Switch 2) qui peut lui être collée ou non.
/// Adresse de la Switch = adresse dans l'émulateur − <see cref="Base"/>.
/// </summary>
public sealed class GuestMemory
{
    public const long AddressSpace = 1L << 39;
    private const long MinRam = 1L << 30, ClusterGap = 16L << 20, MinHeap = 64L << 20, MaxBelowMain = 256L << 20;

    /// <summary>Plages engagées, en adresses de la Switch, triées.</summary>
    private readonly List<(long Start, long End)> _mapped;

    public long Base { get; }

    private GuestMemory(long @base, List<(long, long)> mapped) { Base = @base; _mapped = mapped; }

    /// <summary>Repère l'espace d'adresses du jeu ; null si l'émulateur n'est pas organisé ainsi (fastmem coupé...).</summary>
    /// <remarks>
    /// La base déduite de la disposition peut être décalée (une petite zone de l'émulateur se glisse parfois entre sa RAM
    /// et l'espace du jeu). On la recale sur l'en-tête du programme : mot 1 = position de « MOD0 », puis la signature
    /// « MOD0 ». S'il n'est pas à sa place, on le cherche page par page à ±16 Mio autour de « main » (le plus proche gagne).
    /// Faute d'en-tête lisible (début de « main » pas projeté), la base de la disposition est gardée.
    /// </remarks>
    public static GuestMemory? Find(ProcessMemory mem, LoadedProgram program)
    {
        GuestMemory? unverified = null;
        foreach (var g in Candidates(mem.AllRegions(), program.MainBase, program.MainSize))
        {
            if (HasHeader(mem, g.Base + program.MainBase, program.MainSize)) return g;
            const long window = 16L << 20;
            long? best = null;
            foreach (var (s, e) in g._mapped)
            {
                var from = Math.Max(s, program.MainBase - window) & ~0xFFFL;
                var to = Math.Min(e, program.MainBase + window);
                for (var page = from; page < to; page += 0x1000)
                    if ((best == null || Math.Abs(page - program.MainBase) < Math.Abs(best.Value)) && HasHeader(mem, g.Base + page, program.MainSize))
                        best = page - program.MainBase;
            }
            if (best is { } delta) return g.Shifted(delta);
            unverified ??= g;
        }
        return unverified;
    }

    /// <summary>En-tête d'un module chargé à <paramref name="host"/> (adresse dans l'émulateur).</summary>
    private static bool HasHeader(ProcessMemory mem, long host, long maxSize)
    {
        var buf = new byte[8];
        if (!mem.Read(host, buf, 8)) return false;
        var mod0 = BitConverter.ToUInt32(buf, 4);
        return mod0 >= 8 && mod0 < Math.Min(maxSize, 0x100000) && (mod0 & 3) == 0 && mem.Read(host + mod0, buf, 4)
            && buf[0] == 'M' && buf[1] == 'O' && buf[2] == 'D' && buf[3] == '0';
    }

    /// <summary>Même mémoire, base décalée de <paramref name="delta"/> (adresses de la Switch recalculées).</summary>
    public GuestMemory Shifted(long delta) =>
        new(Base + delta, _mapped.Select(x => (x.Start - delta, x.End - delta)).ToList());

    public static GuestMemory? FromRegions(IReadOnlyList<MemInfo> regions, long mainBase, long mainSize) =>
        Candidates(regions, mainBase, mainSize).FirstOrDefault();

    /// <summary>Toutes les bases qui passent les tests de disposition, dans l'ordre des adresses.</summary>
    public static IEnumerable<GuestMemory> Candidates(IReadOnlyList<MemInfo> regions, long mainBase, long mainSize)
    {
        var i = 0;
        while (i < regions.Count)
        {
            if (regions[i].State == MemState.Free) { i++; continue; }
            var k = i + 1;
            while (k < regions.Count && regions[k].State != MemState.Free && regions[k].Base == regions[k - 1].End) k++;
            var runEnd = regions[k - 1].End;
            if (runEnd - regions[i].Base >= AddressSpace)
            {
                var candidates = new List<long> { regions[i].Base };
                for (var j = i; j < k; j++)
                {
                    var r = regions[j];
                    if (r.State != MemState.Committed || !r.Mapped || r.Base != r.AllocationBase) continue;
                    var end = r.End;
                    while (j + 1 < k && regions[j + 1].AllocationBase == r.AllocationBase) end = regions[++j].End;
                    if (end - r.Base >= MinRam) candidates.Add(end);
                }
                // Début d'une grande zone réservée (le bas, vide, de l'espace du jeu) : quand une autre allocation de
                // l'émulateur est collée devant.
                for (var j = i; j < k; j++)
                    if (regions[j].State == MemState.Reserved && regions[j].Base == regions[j].AllocationBase && regions[j].Size >= MinRam)
                        candidates.Add(regions[j].Base);
                foreach (var vbase in candidates.Distinct().Order().Where(c => c + AddressSpace <= runEnd))
                {
                    var mapped = new List<(long, long)>();
                    long below = 0;
                    for (var m = i; m < k; m++)
                    {
                        var r = regions[m];
                        if (r.State != MemState.Committed || r.End <= vbase || r.Base >= vbase + AddressSpace) continue;
                        var s = Math.Max(r.Base, vbase) - vbase;
                        var e = Math.Min(r.End, vbase + AddressSpace) - vbase;
                        mapped.Add((s, e));
                        if (s < mainBase) below += Math.Min(e, mainBase) - s;
                    }
                    if (below <= MaxBelowMain && mapped.Any(x => x.Item1 < mainBase + mainSize && x.Item2 > mainBase))
                        yield return new GuestMemory(vbase, mapped);
                }
            }
            i = k;
        }
    }

    /// <summary>Adresse de la Switch d'une adresse de l'émulateur ; null hors de l'espace du jeu (copie dans la RAM physique...).</summary>
    public long? ToGuest(long host)
    {
        var g = host - Base;
        if (g < 0 || g >= AddressSpace) return null;
        return _mapped.Any(x => g >= x.Start && g < x.End) ? g : null;
    }

    /// <summary>Plages engagées de l'espace du jeu (adresses de la Switch), triées.</summary>
    public IReadOnlyList<(long Start, long End)> Mapped => _mapped;

    public bool IsMapped(long guest, int length = 1) => _mapped.Any(x => guest >= x.Start && guest + length <= x.End);

    /// <summary>
    /// Bloc engagé qui contient <paramref name="guest"/> (plages voisines à moins de 16 Mio regroupées) et sa taille
    /// réellement engagée ; null si l'adresse n'est dans aucun bloc.
    /// </summary>
    public (long Start, long End, long Committed)? ClusterOf(long guest)
    {
        var i = 0;
        while (i < _mapped.Count)
        {
            var start = _mapped[i].Start;
            var end = _mapped[i].End;
            var total = end - start;
            var j = i + 1;
            while (j < _mapped.Count && _mapped[j].Start - end <= ClusterGap)
            {
                total += _mapped[j].End - _mapped[j].Start;
                end = _mapped[j].End;
                j++;
            }
            if (guest >= start && guest < end) return (start, end, total);
            if (start > guest) return null;
            i = j;
        }
        return null;
    }

    /// <summary>
    /// Bloc du code du jeu : celui qui chevauche « main » (main, puis les autres modules chargés à la suite). Son début
    /// exécutable n'est pas projeté : on cherche la première plage engagée dans main.
    /// </summary>
    public (long Start, long End)? CodeCluster(long mainBase, long mainSize)
    {
        foreach (var (s, e) in _mapped)
            if (s < mainBase + mainSize && e > mainBase)
                return ClusterOf(Math.Max(s, mainBase)) is { } c ? (c.Start, c.End) : null;
        return null;
    }

    /// <summary>
    /// Début du tas (heap) si <paramref name="guest"/> y est : le tas est un grand bloc engagé (64 Mio au moins, petits
    /// trous tolérés) qui commence au début de sa région, la base des codes « heap » d'Atmosphère. Le bloc du code du jeu
    /// (qui chevauche « main ») n'en est pas un.
    /// </summary>
    public long? HeapBase(long guest, long mainBase, long mainSize) =>
        ClusterOf(guest) is { } c && c.Committed >= MinHeap && !(c.Start < mainBase + mainSize && c.End > mainBase) ? c.Start : null;
}

/// <summary>
/// Crée un code Atmosphère (comme EdiZon) à partir d'une valeur trouvée par la recherche : chaque adresse est traduite
/// en décalage depuis le module « main » (région 0) ou le tas (région 1), puis écrite « 0TMR00AA AAAAAAAA VVVVVVVV »
/// (écriture de la valeur à chaque image, donc bloquée).
/// </summary>
public static class CheatCodeMaker
{
    /// <summary>Lignes au plus par code (le jeu garde parfois plusieurs copies de la valeur).</summary>
    public const int MaxLines = 8;

    private static readonly Regex TitleRx = new(@"(?:title_id=|resolved to |ProgramID 0x)(0[14]00[0-9A-Fa-f]{12})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex MainBuildRx = new(@"build_id=([0-9A-Fa-f]{16,64}),?\s*name=main\b|name=main\b.*?build_id=([0-9A-Fa-f]{16,64})", RegexOptions.Compiled);
    private static readonly Regex MainLoadedRx = new(@"Module main loaded at 0x([0-9A-Fa-f]+) \(size 0x([0-9A-Fa-f]+)\)", RegexOptions.Compiled);

    /// <summary>Résultat : le code (null si aucune adresse traduisible) ; <paramref name="Heap"/> : au moins une ligne dans le tas.</summary>
    public sealed record Result(CheatCode? Code, bool Heap);

    /// <summary>Ligne de code « écrire une valeur » : région 0 = main, 1 = tas ; largeur 1, 2 ou 4 octets (décimal : 4).</summary>
    public static string Line(int region, long offset, CheatType type, double value)
    {
        var bytes = CheatValue.Encode(value, type);
        var word = new byte[4];
        bytes.CopyTo(word, 0);
        var v = BinaryPrimitives.ReadUInt32LittleEndian(word);
        return $"0{bytes.Length}{region}000{(offset >> 32) & 0xFF:X2} {offset & 0xFFFFFFFF:X8} {v:X8}";
    }

    /// <summary>
    /// Code à pointeurs (registre F) : « 580F00AA » charge [main + racine], « 580F10AA » suit chaque pointeur,
    /// « 780F0000 » ajoute le dernier décalage, « 6T0F0000 » écrit la valeur à l'adresse obtenue. Après chaque lecture,
    /// « 985FF100 » efface l'étiquette de l'octet du haut (pointeurs étiquetés, voir <see cref="PointerScanner.PointerMask"/>).
    /// </summary>
    public static CheatCode CreatePointer(string name, PointerChain chain, CheatType type, double value) =>
        CreatePointers(name, new[] { chain }, type, value);

    /// <summary>
    /// Code à pointeurs qui écrit dans plusieurs copies de la valeur, un chemin par copie (Pokopia garde la quantité
    /// d'un objet à deux endroits : une seule copie modifiée ne change rien).
    /// </summary>
    public static CheatCode CreatePointers(string name, IReadOnlyList<PointerChain> chains, CheatType type, double value)
    {
        static string Addr(long a) => $"{(a >> 32) & 0xFF:X2} {a & 0xFFFFFFFF:X8}";
        const string untag = "985FF100 00FFFFFF FFFFFFFF";
        var bytes = CheatValue.Encode(value, type);
        var word = new byte[4];
        bytes.CopyTo(word, 0);
        var lines = new List<string>();
        foreach (var chain in chains)
        {
            lines.Add("580F00" + Addr(chain.MainOffset));
            lines.Add(untag);
            for (var i = 0; i < chain.Depth - 1; i++)
            {
                lines.Add("580F10" + Addr(chain.Offsets[i]));
                lines.Add(untag);
            }
            if (chain.Offsets[^1] != 0) lines.Add($"780F0000 {chain.Offsets[^1] & 0xFFFFFFFF:X8}");
            lines.Add($"6{bytes.Length}0F0000 00000000 {BinaryPrimitives.ReadUInt32LittleEndian(word):X8}");
        }
        return new CheatCode { Name = name, Body = $"[{name}]\n{string.Join("\n", lines)}\n", Source = "créé", Enabled = true };
    }

    /// <summary>
    /// Code direct. <paramref name="allowHeap"/> : ajoute aussi les adresses du tas (région 1) ; à éviter dans un code
    /// installé, la valeur pouvant changer de place à la relance (le code écrirait alors sur autre chose).
    /// </summary>
    public static Result Create(string name, IEnumerable<(long Addr, CheatType Type)> hostAddresses, double value, GuestMemory guest, LoadedProgram program, bool allowHeap = false)
    {
        var lines = new List<string>();
        var seen = new HashSet<long>();
        var heap = false;
        foreach (var (addr, type) in hostAddresses)
        {
            if (guest.ToGuest(addr) is not { } g || !seen.Add(g)) continue;
            if (program.InMain(g)) lines.Add(Line(0, g - program.MainBase, type, value));
            else if (allowHeap && guest.HeapBase(g, program.MainBase, program.MainSize) is { } hb) { lines.Add(Line(1, g - hb, type, value)); heap = true; }
            if (lines.Count >= MaxLines) break;
        }
        if (lines.Count == 0) return new(null, false);
        var body = $"[{name}]\n{string.Join("\n", lines)}\n";
        return new(new CheatCode { Name = name, Body = body, Source = "créé", Enabled = true }, heap);
    }

    /// <summary>
    /// Copie lisible des codes créés du jeu, au format Atmosphère : &lt;données OXYN&gt;\codes-crees\&lt;TitleID&gt;\&lt;BuildID&gt;.txt
    /// (le même fichier que /atmosphere/contents/&lt;TitleID&gt;/cheats/ sur une vraie Switch). Null si l'écriture échoue.
    /// </summary>
    public static string? Export(string titleId, GameCheatCodes game)
    {
        if (string.IsNullOrWhiteSpace(game.BuildId)) return null;
        try
        {
            var dir = Path.Combine(AppPaths.DataDir, "codes-crees", titleId.ToUpperInvariant());
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, game.BuildId.ToUpperInvariant() + ".txt");
            var bodies = game.Codes.Where(c => c.Source == "créé").Select(c => c.Body.TrimEnd('\n'));
            File.WriteAllText(file, string.Join("\n\n", bodies) + "\n", new System.Text.UTF8Encoding(false));
            return file;
        }
        catch (Exception ex)
        {
            Log.Warn("Triches : copie texte des codes créés impossible", ex);
            return null;
        }
    }

    /// <summary>
    /// Dernier programme du jeu lancé, d'après les journaux de l'émulateur. Les jeux à plusieurs programmes (compilations)
    /// ont des identifiants voisins : seuls les 13 premiers chiffres doivent correspondre.
    /// </summary>
    public static LoadedProgram? FindLoadedProgram(string titleId)
    {
        var logs = PlayTimeSources.YuzuDirs()
            .Select(d => Path.Combine(d, "log"))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.txt"))
            .OrderByDescending(File.GetLastWriteTimeUtc);
        foreach (var log in logs)
        {
            try
            {
                using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                var found = ParseLoadedPrograms(sr.ReadToEnd()).LastOrDefault(p => SameGame(p.TitleId, titleId));
                if (found != null) return found;
            }
            catch (Exception ex) { Log.WarnOnce("cheat-log-" + log, "Journal de l'émulateur illisible", ex); }
        }
        return null;
    }

    public static bool SameGame(string a, string b) =>
        a.Length == 16 && b.Length == 16 && string.Compare(a, 0, b, 0, 13, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>Programmes chargés dans un journal, dans l'ordre : le titre et le build ID précèdent la ligne « Module main loaded ».</summary>
    public static List<LoadedProgram> ParseLoadedPrograms(string log)
    {
        var list = new List<LoadedProgram>();
        string? title = null, build = null;
        foreach (var line in log.Split('\n'))
        {
            if (TitleRx.Match(line) is { Success: true } t) title = t.Groups[1].Value.ToUpperInvariant();
            if (MainBuildRx.Match(line) is { Success: true } b)
                build = (b.Groups[1].Success ? b.Groups[1].Value : b.Groups[2].Value)[..16].ToUpperInvariant();
            if (MainLoadedRx.Match(line) is { Success: true } m && title != null && build != null)
            {
                list.Add(new LoadedProgram(title, build, Convert.ToInt64(m.Groups[1].Value, 16), Convert.ToInt64(m.Groups[2].Value, 16)));
                build = null;
            }
        }
        return list;
    }
}
