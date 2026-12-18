using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Services.Styling;

namespace Oxyn.Controls;

/// <summary>
/// Halo flou de la couleur dominante d'une pochette, à poser derrière elle (module « Lecture en cours »). Activé et réglé
/// par le style du module (<c>effect.halo</c> et <c>effect.haloIntensity</c>, ressources <c>CoverHalo</c> et <c>CoverHaloIntensity</c>) ;
/// désactivé, il est masqué et ne coûte rien.
/// </summary>
public sealed class CoverHaloView : Border
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.Register(
        nameof(Enabled), typeof(bool), typeof(CoverHaloView), new PropertyMetadata(false, (d, _) => ((CoverHaloView)d).Refresh()));

    public static readonly DependencyProperty IntensityProperty = DependencyProperty.Register(
        nameof(Intensity), typeof(double), typeof(CoverHaloView), new PropertyMetadata(0.6, (d, _) => ((CoverHaloView)d).Refresh()));

    private Color? _color;

    public CoverHaloView()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        ElementUses.SetFamilies(this, ElementFamily.Halo);
        SetResourceReference(EnabledProperty, "CoverHalo");
        SetResourceReference(IntensityProperty, "CoverHaloIntensity");
    }

    public bool Enabled { get => (bool)GetValue(EnabledProperty); set => SetValue(EnabledProperty, value); }

    public double Intensity { get => (double)GetValue(IntensityProperty); set => SetValue(IntensityProperty, value); }

    /// <summary>Couleur dominante de la pochette (null : pas de pochette, pas de halo).</summary>
    public Color? HaloColor
    {
        get => _color;
        set
        {
            _color = value;
            Refresh();
        }
    }

    /// <summary>Le halo est affiché (activé, avec une couleur).</summary>
    public bool IsShown => Visibility == Visibility.Visible;

    private void Refresh()
    {
        if (!Enabled || _color is not { } c)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        var brush = new RadialGradientBrush { RadiusX = 0.5, RadiusY = 0.5, GradientOrigin = new Point(0.5, 0.5), Center = new Point(0.5, 0.5) };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, c.R, c.G, c.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xA0, c.R, c.G, c.B), 0.6));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, c.R, c.G, c.B), 1));
        brush.Freeze();
        Background = brush;
        Opacity = double.IsFinite(Intensity) ? Math.Clamp(Intensity, 0, 1) : 0.6;
        Visibility = Visibility.Visible;
    }
}
