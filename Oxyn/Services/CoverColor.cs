using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Oxyn.Services;

/// <summary>
/// Couleur dominante d'une pochette (halo derrière la pochette). L'image est réduite, ses pixels sont rangés en familles de couleurs proches,
/// et la famille la plus présente (les couleurs vives pèsent plus que les gris, le noir et le blanc) donne sa moyenne. Le résultat est
/// gardé en cache par pochette : un même morceau n'est jamais recalculé.
/// </summary>
public static class CoverColor
{
    private const int Side = 24;

    private sealed class Box
    {
        public Color? Value;
    }

    private static readonly ConditionalWeakTable<BitmapSource, Box> Cache = new();

    /// <summary>Nombre de calculs réels effectués (les tests vérifient le cache).</summary>
    internal static int Computed { get; private set; }

    /// <summary>Couleur dominante de la pochette (null si l'image est vide, transparente ou illisible).</summary>
    public static Color? Dominant(BitmapSource? image)
    {
        if (image is null) return null;
        if (Cache.TryGetValue(image, out var known)) return known.Value;
        Color? color = null;
        try
        {
            color = FromPixels(Sample(image));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.IO.IOException)
        {
            Oxyn.Infrastructure.Log.WarnOnce("covercolor", "Couleur dominante de la pochette impossible", ex);
        }
        Computed++;
        Cache.Add(image, new Box { Value = color });
        return color;
    }

    /// <summary>Image réduite à 24 x 24 pixels au plus, en octets B, G, R, A.</summary>
    private static byte[] Sample(BitmapSource image)
    {
        var w = Math.Max(1, image.PixelWidth);
        var h = Math.Max(1, image.PixelHeight);
        BitmapSource small = image;
        if (w > Side || h > Side)
            small = new TransformedBitmap(image, new ScaleTransform((double)Math.Min(Side, w) / w, (double)Math.Min(Side, h) / h));
        var converted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    /// <summary>Partie pure : octets B, G, R, A. Pixels presque transparents, noirs ou blancs ignorés sauf si l'image n'a rien d'autre.</summary>
    public static Color? FromPixels(byte[] bgra)
    {
        var count = bgra.Length / 4;
        if (count == 0) return null;
        // 4 bits par canal : 4096 familles ; le poids d'un pixel est sa saturation (plus la teinte est franche, plus il compte).
        var weight = new double[4096];
        var sumR = new double[4096];
        var sumG = new double[4096];
        var sumB = new double[4096];
        double allR = 0, allG = 0, allB = 0, allWeight = 0;
        for (var i = 0; i < count; i++)
        {
            var b = bgra[i * 4]; var g = bgra[i * 4 + 1]; var r = bgra[i * 4 + 2]; var a = bgra[i * 4 + 3];
            if (a < 40) continue;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            allR += r; allG += g; allB += b; allWeight++;
            if (max < 28 || min > 232) continue; // noir et blanc : jamais la couleur d'une pochette
            var saturation = max == 0 ? 0 : (max - min) / (double)max;
            var w = 0.05 + saturation * saturation * (0.4 + max / 255.0 * 0.6);
            var key = (r >> 4) << 8 | (g >> 4) << 4 | (b >> 4);
            weight[key] += w;
            sumR[key] += r * w; sumG[key] += g * w; sumB[key] += b * w;
        }
        if (allWeight == 0) return null;
        var best = -1;
        var bestWeight = 0.0;
        for (var key = 0; key < weight.Length; key++)
        {
            // Les familles voisines comptent un peu aussi : une teinte étalée sur deux cases reste la plus présente.
            var total = weight[key];
            if (total > bestWeight) { bestWeight = total; best = key; }
        }
        if (best < 0)
            return Color.FromRgb((byte)(allR / allWeight), (byte)(allG / allWeight), (byte)(allB / allWeight)); // gris, noir ou blanc : la moyenne
        return Color.FromRgb((byte)(sumR[best] / weight[best]), (byte)(sumG[best] / weight[best]), (byte)(sumB[best] / weight[best]));
    }
}
