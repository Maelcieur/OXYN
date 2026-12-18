using System.Windows;
using System.Windows.Media;

namespace Oxyn.Controls.Editor;

/// <summary>Couleurs de l'éditeur (palette des Paramètres, accent #5B8DEF) et accès aux styles de <c>Themes/SettingsStyles.xaml</c>.</summary>
internal static class EditorResources
{
    public static readonly SolidColorBrush Text = Frozen(0xE7, 0xE8, 0xEB);
    public static readonly SolidColorBrush Muted = Frozen(0x9A, 0x9D, 0xA7);
    public static readonly SolidColorBrush Faint = Frozen(0x6A, 0x6D, 0x77);
    public static readonly SolidColorBrush Accent = Frozen(0x5B, 0x8D, 0xEF);
    public static readonly SolidColorBrush AccentSoft = Frozen(0x5B, 0x8D, 0xEF, 0x30);
    public static readonly SolidColorBrush Line = Frozen(0x2C, 0x2E, 0x34);
    public static readonly SolidColorBrush Panel = Frozen(0x20, 0x21, 0x26);
    public static readonly SolidColorBrush Window = Frozen(0x1A, 0x1B, 0x1F);
    public static readonly SolidColorBrush Field = Frozen(0x2A, 0x2B, 0x31);
    public static readonly SolidColorBrush Soft = Frozen(0xFF, 0xFF, 0xFF, 0x1C);
    public static readonly SolidColorBrush Hover = Frozen(0xFF, 0xFF, 0xFF, 0x0F);

    private static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Dictionnaire des styles des Paramètres, chargé une seule fois par thread (un dictionnaire WPF n'est pas partageable entre threads).</summary>
    [ThreadStatic] private static ResourceDictionary? _styles;

    /// <summary>
    /// Rend les styles des Paramètres (interrupteur, puces, curseur, champs…) disponibles sous <paramref name="element"/> : ils y sont déjà
    /// quand l'application les a fusionnés ; sinon (tests, fenêtre isolée) le dictionnaire est ajouté aux ressources de l'élément.
    /// </summary>
    public static void Ensure(FrameworkElement element)
    {
        if (Application.Current?.TryFindResource("InputBg") is not null) return;
        _styles ??= new ResourceDictionary { Source = new Uri("pack://application:,,,/Oxyn;component/Themes/SettingsStyles.xaml", UriKind.Absolute) };
        if (!element.Resources.MergedDictionaries.Contains(_styles)) element.Resources.MergedDictionaries.Add(_styles);
    }

    public static Style? StyleOf(FrameworkElement owner, string key) => owner.TryFindResource(key) as Style;
}
