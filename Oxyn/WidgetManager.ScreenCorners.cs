using System.ComponentModel;

namespace Oxyn;

// Coins arrondis de l'écran : suivent les réglages, les écrans, le mode console et le verrouillage.
public partial class WidgetManager
{
    private ScreenCorners? _screenCorners;

    private void StartScreenCorners()
    {
        _screenCorners = new ScreenCorners(_config.ScreenCorners);
        _config.ScreenCorners.PropertyChanged += OnScreenCornersChanged;
        SuspendScreenCorners();
        _screenCorners.Apply();
    }

    private void StopScreenCorners()
    {
        _config.ScreenCorners.PropertyChanged -= OnScreenCornersChanged;
        _screenCorners?.Close();
        _screenCorners = null;
    }

    private void SuspendScreenCorners() => _screenCorners?.SetSuspended(_desktopWidgetsHidden || Services.SessionActivity.IsPaused);

    private void OnScreenCornersChanged(object? sender, PropertyChangedEventArgs e)
    {
        _configStore.RequestSave();
        _screenCorners?.Apply();
    }
}
