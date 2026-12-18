using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Pièces du module « Lecture en cours » : couleur dominante de la pochette, arrondi, halo.</summary>
public class MediaPartsTests
{
    private static void RunOnSta(Action action) { lock (StaGate.Lock) RunOnStaUnlocked(action); }

    private static void RunOnStaUnlocked(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static byte[] Solid(params (int Count, byte R, byte G, byte B, byte A)[] parts)
    {
        var bytes = new List<byte>();
        foreach (var (count, r, g, b, a) in parts)
            for (var i = 0; i < count; i++) bytes.AddRange(new[] { b, g, r, a });
        return bytes.ToArray();
    }

    [Fact]
    public void CoverColor_PicksTheDominantVividColor()
    {
        // Beaucoup de bleu vif, un peu de rouge vif, du noir et du blanc : le bleu l'emporte, le noir et le blanc sont ignorés.
        var pixels = Solid((50, 20, 60, 230, 255), (15, 230, 30, 30, 255), (20, 0, 0, 0, 255), (15, 255, 255, 255, 255));
        var color = CoverColor.FromPixels(pixels)!.Value;
        Assert.True(color.B > 180 && color.R < 80, color.ToString());
    }

    [Fact]
    public void CoverColor_VividBeatsALargerGreyArea()
    {
        var pixels = Solid((70, 120, 120, 125, 255), (30, 240, 120, 20, 255));
        var color = CoverColor.FromPixels(pixels)!.Value;
        Assert.True(color.R > 200 && color.B < 80, color.ToString()); // l'orange, pas le gris
    }

    [Fact]
    public void CoverColor_TransparentEmptyAndBlackWhiteImages()
    {
        Assert.Null(CoverColor.FromPixels(Array.Empty<byte>()));
        Assert.Null(CoverColor.FromPixels(Solid((16, 255, 0, 0, 0)))); // entièrement transparente
        var grey = CoverColor.FromPixels(Solid((8, 0, 0, 0, 255), (8, 255, 255, 255, 255)))!.Value; // noir et blanc : la moyenne
        Assert.InRange(grey.R, 100, 155);
        Assert.Null(CoverColor.Dominant(null));
    }

    [Fact]
    public void MediaCoverCorners_AreAShareOfTheSize_AndAutoKeepsTheLayoutRadius()
    {
        Assert.Equal(14, MediaCoverCorners.RadiusOf("Auto", 92, 14));
        Assert.Equal(14, MediaCoverCorners.RadiusOf("n'importe quoi", 92, 14));
        Assert.Equal(0, MediaCoverCorners.RadiusOf("Square", 92, 14));
        Assert.Equal(46, MediaCoverCorners.RadiusOf("Round", 92, 14));
        Assert.True(MediaCoverCorners.RadiusOf("Small", 100, 14) < MediaCoverCorners.RadiusOf("Medium", 100, 14));
        Assert.True(MediaCoverCorners.RadiusOf("Medium", 100, 14) < MediaCoverCorners.RadiusOf("Large", 100, 14));
    }

    private static NowPlayingInfo Playing()
    {
        var art = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xFF, 0x7A, 0x59), Color.FromRgb(0x5B, 0x3C, 0xC4), 45), null, new Rect(0, 0, 200, 200));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), null, new Point(100, 100), 55, 55);
        }
        art.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(art));
        var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return new NowPlayingInfo(true, "Midnight City", "M83 · Hurry Up, We're Dreaming", image, true, true, "Hurry Up, We're Dreaming", "Spotify");
    }

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var deeper in LogicalDescendants<T>(child)) yield return deeper;
        }
    }

    private static T? FindFirst<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (FindFirst<T>(child) is { } nested) return nested;
        }
        return null;
    }

    [Fact]
    public void MediaModule_HasAHalo_ThatFollowsItsStyle() => RunOnSta(() =>
    {
        var media = new MediaWidgetContent();
        media.Update(Playing());
        var root = new Grid { Width = 400, Height = 300, Children = { media } };
        root.Resources["CoverHalo"] = true;
        root.Measure(new Size(400, 300));
        root.Arrange(new Rect(0, 0, 400, 300));
        root.UpdateLayout();
        var halo = FindFirst<CoverHaloView>(media)!;
        Assert.NotNull(halo.HaloColor);
        Assert.True(halo.IsShown);
        Assert.True(ElementUses.GetFamilies(halo).HasFlag(ElementFamily.Halo));
        Assert.True(ThemeService.IsExtra("effect.halo"));
    });

    [Fact]
    public void MediaWidget_RebuildingTheLayout_NeverThrows_AndKeepsASingleHalo() => RunOnSta(() =>
    {
        var media = new MediaWidgetContent();
        var info = Playing();
        var other = new NowPlayingInfo(true, "Autre titre", "Autre artiste", null, true, false, "Album", "Spotify");
        foreach (var layout in new[] { "Compact", "Banner", "Vinyl", "Sleeve", "Compact", "Sleeve", "Vinyl", "Banner", "Compact" })
            foreach (var progress in new[] { "Line", "Thick", "Segments", "None", "Line" })
            {
                media.ApplySettings("Classic", layout, progress, true); // 2e passage : « déjà l'enfant logique d'un autre élément »
                media.Update(info);                                       // nouvelle pochette
                media.Update(other);
                media.Measure(new Size(800, 600));
                media.Arrange(new Rect(media.DesiredSize));
                Assert.Single(LogicalDescendants<CoverHaloView>(media));
            }
        for (var i = 0; i < 5; i++) media.ApplySettings("Classic", "Vinyl", "Line", i % 2 == 0);
        Assert.Single(LogicalDescendants<CoverHaloView>(media));
        Assert.Contains(LogicalDescendants<TextBlock>(media), t => t.Text == "Autre titre");
    });
}
