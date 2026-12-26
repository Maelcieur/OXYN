using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Qui a besoin de quel paramètre : la règle générale est la table « paramètre → familles » (<see cref="StyleFamilies"/>) croisée avec les
/// familles réellement présentes dans le widget ou l'élément (<see cref="WidgetFamilies"/>). Ce fichier ne garde que les EXCEPTIONS que
/// les familles ne peuvent pas exprimer, chacune justifiée ci-dessous. Une propriété ne doit jamais être proposée sans effet.
/// </summary>
public static class InspectorApplicability
{
    /// <summary>
    /// Familles d'un élément quand le widget n'a pas pu être relevé (hors interface) : approximation d'après le type de l'élément
    /// (un anneau contient sa valeur en texte, la barre de lecture ses temps…).
    /// </summary>
    public static ElementFamily FamiliesOfKind(StyleTarget kind, string elementKey, string? moduleId, string? blockType)
    {
        if (blockType is not null) return WidgetFamilies.OfBlock(blockType);
        if (elementKey.StartsWith("text:", StringComparison.Ordinal)) return ElementFamily.Text;
        if (elementKey.StartsWith("button:", StringComparison.Ordinal)) return ElementFamily.Button;
        if (IsTimeBar(moduleId, elementKey)) return ElementFamily.TimeBar | ElementFamily.Text;
        if (moduleId == "visualizer" && elementKey == "spectrum") return ElementFamily.Spectrum;
        return kind switch
        {
            StyleTarget.Jauge => ElementFamily.Gauge | ElementFamily.Text,
            StyleTarget.Barre => ElementFamily.Bar | ElementFamily.Text,
            StyleTarget.Courbe => ElementFamily.Curve,
            StyleTarget.Texte => ElementFamily.Text,
            StyleTarget.Bouton => ElementFamily.Button,
            StyleTarget.Liste => ElementFamily.List | ElementFamily.Text | ElementFamily.Zone,
            StyleTarget.Image => ElementFamily.Image,
            _ => ElementFamily.None
        };
    }

    /// <summary>Barre de temps du lecteur (module « Lecture en cours »).</summary>
    public static bool IsTimeBar(string? moduleId, string elementKey)
        => moduleId == "media" && elementKey == "progress";

    /// <summary>
    /// Exceptions propres à un élément, appliquées en plus des familles. <paramref name="blockType"/> : forme du bloc ajouté
    /// (« Ring », « Bar », « Header »…), null pour un autre élément.
    /// </summary>
    public static bool Applies(StyleProperty property, StyleTarget kind, string elementKey, string? moduleId, string? blockType)
    {
        var isText = elementKey.StartsWith("text:", StringComparison.Ordinal);
        var isButton = elementKey.StartsWith("button:", StringComparison.Ordinal);
        var isBlock = blockType is not null || elementKey.StartsWith("block:", StringComparison.Ordinal);

        switch (property.Key)
        {
            case "element.scale":
                return !isText && !isButton; // un texte a sa taille en points, un bouton n'est pas mis à l'échelle
            case "text.size" or "text.custom" or "text.uppercase":
                // Seuls les textes de la carte (TextPart) et les blocs de texte ajoutés les lisent, pas un conteneur. Un anneau, une barre ou
                // une courbe ajoutés gardent leur libellé et leur taille propres (champs du bloc) sans ces trois réglages.
                return isText || blockType is "Value" or "Big" or "Header" or "Text" or "Action" or "Notifications";
            case "button.textColor" or "button.hoverColor" or "button.glyph":
                return isButton || isBlock; // lus sur chaque bouton, pas sur le conteneur
            case "element.color":
                // Couleur propre d'une jauge, d'une barre, d'une courbe ou d'un texte ; pas d'une liste ni d'une image.
                return kind is StyleTarget.Jauge or StyleTarget.Barre or StyleTarget.Courbe or StyleTarget.Texte;
            case "card.zones.show" or "card.zones.color" or "card.zones.opacity":
                // Les zones (TileBrush) sont des fonds posés par les styles XAML ou des ressources : aucun contrôle ne les signale.
                // Elles concernent la carte, les conteneurs, les listes et la piste de la barre de lecture, jamais un texte ni un bloc.
                if (kind == StyleTarget.Barre) return IsTimeBar(moduleId, elementKey);
                return kind == StyleTarget.Carte || (!isText && !isBlock);
            default:
                return true;
        }
    }
}
