using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Oxyn.Infrastructure;

namespace Oxyn.Deck;

/// <summary>
/// Rendu de l'écran de la Switch élément par élément. Le rendu WPF en image se fait par le processeur, sur le fil d'interface : chaque
/// élément est donc dessiné seul, seulement quand il bouge, et son image gardée ; le fond et les éléments sont ensuite assemblés ici,
/// dans la zone qui a changé. Un élément au repos n'est vérifié que de temps en temps.
/// </summary>
public sealed partial class DeckController
{
    private const int FrameStride = DeckProtocol.ScreenWidth * 4;

    /// <summary>Un élément identique pendant ce nombre d'images est au repos : vérifié une image sur <see cref="IdleDivider"/>.</summary>
    private const int IdleAfterFrames = 6;
    private const int IdleDivider = 6;

    /// <summary>Marge autour d'un élément (anticrénelage, ombre légère qui dépasse).</summary>
    private const double RegionMargin = 4;

    /// <summary>Image gardée d'un élément (Pbgra32, lignes contiguës de la zone) et suivi de son activité.</summary>
    private sealed class Layer
    {
        public Int32Rect Region;
        public byte[] Pixels = Array.Empty<byte>();
        public int Unchanged, Skipped;
    }

    private readonly Dictionary<FrameworkElement, Layer> _layers = new();
    /// <summary>Image assemblée, à jour après chaque rendu.</summary>
    private readonly byte[] _last = new byte[FrameStride * DeckProtocol.ScreenHeight];
    private readonly byte[] _backdrop = new byte[FrameStride * DeckProtocol.ScreenHeight];
    private byte[] _scratch = Array.Empty<byte>();
    private static readonly Int32Rect WholeScreen = new(0, 0, DeckProtocol.ScreenWidth, DeckProtocol.ScreenHeight);
    private bool _checkAll = true, _wasWhole = true;
    private int _wholeUnchanged, _wholeSkipped;

    /// <summary>Tous les éléments sont vérifiés à l'image suivante (un toucher doit répondre sans attendre, une seconde s'afficher à l'heure).</summary>
    public void WakeRender() => _checkAll = true;

    private void RenderFrame()
    {
        if (!_link.IsConnected) return;
        var needed = _link.NeedsFrame; // connexion, réveil ou erreur USB : la Switch attend une image même si rien n'a bougé
        if (_screenAsleep && !needed) return; // écran éteint par inactivité : personne ne regarde
        try
        {
            if (!(Screen.NeedsWholeRender ? RenderWhole() : RenderLayers()) && !needed) return;
            var frame = _link.RentFrame();
            Buffer.BlockCopy(_last, 0, frame, 0, frame.Length);
            _link.Submit(frame);
        }
        catch (Exception ex)
        {
            _wasWhole = true; // image peut-être à moitié assemblée : tout sera refait
            Log.WarnOnce("deck:render", "Rendu de l'écran Switch en échec", ex);
        }
    }

    /// <summary>Rend tout l'écran d'un bloc ; renvoie vrai si l'image a changé.</summary>
    private bool RenderWhole()
    {
        var wake = _checkAll | Screen.TakeRedrawRequest() | !_wasWhole;
        _checkAll = false;
        _wasWhole = true;
        if (!wake && _wholeUnchanged >= IdleAfterFrames && ++_wholeSkipped < IdleDivider) return false;
        _wholeSkipped = 0;

        _bitmap.Clear();
        _bitmap.Render(Screen);
        var pixels = Scratch(_last.Length);
        _bitmap.CopyPixels(pixels, FrameStride, 0);
        if (pixels.AsSpan(0, _last.Length).SequenceEqual(_last))
        {
            _wholeUnchanged++;
            return false;
        }
        Buffer.BlockCopy(pixels, 0, _last, 0, _last.Length);
        _wholeUnchanged = 0;
        return true;
    }

    /// <summary>Redessine les éléments qui bougent et assemble leur zone ; renvoie vrai si l'image a changé.</summary>
    private bool RenderLayers()
    {
        var restart = Screen.TakeRedrawRequest() | _wasWhole;
        var all = _checkAll | restart;
        _checkAll = _wasWhole = false;

        var visuals = Screen.Layers.ToList();
        var dirty = new List<Int32Rect>();
        if (restart)
        {
            Screen.RenderBackdrop(_bitmap);
            _bitmap.CopyPixels(_backdrop, FrameStride, 0);
            foreach (var gone in _layers.Keys.Except(visuals).ToList()) _layers.Remove(gone);
            dirty.Add(WholeScreen);
        }

        foreach (var visual in visuals)
        {
            if (!_layers.TryGetValue(visual, out var layer))
                _layers[visual] = layer = new Layer { Skipped = _layers.Count % IdleDivider }; // vérifications étalées
            if (!all && layer.Unchanged >= IdleAfterFrames && ++layer.Skipped < IdleDivider) continue;
            if (!all) layer.Skipped = 0;

            var before = layer.Region;
            if (!RenderLayer(visual, layer))
            {
                layer.Unchanged++;
                continue;
            }
            layer.Unchanged = 0;
            if (!before.IsEmpty) dirty.Add(before); // un élément déplacé ou rétréci découvre ce qu'il cachait
            if (!layer.Region.IsEmpty && layer.Region != before) dirty.Add(layer.Region);
        }

        foreach (var region in restart ? dirty.Take(1) : dirty)
            Compose(region, visuals);
        return dirty.Count > 0;
    }

