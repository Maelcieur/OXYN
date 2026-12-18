using System.Windows;
using System.Windows.Media;

namespace Oxyn.Controls;

/// <summary>
/// Image vivante d'une partie d'une carte pour l'aperçu de l'éditeur. Le cadre des éléments (<see cref="ModuleCard.PartBounds"/>) et cette image
/// partent des mêmes coordonnées : ce que l'éditeur encadre est ce qu'il montre.
/// </summary>
public static class PreviewSnapshot
{
    /// <summary>
    /// Pinceau montrant <paramref name="region"/> (repère de <paramref name="card"/>) étirée sur toute la surface peinte.
    /// Le repère d'une zone absolue d'un pinceau de visuel est celui du PARENT du visuel : la position de la carte dans son parent (une carte centrée dans une
    /// fenêtre plus large qu'elle) décale l'image. On l'ajoute à la zone, sinon l'image et les cadres des éléments ne se superposent pas.
    /// </summary>
    public static VisualBrush Create(Visual card, Rect region)
    {
        var offset = VisualTreeHelper.GetOffset(card);
        return new VisualBrush(card)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(region.X + offset.X, region.Y + offset.Y, region.Width, region.Height)
        };
    }
}
