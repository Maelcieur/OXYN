using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode;

/// <summary>
/// Cache LRU pondéré (pur, testé sans interface) : garde les éléments récemment demandés tant que leur poids total reste
/// sous la limite ; au-delà, les moins récemment utilisés sont retirés. Un élément plus lourd que la limite n'est pas gardé.
/// Les accès sont protégés par un verrou (appelable depuis plusieurs threads).
/// </summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly object _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value, long Weight)>> _map = new();
    private readonly LinkedList<(TKey Key, TValue Value, long Weight)> _order = new();   // tête = le plus récent
    private long _total;

    public LruCache(long maxWeight) => MaxWeight = Math.Max(1, maxWeight);

    public long MaxWeight { get; }

    public int Count { get { lock (_gate) return _map.Count; } }

    public long TotalWeight { get { lock (_gate) return _total; } }

    /// <summary>Renvoie l'élément (et le marque comme récent), ou faux.</summary>
    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
        }
        value = default!;
        return false;
    }

    /// <summary>Ajoute ou remplace un élément, puis retire les plus anciens jusqu'à respecter la limite.</summary>
    public void Set(TKey key, TValue value, long weight)
    {
        weight = Math.Max(1, weight);
        lock (_gate)
        {
            if (_map.Remove(key, out var old))
            {
                _order.Remove(old);
                _total -= old.Value.Weight;
            }
            if (weight > MaxWeight) return;
            _map[key] = _order.AddFirst((key, value, weight));
            _total += weight;
            while (_total > MaxWeight && _order.Last is { } last)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _total -= last.Value.Weight;
            }
        }
    }

    public void Clear()
    {
        lock (_gate) { _map.Clear(); _order.Clear(); _total = 0; }
    }
}

/// <summary>
/// Images de l'interface TV (jaquettes, fonds, logos) : décodées une seule fois (BitmapImage figés, utilisables depuis
/// tous les threads), gardées dans un cache LRU de ~256 Mo, décodage en tâche de fond. Une image modifiée sur le disque
/// (date ou taille différente) est relue. Ne lève jamais d'exception : image illisible = null (journalisée une fois).
/// </summary>
public static class ConsoleImages
{
    private readonly record struct Key(string Path, int Width, long Stamp);

    private const long BudgetBytes = 256L * 1024 * 1024;
    private static readonly LruCache<Key, BitmapImage> Cache = new(BudgetBytes);
    private static readonly ConcurrentDictionary<Key, Task<BitmapImage?>> InFlight = new();

    private static Key? KeyFor(string? path, int width)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            return new Key(info.FullName.ToLowerInvariant(), width, info.LastWriteTimeUtc.Ticks ^ info.Length);
        }
        catch { return null; }
    }

    /// <summary>Image déjà en cache (jamais de lecture de fichier d'image), sinon null.</summary>
    public static BitmapImage? TryGet(string? path, int decodeWidth)
        => KeyFor(path, decodeWidth) is { } k && Cache.TryGet(k, out var img) ? img : null;

    /// <summary>Image en cache, sinon décodée tout de suite (thread appelant). Pour les rares images affichées d'un coup (chargement, fiche).</summary>
    public static BitmapImage? Load(string? path, int decodeWidth)
    {
        if (KeyFor(path, decodeWidth) is not { } k) return null;
        if (Cache.TryGet(k, out var cached)) return cached;
        var img = Decode(path!, decodeWidth);
        if (img != null) Cache.Set(k, img, Weight(img));
        return img;
    }

    /// <summary>Décodage en tâche de fond (une seule fois même si plusieurs demandes arrivent ensemble).</summary>
    public static Task<BitmapImage?> LoadAsync(string? path, int decodeWidth)
    {
        if (KeyFor(path, decodeWidth) is not { } k) return Task.FromResult<BitmapImage?>(null);
        if (Cache.TryGet(k, out var cached)) return Task.FromResult<BitmapImage?>(cached);
        return InFlight.GetOrAdd(k, key => Task.Run(() =>
        {
            try
            {
                var img = Decode(path!, decodeWidth);
                if (img != null) Cache.Set(key, img, Weight(img));
                return img;
            }
            finally { InFlight.TryRemove(key, out _); }
        }));
    }

    public static void Clear() => Cache.Clear();

    /// <summary>Poids estimé en mémoire : pixels décodés x 4 octets.</summary>
    internal static long Weight(BitmapSource img) => (long)img.PixelWidth * img.PixelHeight * 4;

    private static BitmapImage? Decode(string path, int decodeWidth)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = decodeWidth;
            b.UriSource = new Uri(path);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex)
        {
            Log.WarnOnce("console-img-" + path, "Image illisible", ex);
            return null;
        }
    }
}
