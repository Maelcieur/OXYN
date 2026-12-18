using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Lit la taille d'origine (en DIP) d'un texte de module sur l'élément <see cref="TextPart"/> de l'aperçu : c'est ce que fournit
/// <see cref="InspectorSources.BaseTextSize"/>. <see cref="FontScaler"/> mémorise cette taille avant de la modifier ; à défaut (texte jamais
/// redimensionné, ou mécanisme changé), la taille affichée est ramenée à l'origine en divisant par les facteurs appliqués.
/// </summary>
public static class TextSizeProbe
{
    private static readonly DependencyProperty? BaseSize = typeof(FontScaler)
        .GetField("BaseSizeProperty", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as DependencyProperty;

    /// <summary>Taille d'origine du texte de clé <paramref name="partKey"/> (clé sans « text: ») sous <paramref name="root"/> ; null si le texte est introuvable.</summary>
    public static double? Find(DependencyObject? root, string partKey, InspectorSources sources)
    {
        if (root is null) return null;
        foreach (var text in Descendants(root).OfType<TextBlock>())
        {
            if (TextPart.GetKey(text) != partKey) continue;
            if (BaseSize is not null && text.GetValue(BaseSize) is double stored)
                return double.IsNaN(stored) ? text.FontSize /* jamais redimensionné : taille d'origine */ : stored;
            var factor = InspectorModel.TextScaleFactor(sources, StyleAdaptersKey(partKey));
            return factor > 0 ? text.FontSize / factor : text.FontSize;
        }
        return null;
    }

    private static string StyleAdaptersKey(string partKey) => Oxyn.Services.Styling.StyleAdapters.TextKey(partKey);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = root is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(root) : 0;
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }
}
