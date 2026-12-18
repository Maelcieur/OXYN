using System.Windows;
using Oxyn.Services.Styling;

namespace Oxyn.Controls;

/// <summary>
/// Déclaration explicite d'une famille que le type du contrôle ne dit pas (un élément peint avec le dégradé d'accent sans être une jauge :
/// jour du calendrier, trotteuse de l'horloge, éclair de la souris…). À poser à côté du code de l'élément ; tout le reste est déduit.
/// </summary>
public static class ElementUses
{
    public static readonly DependencyProperty FamiliesProperty = DependencyProperty.RegisterAttached(
        "Families", typeof(ElementFamily), typeof(ElementUses), new PropertyMetadata(ElementFamily.None));

    public static ElementFamily GetFamilies(DependencyObject d) => (ElementFamily)d.GetValue(FamiliesProperty);
    public static void SetFamilies(DependencyObject d, ElementFamily value) => d.SetValue(FamiliesProperty, value);
}
