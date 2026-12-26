using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn;

/// <summary>
/// Propriétés attachées lues par l'index de recherche des Paramètres (voir SettingsWindow.Search.cs).
/// Posées sur une carte (<c>Border</c> au style Card) pour enrichir ce que l'index déduit tout seul
/// de son titre et de ses textes.
/// </summary>
public static class SettingsSearch
{
    /// <summary>Mots-clés ou synonymes (séparés par des espaces) qui mènent à la carte, ex. « prix tarif kwh ».</summary>
    public static readonly DependencyProperty KeywordsProperty = DependencyProperty.RegisterAttached(
        "Keywords", typeof(string), typeof(SettingsSearch), new PropertyMetadata(null));

    public static string? GetKeywords(DependencyObject d) => (string?)d.GetValue(KeywordsProperty);
    public static void SetKeywords(DependencyObject d, string? value) => d.SetValue(KeywordsProperty, value);

    /// <summary>
    /// Module auquel la carte est propre (onglet Général de Personnaliser) : le résultat sélectionne ce module,
    /// sinon la carte n'apparaîtrait pas (elle est masquée pour les autres modules).
    /// </summary>
    public static readonly DependencyProperty ModuleProperty = DependencyProperty.RegisterAttached(
        "Module", typeof(string), typeof(SettingsSearch), new PropertyMetadata(null));

    public static string? GetModule(DependencyObject d) => (string?)d.GetValue(ModuleProperty);
    public static void SetModule(DependencyObject d, string? value) => d.SetValue(ModuleProperty, value);

    /// <summary>Titre à utiliser quand la carte n'a pas de titre visible (ou pour en imposer un autre).</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.RegisterAttached(
        "Title", typeof(string), typeof(SettingsSearch), new PropertyMetadata(null));

    public static string? GetTitle(DependencyObject d) => (string?)d.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject d, string? value) => d.SetValue(TitleProperty, value);

    /// <summary>Vrai : le texte de cet élément n'est pas indexé (bandeaux répétés, libellés sans intérêt).</summary>
    public static readonly DependencyProperty IgnoreProperty = DependencyProperty.RegisterAttached(
        "Ignore", typeof(bool), typeof(SettingsSearch), new PropertyMetadata(false));

    public static bool GetIgnore(DependencyObject d) => (bool)d.GetValue(IgnoreProperty);
    public static void SetIgnore(DependencyObject d, bool value) => d.SetValue(IgnoreProperty, value);

    // ---------- Catalogue des propriétés de style ----------

    /// <summary>
    /// Une entrée de recherche tirée du catalogue des propriétés de style : <see cref="Global"/> mène à la page Thème (propriété du thème),
    /// sinon à l'éditeur d'un widget. <see cref="Path"/> est le chemin affiché, <see cref="Keywords"/> les mots cherchés (libellé, rubrique,
    /// valeurs possibles et synonymes).
    /// </summary>
    public sealed record CatalogEntry(StyleProperty Property, string Title, string Path, string Keywords, bool Global);

    /// <summary>Synonymes ajoutés aux mots d'une propriété (clé du catalogue ou son préfixe suivi de « * »).</summary>
    private static readonly (string Pattern, string Words)[] Synonyms =
    {
        ("effect.glow", "halo lueur lumineux brillance glow néon"),
        ("sensorbars.glow", "halo lueur lumineux brillance glow"),
        ("effect.shadow.*", "ombre portée ombrage profondeur"),
        ("card.cornerRadius", "arrondi coins angles rayon rond"),
        ("sensorbars.cornerRadius", "arrondi coins angles rayon rond"),
        ("gauge.ticks.*", "graduations repères traits échelle marques"),
        ("gauge.thickness", "épaisseur largeur trait anneau"),
        ("gauge.shape", "forme arc cercle demi-cercle anneau"),
        ("gauge.style", "style lisse segments néon aiguille compteur"),
        ("card.border.*", "contour bordure cadre liseré"),
        ("card.zones.*", "zones bulles tuiles internes"),
        ("card.color*", "fond panneau dégradé"),
        ("card.opacity", "transparence fond opacité"),
        ("text.font", "police typographie caractères"),
        ("text.numberFont", "police chiffres nombres"),
        ("text.scale", "taille texte grandeur échelle"),
        ("text.size", "taille texte points pt grandeur"),
        ("anim.*", "animation mouvement vitesse durée transition"),
        ("color.accent*", "accent dégradé couleur principale"),
        ("element.scale", "taille échelle agrandir réduire"),
        ("element.hidden", "masquer cacher afficher visible"),
    };

    private static bool Matches(string pattern, string key)
        => pattern.EndsWith('*') ? key.StartsWith(pattern[..^1], StringComparison.Ordinal) : key == pattern;

    /// <summary>Pages qui ont déjà leurs propres entrées d'index : leurs propriétés de style ne sont pas ajoutées ici.</summary>
    private static bool IsIndexedElsewhere(StyleProperty property)
        => property.Key.StartsWith("dock.", StringComparison.Ordinal) || property.Key.StartsWith("alert.", StringComparison.Ordinal)
           || property.Key.StartsWith("deck.", StringComparison.Ordinal) || property.Key is "text.relativeScale";

    /// <summary>Entrées de recherche de tout le catalogue : une par propriété, avec son libellé, sa rubrique et ses valeurs possibles.</summary>
    public static IReadOnlyList<CatalogEntry> CatalogEntries(Func<string, string> moduleLabel)
    {
        var entries = new List<CatalogEntry>();
        foreach (var property in StyleCatalog.All)
        {
            if (IsIndexedElsewhere(property) || SettingPlaces.IsRetired(property.Key) || SettingPlaces.IsDuplicate(property.Key, property.Module)) continue;
            if (property.Key is "element.hidden" or "element.color") continue; // la case de l'élément dans la liste ; la couleur de ses jauges et textes
            var section = InspectorSection.TitleOf(property.Section);
            var global = StyleAdapters.LinkOfKey(property.Key) is not null || ThemeService.IsExtra(property.Key);
            var path = global ? $"Thème › {section}"
                : property.Module is { } module ? $"Widgets › {moduleLabel(module)} › {PlaceLabel(property)}"
                : $"Widgets › Éditeur › {section}";
            var words = new StringBuilder();
            words.Append(section).Append(' ').Append(path).Append(' '); // « distance lune » trouve l'option « Distance à la Terre » de la Lune
            foreach (var choice in property.Choices) words.Append(choice.Label).Append(' ');
            foreach (var (pattern, extra) in Synonyms)
                if (Matches(pattern, property.Key)) words.Append(extra).Append(' ');
            entries.Add(new CatalogEntry(property, property.Label, path, words.ToString(), global));
        }
        return entries;
    }

    /// <summary>Où se trouve l'option d'un widget dans l'éditeur : l'élément qui la porte, « Carte » ou « Contenu ».</summary>
    private static string PlaceLabel(StyleProperty property)
        => SettingPlaces.ElementOf(property.Key) is { } element ? Oxyn.Controls.Movable.LabelFor(element, property.Module)
            : SettingPlaces.ScopeOf(property) == ModuleScope.Card ? "Carte" : "Contenu";

    /// <summary>Minuscules sans accents : « Électricité » et « electricite » se retrouvent.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c == '’' ? '\'' : char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Mots normalisés entourés d'espaces (ponctuation = séparateur) : une recherche « cle » trouve « clé API »
    /// mais pas « cercle » ; on compare donc des débuts de mots.
    /// </summary>
    public static string Tokenize(string? text)
    {
        var sb = new StringBuilder(" ");
        foreach (var c in Normalize(text))
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return sb.Append(' ').ToString();
    }

    /// <summary>
    /// Textes visibles d'un élément (descriptions, libellés, puces) pour la correspondance. Les listes générées
    /// sont ignorées.
    /// </summary>
    public static void CollectText(DependencyObject root, StringBuilder sb)
    {
        if (root is ItemsControl || GetIgnore(root)) return;

        switch (root)
        {
            case SettingRow row:
                // Libellé et description de la ligne, puis son contrôle (texte de puces, etc.).
                sb.Append(row.Label).Append(' ').Append(row.Description).Append(' ');
                if (row.Content is DependencyObject inner) CollectText(inner, sb);
                else if (row.Content is string rowText) sb.Append(rowText).Append(' ');
                return;
            case TextBlock textBlock:
                sb.Append(textBlock.Text).Append(' ');
                return;
            case ContentControl { Content: string text }:
                sb.Append(text).Append(' ');
                return;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject element) CollectText(element, sb);
            else if (child is string text) sb.Append(text).Append(' ');
        }
    }
}

