using System.Windows.Controls;
using Oxyn.Services;

namespace Oxyn;

// Page Thème › « Coins de l'écran » : arrondi de chaque coin, couleur, écrans concernés.
public partial class SettingsWindow
{
    private void InitScreenCorners()
    {
        var s = _widgetManager.Config.ScreenCorners;
        var corners = new (string Label, double Value, Action<double> Set)[]
        {
            ("En haut à gauche", s.TopLeft, v => s.TopLeft = v), ("En haut à droite", s.TopRight, v => s.TopRight = v),
            ("En bas à gauche", s.BottomLeft, v => s.BottomLeft = v), ("En bas à droite", s.BottomRight, v => s.BottomRight = v)
        };
        var rows = corners.Select(c => (c.Label, Slider: IslandSlider(0, ScreenCornerSettings.MaxRadius, c.Value, c.Set, "0 px"))).ToList();
        var all = IslandSlider(0, ScreenCornerSettings.MaxRadius, corners.Max(c => c.Value), v =>
        {
            // Chaque curseur porte sa valeur : il se déplace et enregistre lui-même.
            foreach (var (_, dock) in rows) ((Panel)dock).Children.OfType<Slider>().First().Value = v;
        }, "0 px");

        var screens = new List<(string, string)> { ("", "Tous les écrans") };
        var number = 1;
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            screens.Add((screen.DeviceName, $"Écran {number++} · {screen.Bounds.Width} × {screen.Bounds.Height}{(screen.Primary ? " (principal)" : "")}"));
        if (s.Screen.Length > 0 && screens.All(c => c.Item1 != s.Screen)) screens.Add((s.Screen, "Écran débranché"));

        void Add(string label, string? description, System.Windows.UIElement control) => ScreenCornersRows.Children.Add(IslandRow(label, description, control));
        Add("Arrondir les coins de l'écran", "Par-dessus toutes les fenêtres ; la souris passe au travers.", IslandToggle(s.Enabled, v => s.Enabled = v));
        Add("Les quatre coins", "Règle les quatre d'un coup.", all);
        foreach (var (label, slider) in rows) Add(label, label == "En haut à gauche" ? "0 : pas d'arrondi." : null, slider);
        Add("Couleur", null, IslandColor(s.Color, v => s.Color = v));
        Add("Écran", null, IslandChoice(s.Screen, v => s.Screen = v, screens.ToArray()));
        Add("Cacher pendant un jeu ou une vidéo en plein écran", null, IslandToggle(s.HideInFullscreen, v => s.HideInFullscreen = v));
    }
}
