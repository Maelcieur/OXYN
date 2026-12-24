namespace Oxyn.Services;

/// <summary>Coins arrondis posés sur les bords de l'écran : un rayon par coin (0 = coin droit). Tout changement s'applique tout de suite.</summary>
public sealed class ScreenCornerSettings : ObservableSettings
{
    public const double MaxRadius = 100;

    private bool _enabled, _hideInFullscreen = true;
    private double _topLeft = 18, _topRight = 18, _bottomLeft = 18, _bottomRight = 18;
    private string _color = "#FF000000", _screen = "";

    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public double TopLeft { get => _topLeft; set => Set(ref _topLeft, Radius(value)); }
    public double TopRight { get => _topRight; set => Set(ref _topRight, Radius(value)); }
    public double BottomLeft { get => _bottomLeft; set => Set(ref _bottomLeft, Radius(value)); }
    public double BottomRight { get => _bottomRight; set => Set(ref _bottomRight, Radius(value)); }
    public string Color { get => _color; set => Set(ref _color, value ?? "#FF000000"); }
    /// <summary>Nom de l'écran (« \\.\DISPLAY2 ») ; vide = tous les écrans.</summary>
    public string Screen { get => _screen; set => Set(ref _screen, value ?? ""); }
    /// <summary>Coins droits pendant un jeu ou une vidéo en plein écran.</summary>
    public bool HideInFullscreen { get => _hideInFullscreen; set => Set(ref _hideInFullscreen, value); }

    private static double Radius(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, MaxRadius) : 18;
}