/// <summary>Contour animé d'une seconde environ, posé par-dessus un élément pour le repérer après une recherche.</summary>
internal sealed class FlashAdorner : Adorner
{
    private readonly Pen _pen;
    private readonly double _radius;

    private FlashAdorner(FrameworkElement element, Brush brush) : base(element)
    {
        IsHitTestVisible = false;
        // Un adorneur plutôt qu'un changement de bordure : les cartes intégrées n'ont plus de bordure.
        _pen = new Pen(brush, 2.5);
        _radius = (element as Border)?.CornerRadius.TopLeft + 3 ?? 8;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var size = AdornedElement.RenderSize;
        drawingContext.DrawRoundedRectangle(null, _pen, new Rect(-3, -3, size.Width + 6, size.Height + 6), _radius, _radius);
    }

    public static void Flash(FrameworkElement element)
    {
        var layer = AdornerLayer.GetAdornerLayer(element);
        if (layer is null) return;

        var brush = element.TryFindResource("UiAccent") as Brush ?? Brushes.White;
        var adorner = new FlashAdorner(element, brush) { Opacity = 0 };
        layer.Add(adorner);

        // Deux pulsations puis extinction, le tout en ~1,2 s.
        var animation = new DoubleAnimationUsingKeyFrames();
        foreach (var (seconds, value) in new[] { (0.0, 0.0), (0.15, 1.0), (0.4, 0.25), (0.65, 1.0), (1.2, 0.0) })
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(value, TimeSpan.FromSeconds(seconds)));
        animation.Completed += (_, _) => layer.Remove(adorner);
        adorner.BeginAnimation(OpacityProperty, animation);
    }
}
