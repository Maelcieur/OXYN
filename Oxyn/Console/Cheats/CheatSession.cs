using System.IO;
using System.Text.Json;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode.Cheats;

/// <summary>
/// Position d'une valeur, retrouvable au lancement suivant : décalage dans l'allocation de l'émulateur qui a la même
/// taille (la mémoire de la console émulée), l'adresse brute changeant à chaque lancement.
/// </summary>
/// <paramref name="Fingerprint"/> : empreinte en hexadécimal (16 octets avant + 16 après), voir <see cref="CheatFingerprint"/>.
public sealed record CheatLocation(long AllocationSize, long Offset, CheatType Type, string? Fingerprint = null);

/// <summary>Valeur nommée d'un jeu (« Bombes »...) enregistrée dans console-cheats.json.</summary>
public sealed class SavedCheat
{
    public string Name { get; set; } = "";
    public List<CheatLocation> Locations { get; set; } = new();
    /// <summary>Chemins de pointeurs trouvés pour cette valeur (meilleur d'abord), filtrés à chaque nouvelle vérification.</summary>
    public List<PointerChain>? Pointers { get; set; }
    /// <summary>Processus de l'émulateur où les chemins ont été trouvés ou vérifiés : un autre = le jeu a été relancé.</summary>
    public int PointersPid { get; set; }
    /// <summary>Lancements où les chemins ont été vérifiés (les chemins morts sont alors retirés).</summary>
    public int PointersChecks { get; set; }
    /// <summary>Dernière valeur choisie : proposée à la prochaine saisie (valider suffit pour la remettre).</summary>
    public double? LastSet { get; set; }
}

/// <summary>console-cheats.json : valeurs trouvées, par identifiant de jeu.</summary>
public sealed class CheatStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _file;
    private Dictionary<string, List<SavedCheat>> _games = new();

    public CheatStore(string? file = null)
    {
        _file = file ?? Path.Combine(AppPaths.DataDir, "console-cheats.json");
        try
        {
            if (File.Exists(_file)) _games = JsonSerializer.Deserialize<Dictionary<string, List<SavedCheat>>>(File.ReadAllText(_file)) ?? new();
        }
        catch (Exception ex)
        {
            Log.Warn("Triches du Mode console illisibles", ex);
            JsonFile.KeepCorruptCopy(_file);
            _games = new();
        }
    }

    public List<SavedCheat> For(string gameId) => _games.TryGetValue(gameId, out var l) ? l : _games[gameId] = new();

    private readonly object _saveGate = new();

    /// <summary>Écrit le fichier (un seul à la fois : il peut être appelé depuis plusieurs fils).</summary>
    public void Save()
    {
        lock (_saveGate)
        try
        {
            // Les jeux sans valeur ne sont pas écrits, mais restent dans _games : une session garde la référence de
            // sa liste (For) et y ajoutera les prochaines valeurs (sinon elles seraient perdues à l'enregistrement).
            var toWrite = _games.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(toWrite, Json));
            File.Move(tmp, _file, true);
        }
        catch (Exception ex)
        {
            Log.Warn("Enregistrement des triches impossible", ex);
        }
    }
}

/// <summary>Valeur enregistrée retrouvée dans l'émulateur en cours (adresses de ce lancement).</summary>
public sealed class LiveCheat
{
    public LiveCheat(SavedCheat saved, List<(long Addr, CheatType Type)> addresses) { Saved = saved; Addresses = addresses; }
    public SavedCheat Saved { get; }
    /// <summary>Adresses de ce lancement ; remplacées à chaque lecture pour une valeur suivie par ses chemins.</summary>
    public List<(long Addr, CheatType Type)> Addresses { get; set; }
    public string Name => Saved.Name;
    public bool Found => Addresses.Count > 0;
    /// <summary>Retrouvée par ses chemins de pointeurs (suivis à chaque lecture / écriture).</summary>
    public bool ByPointers => Saved.Pointers is { Count: > 0 };
}

/// <summary>
/// Triches d'un jeu lancé dans un émulateur : valeurs enregistrées (lues / modifiées en direct, une écriture par
/// demande : rien n'est jamais écrit en continu) et recherche en cours.
/// </summary>
public sealed class CheatSession : IDisposable
{
    public static readonly string[] Names =
    {
        "Vies", "Cœurs / santé", "Bombes", "Flèches", "Rubis / argent", "Munitions", "Objets", "Clés",
        "Magie / énergie", "Score", "Niveau", "Expérience", "Temps", "Autre valeur",
    };

