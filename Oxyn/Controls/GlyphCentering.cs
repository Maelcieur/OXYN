using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;

namespace Oxyn.Controls;

/// <summary>
/// Centre verticalement le dessin réel des chiffres d'un TextBlock. Un TextBlock centré l'est sur sa hauteur de ligne (jambages et
/// espace au-dessus des majuscules compris) : les chiffres paraissent alors trop bas. Ici, l'écart entre le centre de la ligne et le
/// centre de l'encre des glyphes est compensé par une translation, recalculée quand la police, la taille ou le texte changent.
/// </summary>
public static class GlyphCentering
{
    /// <summary>Glyphes de référence : même hauteur pour toutes les valeurs, pour que le texte ne bouge pas d'un chiffre à l'autre.</summary>
    private const string DigitSample = "0123456789";

    public static void Attach(TextBlock text, string? sample = null)
    {
        var reference = sample ?? DigitSample;
        void Update()
        {
            var y = Offset(text, reference);
            if (text.RenderTransform is TranslateTransform t && !t.IsFrozen) t.Y = y;
            else text.RenderTransform = new TranslateTransform(0, y);
        }
        // Un changement de police ou de taille change la taille du texte : SizeChanged suffit, sans abonnement global qui retiendrait
        // le TextBlock (DependencyPropertyDescriptor.AddValueChanged garde une référence forte).
        text.SizeChanged += (_, _) => Update();
        text.Loaded += (_, _) => Update();
        Update();
    }

    /// <summary>Décalage vertical (px) qui amène le centre de l'encre des glyphes au centre de la ligne.</summary>
    public static double Offset(TextBlock text, string sample)
    {
        try
        {
            var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
            var formatted = new FormattedText(sample, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, text.FontSize,
                Brushes.White, 1.0);
            var ink = formatted.BuildGeometry(new Point(0, 0)).Bounds;
            if (ink.IsEmpty || formatted.Height <= 0) return 0;
            return Math.Round(formatted.Height / 2 - (ink.Top + ink.Bottom) / 2, 1);
        }
        catch (Exception)
        {
            return 0; // police introuvable ou indisponible : on garde le centrage de ligne
        }
    }
}
