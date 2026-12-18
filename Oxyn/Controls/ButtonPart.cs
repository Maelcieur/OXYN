using System.Windows;
using System.Windows.Media;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Controls;

/// <param name="Disc">Bouton rond au dégradé (lecture / pause) : le fond remplace le dégradé, le survol (baisse d'opacité) n'est pas réglable.</param>
public sealed record ButtonPartInfo(string Key, string Label, double IconSize = 14, bool Disc = false)
{
    public bool HasHover => !Disc;
}

/// <summary>
/// Marque un bouton d'un module (ButtonPart.Key="hide"…) pour qu'il puisse être masqué, changer de fond, de
/// couleur de texte, de couleur au survol et d'icône depuis l'onglet « Boutons » de Personnaliser (valeurs de
/// <c>ElementStyles</c>, voir <see cref="StyleAdapters.ButtonLookOf"/>). Sans réglage, le bouton garde exactement son rendu d'origine.
/// </summary>
/// <remarks>
/// Couleurs : appliquées en redéfinissant, dans les ressources du bouton seul, les pinceaux que son style
/// utilise déjà (ButtonBrush = fond, AccentBrush = survol, TextBrush = texte et icônes) ; le dégradé d'accent
/// (GaugeGradientBrush) n'est plus détourné : seul un accent propre au bouton le redéfinit. Le fond du disque a son
/// propre réglage (DiscBrush). Le survol, le style et le modèle d'origine continuent de fonctionner tels quels.
/// Lecture / pause : deux clés (« play » quand rien ne joue, « pause » pendant la lecture) car le bouton
/// change d'icône ; la clé est mise à jour par le widget, chaque état a donc son propre réglage.
/// Muet : « muted » (application coupée, le bouton montre 🔇) et « sound » (son actif, le bouton montre 🔊).
/// </remarks>
public static class ButtonPart
{
    // ---------- Clé ----------

    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(ButtonPart), new PropertyMetadata(null, OnKeyChanged));

    public static string? GetKey(DependencyObject d) => (string?)d.GetValue(KeyProperty);
    public static void SetKey(DependencyObject d, string? value) => d.SetValue(KeyProperty, value);

    /// <summary>La clé d'un bouton a changé (lecture ↔ pause, muet ↔ son) : la carte du module réapplique le style.</summary>
    public static readonly RoutedEvent KeyChangedEvent = EventManager.RegisterRoutedEvent(
        "KeyChanged", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ButtonPart));

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is not null && d is UIElement element)
            element.RaiseEvent(new RoutedEventArgs(KeyChangedEvent));
    }

    // ---------- Affichage (masquage demandé par l'utilisateur + visibilité voulue par le widget) ----------

    public static readonly DependencyProperty HiddenProperty = DependencyProperty.RegisterAttached(
        "Hidden", typeof(bool), typeof(ButtonPart), new PropertyMetadata(false, OnVisibilityInputChanged));

    public static readonly DependencyProperty WantedProperty = DependencyProperty.RegisterAttached(
        "Wanted", typeof(bool), typeof(ButtonPart), new PropertyMetadata(true, OnVisibilityInputChanged));

    public static bool GetHidden(DependencyObject d) => (bool)d.GetValue(HiddenProperty);
    public static void SetHidden(DependencyObject d, bool value) => d.SetValue(HiddenProperty, value);

    /// <summary>Visibilité voulue par le widget lui-même (ex. « Fermer Spotify » seulement si Spotify joue) ; sans effet si le bouton est masqué.</summary>
    public static bool GetWanted(DependencyObject d) => (bool)d.GetValue(WantedProperty);
    public static void SetWanted(DependencyObject d, bool value) => d.SetValue(WantedProperty, value);

    private static void OnVisibilityInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is UIElement element)
            element.Visibility = GetWanted(element) && !GetHidden(element) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Couleur de l'icône du bouton rond (lecture / pause), lue par le widget ----------

    public static readonly DependencyProperty IconBrushProperty = DependencyProperty.RegisterAttached(
        "IconBrush", typeof(Brush), typeof(ButtonPart), new PropertyMetadata(null, OnIconBrushChanged));

    public static Brush? GetIconBrush(DependencyObject d) => (Brush?)d.GetValue(IconBrushProperty);
    public static void SetIconBrush(DependencyObject d, Brush? value) => d.SetValue(IconBrushProperty, value);

    public static readonly RoutedEvent IconBrushChangedEvent = EventManager.RegisterRoutedEvent(
        "IconBrushChanged", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ButtonPart));

    private static void OnIconBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is UIElement element) element.RaiseEvent(new RoutedEventArgs(IconBrushChangedEvent));
    }

    // ---------- Fond du bouton rond (lecture / pause) ----------

    /// <summary>Fond choisi pour un bouton rond (null = dégradé d'accent) : lu par le modèle du bouton, qui n'emprunte plus l'accent.</summary>
    public static readonly DependencyProperty DiscBrushProperty = DependencyProperty.RegisterAttached(
        "DiscBrush", typeof(Brush), typeof(ButtonPart), new PropertyMetadata(null));

    /// <summary>Vrai quand <see cref="DiscBrushProperty"/> est posé (condition du déclencheur du modèle).</summary>
    public static readonly DependencyProperty HasDiscBrushProperty = DependencyProperty.RegisterAttached(
        "HasDiscBrush", typeof(bool), typeof(ButtonPart), new PropertyMetadata(false));

    public static Brush? GetDiscBrush(DependencyObject d) => (Brush?)d.GetValue(DiscBrushProperty);
    public static bool GetHasDiscBrush(DependencyObject d) => (bool)d.GetValue(HasDiscBrushProperty);

    private static void SetDiscBrush(DependencyObject d, Brush? brush)
    {
        d.SetValue(DiscBrushProperty, brush);
        d.SetValue(HasDiscBrushProperty, brush is not null);
    }

    // ---------- Boutons personnalisables ----------

    /// <summary>Boutons personnalisables de chaque module, dans l'ordre d'affichage.</summary>
    public static readonly Dictionary<string, ButtonPartInfo[]> ByModule = new()
    {
        ["audio"] = new ButtonPartInfo[]
        {
            new("active", "Sortie par défaut (ligne en cours d'utilisation)"),
            new("use", "Autres sorties (ligne à cliquer)"),
            new("hide", "Bouton ✕ (masquer le périphérique)", 12),
        },
        ["volumemixer"] = new ButtonPartInfo[]
        {
            new("muted", "Muet (application coupée)"),
            new("sound", "Son (application active)"),
            new("hide", "Bouton ✕ (masquer l'application)", 12),
        },
        ["media"] = new ButtonPartInfo[]
        {
            new("previous", "Précédent", 12),
            new("play", "Lecture (rien ne joue)", 16, Disc: true),
            new("pause", "Pause (pendant la lecture)", 16, Disc: true),
            new("next", "Suivant", 12),
            new("stopSpotify", "Fermer Spotify", 12),
            new("shuffle", "Aléatoire", 12),
            new("repeat", "Répétition", 12),
        },
    };

    // ---------- Application d'un style ----------

    private sealed record Saved(object? Content, string? Glyph, object? Icon);

    private static readonly DependencyProperty SavedProperty = DependencyProperty.RegisterAttached(
        "Saved", typeof(Saved), typeof(ButtonPart), new PropertyMetadata(null));

    private static readonly DependencyProperty TouchedProperty = DependencyProperty.RegisterAttached(
        "Touched", typeof(bool), typeof(ButtonPart), new PropertyMetadata(false));

    private static readonly Dictionary<string, SolidColorBrush> Brushes = new();

    /// <summary>Pinceau figé et partagé pour une couleur (même instance d'un appel à l'autre : aucune notification inutile).</summary>
    private static Brush? BrushOf(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        if (!Brushes.TryGetValue(hex, out var brush))
        {
            brush = new SolidColorBrush(ThemeService.Parse(hex, Colors.White));
            brush.Freeze();
            Brushes[hex] = brush;
        }
        return brush;
    }

    /// <summary>
    /// Applique <paramref name="style"/> au bouton (null ou par défaut : rend son aspect d'origine, s'il avait été modifié).
    /// Peut être appelée autant de fois que nécessaire.
    /// </summary>
    /// <remarks>
    /// Le dégradé d'accent du bouton (<see cref="StyleAdapters.ButtonLook.AccentStart"/>) est posé dans ses ressources comme celui d'un
    /// élément : le disque et les icônes « Néon » prennent donc la couleur d'accent résolue pour le bouton (le sien, celui de l'élément,
    /// du module ou du thème). Le fond du disque a son propre réglage (<see cref="DiscBrushProperty"/>) : il ne remplace plus
    /// <c>GaugeGradientBrush</c>, qui reste l'accent.
    /// </remarks>
    public static void Apply(Button button, ButtonPartInfo info, StyleAdapters.ButtonLook style)
    {
        var custom = !style.IsDefault;
        if (!custom && !(bool)button.GetValue(TouchedProperty)) return; // rien n'a jamais été changé : on ne touche à rien
        button.SetValue(TouchedProperty, custom);

        var resources = button.Resources;
        // Accent, puis valeurs de thème propres au bouton (polices, couleurs, zones…) : ce que le bouton ne règle pas reste hérité.
        ThemeService.ApplyAccent(resources, style.AccentStart, style.AccentEnd);
        ThemeService.ApplyElementStyle(resources, style.Theme, style.Own);

        var ink = BrushOf(style.Foreground);
        if (info.Disc)
        {
            // Disque au dégradé : le fond remplace le dégradé (réglage propre) ; l'icône est dessinée par le widget (IconBrush).
            SetDiscBrush(button, BrushOf(style.Background));
        }
        else
        {
            if (BrushOf(style.Background) is { } background) resources["ButtonBrush"] = background;
            else if (style.Own is null || !style.Own.Has("color.button")) resources.Remove("ButtonBrush");
            if (BrushOf(style.HoverBackground) is { } hover) resources["AccentBrush"] = hover;
        }
        if (!info.Disc)
        {
            if (ink is not null) resources["TextBrush"] = ink;
            else if (style.Own is null || !style.Own.Has("color.text")) resources.Remove("TextBrush");
        }
        SetIconBrush(button, ink);

        ApplyGlyph(button, info, style);
        SetHidden(button, style.Hidden);
    }

    private static void ApplyGlyph(Button button, ButtonPartInfo info, StyleAdapters.ButtonLook style)
    {
        var saved = (Saved?)button.GetValue(SavedProperty);
        var glyph = style.Glyph;
        // Bouton qui est une ligne entière (sorties audio) : son contenu n'est jamais remplacé par une icône.
        if (saved is null && button.Content is Panel) return;

        // Déjà affichée : rien à refaire (évite de recréer l'icône à chaque rafraîchissement).
        if (!string.IsNullOrEmpty(glyph) && !BrandIcons.IsBrand(glyph) && saved is not null && saved.Glyph == glyph && ReferenceEquals(button.Content, saved.Icon))
            return;

        if (!string.IsNullOrEmpty(glyph) && ShortcutIcons.CreateCustom(glyph, info.IconSize, BrandIcons.IsBrand(glyph) ? style.Foreground : null) is { } icon)
        {
            // On garde le contenu d'origine, une seule fois, pour pouvoir le rétablir.
            var original = saved is null ? button.Content : saved.Content;
            button.SetValue(SavedProperty, new Saved(original, glyph, icon));
            button.Content = icon;
        }
        else if (saved is not null)
        {
            button.Content = saved.Content;
            button.ClearValue(SavedProperty);
        }
    }
}
