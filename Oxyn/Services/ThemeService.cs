using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using Oxyn.Infrastructure;
using Oxyn.Services.Styling;

namespace Oxyn.Services;

/// <summary>
/// Traduit un <see cref="ThemeSettings"/> en ressources WPF. Appliqué aux ressources de l'application
/// pour le thème global, ou aux ressources d'une seule fenêtre de widget pour un module qui a son
/// propre style : les DynamicResource des widgets trouvent d'abord la valeur de leur fenêtre.
/// </summary>
public static class ThemeService
{
    public static readonly Color DefaultGaugeStart = Color.FromRgb(0x00, 0xE0, 0xFF);
    public static readonly Color DefaultGaugeEnd = Color.FromRgb(0x8B, 0x5C, 0xFF);

    // Couleur de fond par défaut des cartes ; le dégradé (plus clair en haut) en est dérivé.
    private static readonly Color PanelBaseColor = Color.FromRgb(0x23, 0x25, 0x30);
    private static readonly Color DefaultButtonColor = Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);

    public static Color GetWindowsAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                byte a = (byte)((abgr >> 24) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte r = (byte)(abgr & 0xFF);
                if (a > 0)
                    return Color.FromRgb(r, g, b);
            }
        }
        catch (Exception ex)
        {
            // registre indisponible : on retombe sur la couleur par défaut
            Log.WarnOnce("accent-registry", "Couleur d'accentuation de Windows illisible", ex);
        }

        return DefaultGaugeStart;
    }

    /// <summary>Écrit toutes les ressources d'apparence de <paramref name="theme"/> dans <paramref name="target"/>.</summary>
    public static void ApplyTheme(ResourceDictionary target, ThemeSettings theme)
    {
        var start = Parse(theme.GaugeStartColor, DefaultGaugeStart);
        var end = Parse(theme.GaugeEndColor, DefaultGaugeEnd);
        // La couleur d'accent de l'interface (survols, menus, icônes) suit le dégradé.
        WriteAccent(target, start, end);

        target["TextBrush"] = Frozen(new SolidColorBrush(Parse(theme.TextColor, Color.FromRgb(0xE8, 0xE9, 0xEE))));
        target["SubTextBrush"] = Frozen(new SolidColorBrush(Parse(theme.SubTextColor, Color.FromRgb(0x9A, 0x9D, 0xAC))));

        target["TextFont"] = FontService.Resolve(theme.TextFont);
        target["NumberFont"] = FontService.Resolve(theme.NumberFont);

        // Fond des cartes : léger dégradé vertical, plus clair en haut, façon carte de tableau de bord.
        var panel = Parse(theme.PanelColor, PanelBaseColor);
        // Dégradé choisi : deux couleurs et un angle libres ; sinon le léger dégradé dérivé d'origine.
        target["PanelBrush"] = theme.PanelGradient
            ? Frozen(new LinearGradientBrush(
                WithAlpha(panel, theme.PanelOpacity), WithAlpha(Parse(theme.PanelColor2, panel), theme.PanelOpacity), theme.PanelGradientAngle))
            : Frozen(new LinearGradientBrush(
                WithAlpha(Mix(panel, Colors.White, 0.06), theme.PanelOpacity), WithAlpha(Mix(panel, Colors.Black, 0.3), theme.PanelOpacity), 90));
        target["ButtonBrush"] = Frozen(new SolidColorBrush(Parse(theme.ButtonColor, DefaultButtonColor)));

        // Bulles internes : tuiles (TileBrush) et lignes de listes, un peu plus marquées (TileStrongBrush).
        WriteTiles(target, theme);
        // Contour plus marqué en haut, comme un reflet de lumière sur l'arête de la carte.
        var border = Parse(theme.BorderColor, Colors.White);
        // Style « Accent » : le contour reprend le dégradé d'accent (gauche vers droite, comme les jauges).
        target["BorderBrush2"] = theme.BorderStyle == "Accent"
            ? Frozen(new LinearGradientBrush(WithAlpha(start, theme.BorderOpacity), WithAlpha(end, theme.BorderOpacity), 0))
            : Frozen(new LinearGradientBrush(
                WithAlpha(border, theme.BorderOpacity), WithAlpha(border, theme.BorderOpacity * 0.25), 90));
        target["CardBorderThickness"] = new Thickness(Math.Clamp(theme.BorderThickness, 0, 12));
        target["CardCornerRadius"] = new CornerRadius(Math.Clamp(theme.CornerRadius, 0, ConfigMigration.MaxCornerRadius));

        target["GaugeSweepAngle"] = theme.GaugeShape switch
        {
            "Full" => 360.0,
            "Half" => 180.0,
            _ => 270.0
        };
        target["GaugeThicknessScale"] = ThicknessScaleOf(theme);
        target["GaugeDesign"] = DesignOf(theme);
        target["GaugeTicks"] = theme.ShowTicks;
        target["GaugeTickDesign"] = TickDesignOf(theme);
        target["GaugeGlow"] = theme.Glow;
        target["AnimationScale"] = AnimationScaleOf(theme);
        target["AnimationEasing"] = theme.AnimationEasing;
        target["IntroAnimation"] = theme.AnimationsEnabled && theme.IntroAnimation;
    }

    private static double ThicknessScaleOf(ThemeSettings theme)
        => Math.Clamp(theme.GaugeThickness, ConfigMigration.MinGaugeThickness, ConfigMigration.MaxGaugeThickness);

    private static string DesignOf(ThemeSettings theme) => string.IsNullOrEmpty(theme.GaugeStyle) ? "Smooth" : theme.GaugeStyle;

    private static string TickDesignOf(ThemeSettings theme) => string.IsNullOrEmpty(theme.TickStyle) ? "Lines" : theme.TickStyle;

    private static double AnimationScaleOf(ThemeSettings theme)
        => theme.AnimationsEnabled
            ? (double.IsFinite(theme.AnimationSpeed) ? Math.Clamp(theme.AnimationSpeed, ConfigMigration.MinAnimationSpeed, ConfigMigration.MaxAnimationSpeed) : 1.0)
            : 0.0;

    private static void WriteTiles(ResourceDictionary target, ThemeSettings theme)
    {
        var tile = Parse(theme.TileColor, Colors.White);
        var tileOpacity = theme.ShowTiles ? Math.Clamp(theme.TileOpacity, 0, 1) : 0;
        target["TileBrush"] = Frozen(new SolidColorBrush(WithAlpha(tile, tileOpacity)));
        target["TileStrongBrush"] = Frozen(new SolidColorBrush(WithAlpha(tile, Math.Min(1, tileOpacity * 1.7))));
        target["TileBorderBrush"] = Frozen(new SolidColorBrush(WithAlpha(tile, tileOpacity * 0.75)));
    }

    // ---------- Style d'un élément : ressources locales (le contrôle les lit comme celles du module ou du thème) ----------

    // Ressources écrites par ApplyElementStyle dans chaque dictionnaire : seules celles-ci sont retirées au réglage suivant,
    // jamais une ressource que le XAML de l'élément définit lui-même.
    private static readonly ConditionalWeakTable<ResourceDictionary, HashSet<string>> WrittenByStyle = new();

    /// <summary>
    /// Pose dans <paramref name="target"/> (ressources d'un élément, d'un texte ou d'un bouton) les ressources des seules valeurs que
    /// <paramref name="own"/> modifie, calculées d'après <paramref name="theme"/> (thème du module surchargé par ces valeurs) :
    /// couleurs du texte et des boutons, polices, zones, style, épaisseur, graduations et halo des jauges, animations, et les réglages de
    /// jauge, de courbe hors thème. Les contrôles qu'il contient les lisent comme celles du module : l'élément est surchargé seul,
    /// le cas hérité (rien posé) ne change pas. Sans valeur propre (<paramref name="own"/> null), les ressources posées avant sont retirées.
    /// Le dégradé d'accent (<see cref="ApplyAccent"/>) et l'angle des jauges (<c>Movable</c>) sont traités à part.
    /// </summary>
    public static void ApplyElementStyle(ResourceDictionary target, ThemeSettings? theme, StyleValues? own)
    {
        var written = WrittenByStyle.GetValue(target, _ => new HashSet<string>());
        foreach (var key in written) target.Remove(key);
        written.Clear();
        if (own is null) return;

        void Put(string key, object value)
        {
            target[key] = value;
            written.Add(key);
        }

        if (theme is not null)
        {
            if (own.Has("color.text")) Put("TextBrush", Frozen(new SolidColorBrush(Parse(theme.TextColor, Color.FromRgb(0xE8, 0xE9, 0xEE)))));
            if (own.Has("color.subText")) Put("SubTextBrush", Frozen(new SolidColorBrush(Parse(theme.SubTextColor, Color.FromRgb(0x9A, 0x9D, 0xAC)))));
            if (own.Has("text.font")) Put("TextFont", FontService.Resolve(theme.TextFont));
            if (own.Has("text.numberFont")) Put("NumberFont", FontService.Resolve(theme.NumberFont));
            if (own.Has("color.button")) Put("ButtonBrush", Frozen(new SolidColorBrush(Parse(theme.ButtonColor, DefaultButtonColor))));
            if (own.HasAny(ZoneKeys))
            {
                var zones = new ResourceDictionary();
                WriteTiles(zones, theme);
                foreach (var key in new[] { "TileBrush", "TileStrongBrush", "TileBorderBrush" }) Put(key, zones[key]);
            }
            if (own.Has("gauge.thickness")) Put("GaugeThicknessScale", ThicknessScaleOf(theme));
            if (own.Has("gauge.style")) Put("GaugeDesign", DesignOf(theme));
            if (own.Has("gauge.ticks.show")) Put("GaugeTicks", theme.ShowTicks);
            if (own.Has("gauge.ticks.style")) Put("GaugeTickDesign", TickDesignOf(theme));
            if (own.Has("effect.glow")) Put("GaugeGlow", theme.Glow);
            if (own.Has("anim.enabled") || own.Has("anim.speed")) Put("AnimationScale", AnimationScaleOf(theme));
            if (own.Has("anim.easing")) Put("AnimationEasing", theme.AnimationEasing);
            if (own.Has("anim.enabled") || own.Has("anim.fill")) Put("IntroAnimation", theme.AnimationsEnabled && theme.IntroAnimation);
        }
        WriteExtras(own, Put);
    }

    private static readonly string[] ZoneKeys = { "card.zones.show", "card.zones.color", "card.zones.opacity" };

    // Réglages hors thème lus par les contrôles de jauge, de courbe et de barre : ressource absente = comportement d'origine.
    private static readonly (string Key, string Resource)[] ExtraResources =
    {
        ("gauge.max", "GaugeMax"), ("gauge.segmented", "GaugeSegmented"), ("graph.fill", "GraphFill"), ("graph.seconds", "GraphSeconds"),
        ("graph.smoothing", "GraphSmoothing"), ("graph.fillOpacity", "GraphFillOpacity"),
        ("effect.halo", "CoverHalo"), ("effect.haloIntensity", "CoverHaloIntensity"),
    };

    /// <summary>Vrai pour un réglage de jauge ou de courbe hors thème (maximum, segments, courbe), posable sur le thème, un module ou un élément.</summary>
    public static bool IsExtra(string key) => ExtraResources.Any(e => e.Key == key);

    private static void WriteExtras(StyleValues style, Action<string, object> put)
    {
        foreach (var (key, resource) in ExtraResources)
            if (StyleCatalog.Get(key).TryNormalize(style.GetRaw(key), out var value))
                put(resource, value);
    }

    /// <summary>
    /// Pose les réglages de jauge et de courbe hors thème (maximum, segments, surface sous la courbe) d'un style de module ou du thème
    /// dans <paramref name="target"/> (ressources d'une carte ou de l'application), pour tous les éléments dessous.
    /// </summary>
    public static void ApplyExtras(ResourceDictionary target, StyleValues? style)
    {
        var written = WrittenByStyle.GetValue(target, _ => new HashSet<string>());
        foreach (var key in written) target.Remove(key);
        written.Clear();
        if (style is null) return;
        WriteExtras(style, (key, value) =>
        {
            target[key] = value;
            written.Add(key);
        });
    }

    /// <summary>
    /// Écrit dans <paramref name="target"/> la carte de la barre de raccourcis : couleur et contour (ceux de la carte du thème tant qu'ils
    /// ne sont pas modifiés), opacités et arrondi. La couleur est celle de <paramref name="look"/> (valeurs propres du dock) sinon du thème.
    /// </summary>
    public static void ApplyDock(ResourceDictionary target, StyleValues theme, ModuleAppearance? look, double panelOpacity, double borderOpacity)
    {
        var resolver = new StyleResolver(theme);
        var panel = Parse(resolver.Get<string>("dock.color", look), PanelBaseColor);
        var border = Parse(resolver.Get<string>("dock.border.color", look), Colors.White);
        var radius = resolver.Get<double>("dock.cornerRadius", look);
        target["DockPanelBrush"] = new SolidColorBrush(WithAlpha(panel, panelOpacity));
        target["DockBorderBrush"] = new SolidColorBrush(WithAlpha(border, borderOpacity));
        target["DockCornerRadius"] = new CornerRadius(radius);
        target["DockOuterCornerRadius"] = new CornerRadius(radius + 2);
    }

    public static Color Parse(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex)!;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidCastException or ArgumentException)
        {
            Log.WarnOnce("color-parse:" + hex, $"Couleur « {hex} » invalide : valeur par défaut utilisée", ex);
            return fallback;
        }
    }

    /// <summary>Courbe d'animation choisie dans les réglages (AnimationEasing) ; null = linéaire.</summary>
    public static IEasingFunction? CreateEasing(string? name) => name switch
    {
        "Elastic" => new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 2, Springiness = 5 },
        "Bounce" => new BounceEase { EasingMode = EasingMode.EaseOut, Bounces = 2, Bounciness = 3 },
        "Back" => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 },   // dépasse un peu puis revient
        "Sine" => new SineEase { EasingMode = EasingMode.EaseInOut },                   // très douce, lente au départ
        "Snap" => new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 7 }, // presque instantanée puis se pose
        "Linear" => null,
        _ => new CubicEase { EasingMode = EasingMode.EaseOut }
    };

    /// <summary>Contour lumineux du survol « Glow » : dégradé d'accent plus opaque que le contour normal.</summary>
    public static Brush CreateHoverGlowBrush(ThemeSettings theme)
        => Frozen(new LinearGradientBrush(
            WithAlpha(Parse(theme.GaugeStartColor, DefaultGaugeStart), 0.95), WithAlpha(Parse(theme.GaugeEndColor, DefaultGaugeEnd), 0.95), 0));

    private static Color Mix(Color a, Color b, double t)
        => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>
    /// Dégradé propre à un élément de module : posé dans ses ressources, il remplace celui du thème
    /// pour tout ce qu'il contient (jauges, graphes, boutons, accents).
    /// </summary>
    public static void ApplyAccent(ResourceDictionary target, string? startHex, string? endHex)
    {
        string[] keys = { "GaugeStartColor", "GaugeEndColor", "GaugeGradientBrush", "GaugeGradientVerticalBrush", "AccentBrush", "AccentBrush2", "AccentColor" };
        if (string.IsNullOrEmpty(startHex) && string.IsNullOrEmpty(endHex))
        {
            foreach (var key in keys) target.Remove(key);
            return;
        }

        // Une seule couleur choisie : elle sert aux deux bouts du dégradé.
        var start = Parse(startHex ?? endHex, DefaultGaugeStart);
        var end = Parse(endHex ?? startHex, DefaultGaugeEnd);
        WriteAccent(target, start, end);
    }

    /// <summary>Écrit le dégradé d'accent (jauges, graphes, boutons, accents) et ses dérivés dans <paramref name="target"/>.</summary>
    private static void WriteAccent(ResourceDictionary target, Color start, Color end)
    {
        var gradient = Frozen(new LinearGradientBrush(start, end, 0));
        target["GaugeStartColor"] = start;
        target["GaugeEndColor"] = end;
        target["GaugeGradientBrush"] = gradient;
        // Vertical, du bas (début) vers le haut (fin) : pour les curseurs de volume.
        target["GaugeGradientVerticalBrush"] = Frozen(new LinearGradientBrush(end, start, 90));
        target["AccentBrush"] = gradient;
        target["AccentBrush2"] = gradient;
        target["AccentColor"] = start;
    }

    private static Color WithAlpha(Color color, double opacity)
    {
        var alpha = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