    /// <summary>Dessine l'élément seul, à sa place, sur un fond vide ; renvoie vrai si son image ou sa place a changé.</summary>
    private bool RenderLayer(FrameworkElement visual, Layer layer)
    {
        var region = visual.IsVisible ? RegionOf(visual) : Int32Rect.Empty;
        if (region.IsEmpty)
        {
            var wasShown = !layer.Region.IsEmpty;
            layer.Region = region;
            return wasShown;
        }
        _bitmap.Clear();
        _bitmap.Render(visual);
        var stride = region.Width * 4;
        var length = stride * region.Height;
        var pixels = Scratch(length);
        _bitmap.CopyPixels(region, pixels, stride, 0);
        if (region == layer.Region && pixels.AsSpan(0, length).SequenceEqual(layer.Pixels.AsSpan(0, length))) return false;

        // L'ancienne image devient le tampon de travail suivant.
        (_scratch, layer.Pixels) = (layer.Pixels, pixels);
        layer.Region = region;
        return true;
    }

    private byte[] Scratch(int length)
        => _scratch.Length >= length ? _scratch : _scratch = new byte[length];

    /// <summary>Assemble le fond et les éléments, du fond vers l'avant, dans cette zone de <see cref="_last"/>.</summary>
    private void Compose(Int32Rect zone, List<FrameworkElement> visuals)
    {
        for (var y = zone.Y; y < zone.Y + zone.Height; y++)
        {
            var offset = y * FrameStride + zone.X * 4;
            Buffer.BlockCopy(_backdrop, offset, _last, offset, zone.Width * 4);
        }
        foreach (var visual in visuals)
        {
            var layer = _layers[visual];
            var r = layer.Region;
            if (r.IsEmpty) continue;
            int x0 = Math.Max(zone.X, r.X), x1 = Math.Min(zone.X + zone.Width, r.X + r.Width);
            int y0 = Math.Max(zone.Y, r.Y), y1 = Math.Min(zone.Y + zone.Height, r.Y + r.Height);
            if (x1 <= x0) continue;
            for (var y = y0; y < y1; y++)
                BlendRow(layer.Pixels.AsSpan(((y - r.Y) * r.Width + x0 - r.X) * 4, (x1 - x0) * 4),
                    _last.AsSpan(y * FrameStride + x0 * 4, (x1 - x0) * 4));
        }
    }

    /// <summary>Pose une ligne de pixels prémultipliés sur une ligne opaque.</summary>
    internal static void BlendRow(ReadOnlySpan<byte> source, Span<byte> target)
    {
        var s = MemoryMarshal.Cast<byte, uint>(source);
        var t = MemoryMarshal.Cast<byte, uint>(target);
        for (var i = 0; i < s.Length; i++)
        {
            var p = s[i];
            var alpha = p >> 24;
            if (alpha == 255) t[i] = p;
            else if (p != 0)
            {
                // Division par 255 arrondie, deux composantes à la fois.
                var keep = 255 - alpha;
                var rb = (t[i] & 0xFF00FF) * keep + 0x800080;
                var ag = ((t[i] >> 8) & 0xFF00FF) * keep + 0x800080;
                rb = ((rb + ((rb >> 8) & 0xFF00FF)) >> 8) & 0xFF00FF;
                ag = (ag + ((ag >> 8) & 0xFF00FF)) & 0xFF00FF00;
                t[i] = p + (rb | ag);
            }
        }
    }

    /// <summary>Zone de l'écran couverte par ce que dessine l'élément, en pixels entiers.</summary>
    private Int32Rect RegionOf(FrameworkElement frame)
    {
        if (!frame.IsDescendantOf(Screen)) return Int32Rect.Empty;
        var bounds = new Rect(frame.RenderSize);
        bounds.Union(VisualTreeHelper.GetDescendantBounds(frame));
        bounds = frame.TransformToAncestor(Screen).TransformBounds(bounds);
        bounds.Inflate(RegionMargin, RegionMargin);
        bounds.Intersect(new Rect(0, 0, WholeScreen.Width, WholeScreen.Height));
        if (bounds.IsEmpty) return Int32Rect.Empty;
        int x0 = (int)Math.Floor(bounds.Left), y0 = (int)Math.Floor(bounds.Top);
        int x1 = (int)Math.Ceiling(bounds.Right), y1 = (int)Math.Ceiling(bounds.Bottom);
        return x1 > x0 && y1 > y0 ? new Int32Rect(x0, y0, x1 - x0, y1 - y0) : Int32Rect.Empty;
    }
}
