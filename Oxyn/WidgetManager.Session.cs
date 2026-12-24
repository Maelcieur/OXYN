using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Oxyn.Widgets;

namespace Oxyn;

// Vie du gestionnaire vis-à-vis du système : pause au verrouillage et en veille, écrans changés, rythme des lectures,
// fraîcheur des capteurs et actions des clics sur les modules.
public sealed partial class WidgetManager
{
    private int _hardwareFailures;
    private DateTime? _hardwareLastOk;
    private bool _sensorsWereStale;
    private DateTime _lastNetInfoUtc;


    // ---------- Pause au verrouillage et en veille ----------

    private void StartSessionWatch()
    {
        SessionActivity.Start();
        SessionActivity.PausedChanged += OnSessionPaused;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void StopSessionWatch()
    {
        SessionActivity.PausedChanged -= OnSessionPaused;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _displayTimer?.Stop();
    }

    private IEnumerable<DispatcherTimer?> PausableTimers()
    {
        yield return _clockTimer;
        yield return _muteTimer;
    }

    /// <summary>
    /// Session verrouillée ou PC en veille : minuteurs, ping, lectures et météo s'arrêtent (les animations et la capture
    /// audio du visualiseur le font d'elles-mêmes). Au retour tout repart et une lecture complète est faite.
    /// </summary>
    private void OnSessionPaused(bool paused)
    {
        if (_disposed) return;
        foreach (var timer in PausableTimers())
        {
            if (timer is null) continue;
            if (paused) timer.Stop(); else timer.Start();
        }
        _sensorLoop.SetPaused(paused);
        _weather?.SetPaused(paused);
        _island?.SetSuspended(paused || _desktopWidgetsHidden);
        SuspendScreenCorners();
        Log.Info(paused ? "Session verrouillée ou PC en veille : lectures suspendues" : "Session reprise : lectures relancées");
        if (!paused) RefreshAll();
    }

    // ---------- Rythme des lectures ----------

    /// <summary>Un module affiche des mesures matérielles, réseau ou disque : lecture rapide ; sinon lecture ralentie.</summary>
    private bool AnySensorConsumer()
        => Live<CpuWidgetContent>().Any() || Live<GpuWidgetContent>().Any() || Live<RamWidgetContent>().Any()
           || Live<NetworkWidgetContent>().Any() || Live<DiskWidgetContent>().Any() || Live<PowerWidgetContent>().Any()
           || Live<SensorBarsWidgetContent>().Any() || Live<TemperatureWidgetContent>().Any()
           || AnyDesign() || IslandSensors.Any() || _sensorCatalogWanted || _config.Alerts.CpuEnabled || _config.Alerts.GpuEnabled;

    private void UpdateSensorInterval()
    {
        _sensorLoop.SetHardwareFast(AnySensorConsumer());
    }

    // ---------- Fraîcheur des capteurs ----------

    /// <summary>Lectures en échec deux fois de suite : les modules alimentés par les capteurs sont atténués avec l'heure de la dernière lecture fiable.</summary>
    private void UpdateSensorFreshness()
    {
        var stale = _hardwareFailures >= 2;
        if (!stale && !_sensorsWereStale) return;
        _sensorsWereStale = stale;
        foreach (var content in Live<UIElement>().Where(c => c is CpuWidgetContent or GpuWidgetContent or RamWidgetContent
                     or SensorBarsWidgetContent or TemperatureWidgetContent).OfType<FrameworkElement>())
            DataFreshness.MarkStale(content, stale, _hardwareLastOk);
    }

    // ---------- Clic sur un module ----------

    /// <summary>Vrai si la fenêtre Paramètres est affichée : les clics servent alors à sélectionner le module.</summary>
    private static bool IsSettingsOpen()
        => Application.Current?.Windows.OfType<SettingsWindow>().Any(w => w.IsVisible) == true;

    private void OnWidgetClicked(string id, object? clickedItem = null)
    {
        WidgetClicked?.Invoke(id); // sélection dans les Paramètres (comportement d'origine)
        if (ClickRuns(id, clickedItem, IsSettingsOpen())) RunClickAction(id, clickedItem);
    }

    /// <summary>Les Paramètres ouverts, le clic sélectionne le module, sauf sur un élément du calendrier (jour, flèche, rendez-vous), qui garde son rôle.</summary>
    internal static bool ClickRuns(string id, object? clickedItem, bool settingsOpen)
        => !settingsOpen || (id == "calendar" && clickedItem is Widgets.CalendarTarget);

    /// <summary>Clic simple sur un module du bureau : ouvre l'outil Windows correspondant ou rafraîchit les données.</summary>
    private void RunClickAction(string id, object? clickedItem = null)
    {
        try
        {
            switch (id)
            {
                case "cpu" or "gpu" or "ram":
                    Open("taskmgr.exe");
                    break;
                case "network":
                    Open("ms-settings:network");
                    break;
                case "disk":
                    // Le lecteur cliqué (anneau ou ligne du disque) ; à défaut, le lecteur système.
                    var drive = clickedItem is Widgets.DiskWidgetContent.DriveRow { Name: { Length: 2 } name } && name[1] == ':' && char.IsLetter(name[0])
                        ? name + "\\"
                        : System.IO.Path.GetPathRoot(Environment.SystemDirectory);
                    Open("explorer.exe", $"\"{drive}\"");
                    break;
                case "calendar":
                    // Jour, rendez-vous ou flèche cliqués (seulement sur le bureau : l'écran de la Switch n'est qu'un affichage).
                    if (_windows.TryGetValue(id, out var calendarWindow) && calendarWindow.ModuleContent is CalendarWidgetContent calendar)
                        calendar.HandleClick(clickedItem);
                    break;
                case "weather" or "airquality" or "sun":
                    if (_weather is not null) _weather.RefreshAsync().Forget("actualisation");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Action du clic sur le module « {id} » impossible", ex);
        }

        static void Open(string file, string? arguments = null)
            => Process.Start(new ProcessStartInfo { FileName = file, Arguments = arguments ?? "", UseShellExecute = true })?.Dispose();
    }
}