    private readonly CheatStore _store;
    private readonly ProcessMemory _mem;
    private readonly List<SavedCheat> _saved;
    private readonly object _gate = new();
    private Dictionary<long, List<long>> _allocBySize = new();

    public string GameId { get; }
    private readonly string? _titleId;
    public int Pid => _mem.Pid;
    public List<LiveCheat> Cheats { get; } = new();
    public CheatSearch? Search { get; private set; }
    public long LastSearchValue { get; private set; }

    /// <param name="titleId">Identifiant Switch du jeu : permet de suivre les valeurs par leurs chemins de pointeurs.</param>
    public CheatSession(int pid, string gameId, CheatStore? store = null, string? titleId = null)
    {
        GameId = gameId;
        _titleId = titleId;
        _store = store ?? new CheatStore();
        _mem = new ProcessMemory(pid);
        _saved = _store.For(gameId);
        try { Resolve(); }
        catch { _mem.Dispose(); throw; }   // sinon le handle du processus resterait ouvert
    }

    /// <summary>Retrouve les valeurs enregistrées dans la mémoire de ce lancement.</summary>
    public void Resolve()
    {
        lock (_gate)
        {
            _allocBySize = ProcessMemory.AllocationSizes(_mem.Regions())
                .GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).OrderBy(b => b).ToList());
            Cheats.Clear();
            var dirty = false;
            foreach (var s in _saved)
            {
                // Valeur suivie par ses chemins : retrouvée sans recherche (et chemins morts retirés à chaque lancement).
                if (s.Pointers is { Count: > 0 } && PointerAddresses(s, learn: true) is { Count: > 0 } viaPointers)
                {
                    Cheats.Add(new LiveCheat(s, viaPointers));
                    dirty = true;
                    continue;
                }
                var addrs = new List<(long, CheatType)>();
                var legacy = new List<(long Addr, int Index)>();
                for (var i = 0; i < s.Locations.Count; i++)
                {
                    var loc = s.Locations[i];
                    // Seulement une allocation de taille UNIQUE (la mémoire de la console émulée) : avec plusieurs
                    // candidates, on écrirait peut-être au mauvais endroit et le jeu planterait.
                    if (!_allocBySize.TryGetValue(loc.AllocationSize, out var bases) || bases.Count != 1) continue;
                    var addr = bases[0] + loc.Offset;
                    var saved = CheatFingerprint.FromHex(loc.Fingerprint);
                    if (saved == null) { legacy.Add((addr, i)); continue; }
                    // L'empreinte doit ressembler : sinon la valeur n'est plus là (le jeu l'a rangée ailleurs).
                    if (CheatFingerprint.Read(_mem, addr, CheatValue.Size(loc.Type)) is { } now && CheatFingerprint.Matches(saved, now))
                        addrs.Add((addr, loc.Type));
                }
                // Anciennes valeurs (sans empreinte) : gardées seulement si au moins 2 copies sont d'accord sur la
                // valeur ; on leur ajoute alors une empreinte.
                if (legacy.Count >= 2)
                {
                    var values = legacy.Select(l => ReadAt(l.Addr, s.Locations[l.Index].Type)).ToList();
                    if (values.All(v => v != null && v == values[0]))
                        foreach (var (addr, index) in legacy)
                        {
                            var loc = s.Locations[index];
                            addrs.Add((addr, loc.Type));
                            if (CheatFingerprint.Read(_mem, addr, CheatValue.Size(loc.Type)) is { } fp)
                            {
                                s.Locations[index] = loc with { Fingerprint = CheatFingerprint.ToHex(fp) };
                                dirty = true;
                            }
                        }
                }
                if (addrs.Count == 0 && s.Locations.Count > 0)
                    Log.Info($"Triches : « {s.Name} » n'est plus à sa place dans ce lancement.");
                Cheats.Add(new LiveCheat(s, addrs));
            }
            if (dirty) _store.Save();
        }
    }

    private double? ReadAt(long addr, CheatType type)
    {
        var b = new byte[CheatValue.Size(type)];
        return _mem.Read(addr, b) ? CheatValue.Read(b, type) : null;
    }

    // ---------- Valeurs déplacées : recherche par empreinte ----------

    /// <summary>
    /// Cherche l'empreinte des valeurs introuvables (ou de <paramref name="only"/>) dans toute la mémoire de l'émulateur
    /// (lent : quelques secondes) et met à jour leurs positions enregistrées.
    /// </summary>
    public void Relocate(Action<double>? progress, CancellationToken ct, LiveCheat? only = null)
    {
        var anchors = new List<(LiveCheat Cheat, CheatType Type, byte[] Fp, byte[] Anchor, int Delta)>();
        lock (_gate)
        {
            foreach (var c in Cheats.Where(c => !c.Found && (only == null || c == only)))
                foreach (var loc in c.Saved.Locations)
                    if (CheatFingerprint.FromHex(loc.Fingerprint) is { } fp)
                        foreach (var (bytes, delta) in CheatFingerprint.Anchors(fp, CheatValue.Size(loc.Type)))
                            anchors.Add((c, loc.Type, fp, bytes, delta));
        }
        if (anchors.Count == 0) return;
        var found = new Dictionary<LiveCheat, HashSet<(long, CheatType)>>();
        var regions = _mem.Regions();
        var total = Math.Max(1, regions.Sum(r => r.Size));
        long done = 0;
        const int chunk = 4 << 20, overlap = 64;
        var buf = new byte[chunk + overlap];
        foreach (var r in regions)
        {
            for (long a = r.Base; a < r.End; a += chunk)
            {
                ct.ThrowIfCancellationRequested();
                var len = (int)Math.Min(chunk + overlap, r.End - a);
                if (_mem.Read(a, buf, len))
                {
                    foreach (var (cheat, type, fp, anchor, delta) in anchors)
                        FindAnchor(buf.AsSpan(0, len), a, cheat, type, fp, anchor, delta, found);
                }
                done += Math.Min(chunk, r.End - a);
                progress?.Invoke(done / (double)total);
            }
        }
        lock (_gate)
        {
            foreach (var (cheat, set) in found)
            {
                if (set.Count == 0) continue;
                cheat.Addresses.AddRange(set.OrderBy(x => x.Item1));
                cheat.Saved.Locations = Locate(cheat.Addresses, regions);
                Log.Info($"Triches : « {cheat.Name} » retrouvé par son empreinte ({set.Count} adresse(s)).");
            }
        }
        if (found.Count > 0) _store.Save();
    }

    private void FindAnchor(ReadOnlySpan<byte> span, long baseAddr, LiveCheat cheat, CheatType type, byte[] fp, byte[] anchor, int delta,
        Dictionary<LiveCheat, HashSet<(long, CheatType)>> found)
    {
        var size = CheatValue.Size(type);
        var i = 0;
        while (i < span.Length)
        {
            var k = span[i..].IndexOf(anchor);
            if (k < 0) break;
            i += k;
            var addr = baseAddr + i - delta;
            i++;
            if (addr % size != 0) continue;
            if (!found.TryGetValue(cheat, out var set)) found[cheat] = set = new();
            if (set.Count >= MaxSaved || set.Contains((addr, type))) continue;
            if (CheatFingerprint.Read(_mem, addr, size) is { } now && CheatFingerprint.Matches(fp, now)) set.Add((addr, type));
        }
    }

    /// <summary>Positions enregistrables (allocation, décalage, empreinte) des adresses de ce lancement.</summary>
    private List<CheatLocation> Locate(IEnumerable<(long Addr, CheatType Type)> addresses, List<MemRegion> regions)
    {
        var list = new List<CheatLocation>();
        foreach (var (addr, type) in addresses)
        {
            var region = regions.FirstOrDefault(r => addr >= r.Base && addr < r.End);
            if (region.Size == 0) continue;
            var allocSize = regions.Where(r => r.AllocationBase == region.AllocationBase).Max(r => r.End) - region.AllocationBase;
            var fp = CheatFingerprint.Read(_mem, addr, CheatValue.Size(type));
            list.Add(new CheatLocation(allocSize, addr - region.AllocationBase, type, fp != null ? CheatFingerprint.ToHex(fp) : null));
        }
        return list;
    }

    /// <summary>Valeur actuelle (première adresse lisible), null si introuvable.</summary>
    public double? Value(LiveCheat c)
    {
        Follow(c);
        foreach (var (addr, type) in c.Addresses)
        {
            var b = new byte[CheatValue.Size(type)];
            if (_mem.Read(addr, b)) return CheatValue.Read(b, type);
        }
        return null;
    }

    // ---------- Valeurs suivies par leurs chemins de pointeurs ----------

    private LoadedProgram? _program;
    private GuestMemory? _guest;
    private long _guestAt;

    /// <summary>
    /// Mémoire du jeu (programme lu dans le journal de l'émulateur), recalculée toutes les 5 s : le jeu engage de la
    /// mémoire en jouant, et au premier passage (écran titre) elle peut ne pas être encore prête.
    /// </summary>
    private (GuestMemory Guest, LoadedProgram Program)? Game(bool fresh = false)
    {
        if (_titleId == null) return null;
        var now = Environment.TickCount64;
        if (fresh || _guest == null || now - _guestAt > 5000)
        {
            _guestAt = now;
            try
            {
                if (CheatCodeMaker.FindLoadedProgram(_titleId) is { } p && GuestMemory.Find(_mem, p) is { } g) { _program = p; _guest = g; }
            }
            catch (Exception ex) { Log.WarnOnce("cheat-guest-" + Pid, "Triches : mémoire du jeu illisible", ex); }
        }
        return _guest != null && _program != null ? (_guest, _program) : null;
    }

    /// <summary>
    /// Adresses où mènent les chemins de la valeur MAINTENANT. Une adresse n'est gardée que si au moins deux chemins y
    /// mènent (un seul chemin peut tomber juste par hasard), si son empreinte est celle de la valeur enregistrée et si
    /// sa valeur est celle de la majorité des copies.
    /// <paramref name="learn"/> : au premier passage d'un nouveau lancement, les chemins qui ne mènent à aucune adresse
    /// gardée sont retirés (ils ne tiennent pas d'un lancement à l'autre).
    /// </summary>
    private List<(long Addr, CheatType Type)> PointerAddresses(SavedCheat s, bool learn)
    {
        if (s.Pointers is not { Count: > 0 } chains || Game() is not { } game) return new();
        var (g, p) = game;
        var type = s.Locations.FirstOrDefault()?.Type ?? CheatType.Int32;
        var size = CheatValue.Size(type);
        var hits = new Dictionary<long, List<PointerChain>>();
        foreach (var c in chains)
            if (PointerScanner.Resolve(_mem.Read, g, p, c) is { } a && g.IsMapped(a, size))
                (hits.TryGetValue(a, out var l) ? l : hits[a] = new()).Add(c);
        // L'empreinte (octets autour de la valeur, ex. l'identifiant de l'objet de la case) doit correspondre : un chemin
        // mène à une PLACE (« 12e case du sac »), et le jeu peut y avoir rangé autre chose (Pokopia, au rechargement).
        // Sans empreinte enregistrée, les chemins ne sont pas utilisés : on n'écrirait pas à l'aveugle.
        var prints = s.Locations.Select(l => CheatFingerprint.FromHex(l.Fingerprint)).OfType<byte[]>().ToList();
        if (prints.Count == 0) return new();
        bool Looks(long guest) => CheatFingerprint.Read(_mem, g.Base + guest, size) is { } now && prints.Any(fp => CheatFingerprint.Matches(fp, now));
        var need = Math.Min(2, chains.Count);
        var values = hits.Where(h => h.Value.Count >= need && Looks(h.Key))
            .Select(h => (Addr: h.Key, Value: ReadAt(g.Base + h.Key, type))).Where(x => x.Value != null).ToList();
        if (values.Count == 0) return new();
        var major = values.GroupBy(x => x.Value).OrderByDescending(x => x.Count()).First().Key;
        var keep = values.Where(x => x.Value == major).Select(x => x.Addr).Take(CheatCodeMaker.MaxLines).ToList();
        if (learn && s.PointersPid != Pid)
        {
            s.Pointers = chains.Where(c => keep.Any(a => hits[a].Contains(c))).ToList();
            s.PointersPid = Pid;
            s.PointersChecks++;
            Log.Info($"Triches : « {s.Name} » retrouvé par ses chemins ({s.Pointers.Count} gardés sur {chains.Count}, vérification n°{s.PointersChecks}).");
        }
        return keep.Select(a => (g.Base + a, type)).ToList();
    }

    /// <summary>Met à jour les adresses d'une valeur suivie par ses chemins (rien si les chemins ne mènent nulle part).</summary>
    private void Follow(LiveCheat c)
    {
        if (!c.ByPointers) return;
        // Premier passage réussi de ce lancement (le jeu est chargé) : on en profite pour retirer les chemins morts.
        var learn = c.Saved.PointersPid != Pid;
        var now = PointerAddresses(c.Saved, learn);
        if (now.Count > 0) lock (_gate) c.Addresses = now;   // sinon : on garde ce que l'empreinte a retrouvé
        if (learn && c.Saved.PointersPid == Pid) _store.Save();
    }

    /// <summary>Meilleur chemin vers chaque copie de la valeur (pour le code Atmosphère) ; vide si rien de sûr.</summary>
    public List<PointerChain> ChainsPerCopy(LiveCheat c)
    {
        if (c.Saved.Pointers is not { Count: > 0 } chains || Game() is not { } game) return new();
        var (g, p) = game;
        var copies = PointerAddresses(c.Saved, learn: false).Select(a => a.Addr - g.Base).ToHashSet();
        return chains.Select(x => (Chain: x, To: PointerScanner.Resolve(_mem.Read, g, p, x)))
            .Where(x => x.To is { } t && copies.Contains(t))
            .GroupBy(x => x.To).Select(x => x.First().Chain).ToList();
    }

    /// <summary>Recherche les chemins de cette valeur et les garde : elle sera retrouvée seule aux prochains lancements.</summary>
    public int LearnPointers(LiveCheat c, Action<double>? progress, CancellationToken ct)
    {
        if (Game() is not { } game) return -1;
        var (g, p) = game;
        var chains = FindPointers(c, g, p, progress, ct);
        SavePointers(c, chains);
        return chains.Count;
    }

    /// <summary>Espace d'adresses du jeu dans l'émulateur ; null s'il est introuvable (émulateur non pris en charge).</summary>
    public GuestMemory? FindGuest(LoadedProgram program) => GuestMemory.Find(_mem, program);

    /// <summary>Adresses de la Switch (sans doublon) de cette valeur, avec leur type.</summary>
    public List<(long Guest, CheatType Type)> GuestAddresses(LiveCheat c, GuestMemory guest)
    {
        List<(long Addr, CheatType Type)> addresses;
        lock (_gate) addresses = c.Addresses.ToList();
        return addresses.Select(a => (G: guest.ToGuest(a.Addr), a.Type)).Where(a => a.G != null)
            .Select(a => (a.G!.Value, a.Type)).DistinctBy(a => a.Item1).ToList();
    }

    /// <summary>Code Atmosphère direct (main ou tas) qui écrit <paramref name="value"/> aux adresses de cette valeur.</summary>
    public CheatCodeMaker.Result CreateCode(LiveCheat c, string name, double value, GuestMemory guest, LoadedProgram program)
    {
        List<(long, CheatType)> addresses;
        lock (_gate) addresses = c.Addresses.ToList();
        return CheatCodeMaker.Create(name, addresses, value, guest, program);
    }

    /// <summary>Recherche de pointeurs vers cette valeur (lent : plusieurs lectures de toute la mémoire du jeu).</summary>
    public List<PointerChain> FindPointers(LiveCheat c, GuestMemory guest, LoadedProgram program, Action<double>? progress, CancellationToken ct) =>
        PointerScanner.Scan(_mem.Read, guest, program, GuestAddresses(c, guest).Select(a => a.Guest).ToList(), progress, ct);

    public void SavePointers(LiveCheat c, List<PointerChain> chains)
    {
        c.Saved.Pointers = chains.Count > 0 ? chains : null;
        c.Saved.PointersPid = Pid;
        c.Saved.PointersChecks = 0;   // nouveaux chemins : pas encore vérifiés par une relance
        _store.Save();
    }

    public bool Set(LiveCheat c, double value)
    {
        var ok = false;
        Follow(c);   // jamais d'écriture à une adresse périmée : les chemins sont suivis juste avant
        List<(long Addr, CheatType Type)> targets;
        lock (_gate) targets = c.Addresses.ToList();
        // Et seulement là où l'empreinte correspond encore (le jeu a pu ranger autre chose à cette place).
        foreach (var (addr, type) in targets)
            if (LooksLike(c.Saved, addr, type)) ok |= _mem.Write(addr, CheatValue.Encode(value, type));
        return ok;
    }

    /// <summary>L'adresse (de l'émulateur) a l'empreinte d'une des positions enregistrées ; vrai s'il n'y en a aucune.</summary>
    private bool LooksLike(SavedCheat s, long addr, CheatType type)
    {
        var prints = s.Locations.Select(l => CheatFingerprint.FromHex(l.Fingerprint)).OfType<byte[]>().ToList();
        return prints.Count == 0 || (CheatFingerprint.Read(_mem, addr, CheatValue.Size(type)) is { } now && prints.Any(fp => CheatFingerprint.Matches(fp, now)));
    }

    /// <summary>
    /// Recherche à la demande d'une valeur introuvable (le joueur veut la modifier) : par ses chemins d'abord (immédiat,
    /// mémoire du jeu relue), puis par son empreinte dans toute la mémoire. Vrai si elle est retrouvée.
    /// </summary>
    public bool Refind(LiveCheat c, Action<double>? progress, CancellationToken ct)
    {
        Game(fresh: true);
        Follow(c);
        if (c.Found) return true;
        Relocate(progress, ct, only: c);
        return c.Found;
    }

    /// <summary>Retient la dernière valeur choisie (proposée à la prochaine saisie), enregistrée avec la valeur.</summary>
    public void RememberValue(LiveCheat c, double value)
    {
        c.Saved.LastSet = value;
        _store.Save();
    }

    public void Remove(LiveCheat c)
    {
        lock (_gate)
        {
            Cheats.Remove(c);
            _saved.Remove(c.Saved);
        }
        _store.Save();
    }

    // ---------- Recherche ----------

    public void StartSearch(long value, Action<double>? progress, CancellationToken ct)
    {
        CancelSearch();
        Search = CheatSearch.First(_mem, value, progress, ct);
        LastSearchValue = value;
        Log.Info($"Triches : 1re recherche de {value}, {Search.Count} résultats.");
    }

    public void RefineSearch(long value, Action<double>? progress, CancellationToken ct)
    {
        if (Search == null) return;
        Search.Next(_mem, value, progress, ct);
        LastSearchValue = value;
        Log.Info($"Triches : recherche affinée ({value}), {Search.Count} résultats.");
    }

    public void CancelSearch()
    {
        Search?.Dispose();
        Search = null;
    }

    /// <summary>Adresses enregistrées au plus pour une valeur (l'émulateur et le jeu en gardent plusieurs copies).</summary>
    public const int MaxSaved = 64;

    /// <summary>
    /// Nombre d'adresses différentes parmi les résultats (une même case compte comme octet, 16 et 32 bits) ;
    /// int.MaxValue s'il y en a trop pour être enregistrées.
    /// </summary>
    public int DistinctResults()
    {
        if (Search == null || Search.Count == 0) return 0;
        if (Search.Count > MaxSaved * 4) return int.MaxValue;
        var n = CheatSearch.Simplify(Search.Results(MaxSaved * 4)).Count;
        return n <= MaxSaved ? n : int.MaxValue;
    }

    /// <summary>Enregistre les résultats restants (64 adresses au plus) sous ce nom et termine la recherche.</summary>
    public LiveCheat? SaveSearch(string name)
    {
        if (Search == null || Search.Count == 0) return null;
        var results = CheatSearch.Simplify(Search.Results(MaxSaved * 4)).Take(MaxSaved).ToList();
        var saved = new SavedCheat { Name = UniqueName(name), Locations = Locate(results, _mem.Regions()) };
        CancelSearch();
        if (saved.Locations.Count == 0) return null;
        LiveCheat live;
        lock (_gate)
        {
            _saved.Add(saved);
            live = new LiveCheat(saved, results);
            Cheats.Add(live);
        }
        _store.Save();
        Log.Info($"Triches : « {saved.Name} » enregistré ({results.Count} adresse(s)).");
        return live;
    }

    /// <summary>Renomme une valeur enregistrée (nom rendu unique parmi celles du jeu).</summary>
    public void Rename(LiveCheat c, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        lock (_gate)
        {
            c.Saved.Name = "";   // pour que son ancien nom ne compte pas comme un doublon
            c.Saved.Name = UniqueName(name);
        }
        _store.Save();
    }

    private string UniqueName(string name)
    {
        var n = name;
        for (var i = 2; _saved.Any(s => s.Name == n); i++) n = $"{name} {i}";
        return n;
    }

    public void Dispose()
    {
        CancelSearch();
        _mem.Dispose();
    }
}
