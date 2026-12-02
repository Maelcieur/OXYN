using System.ComponentModel;
using System.Windows;
using Oxyn.Services;

namespace Oxyn;

// Pages Énergie, Barre de raccourcis, Alertes et Général (FPS, éléments masqués).
public partial class SettingsWindow
{
    private void OnPowerSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        ScheduleSave();
        UpdateLifetimeDetails();
    }

    /// <summary>D'où vient le cumul depuis la mise en service : mesuré, journal Windows, extrapolé.</summary>
    private void UpdateLifetimeDetails()
    {
        var fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        if (_widgetManager.GetPowerLifetime() is not { } life)
        {
            LifetimeDetailsText.Text = "Date de mise en service inconnue : indique-la ci-dessus.";
            return;
        }

        var logLine = life.LogFrom is { } logFrom
            ? $"Journal Windows (depuis le {logFrom.ToString("d MMMM yyyy", fr)}) : {life.LoggedHours.ToString("N0", fr)} h allumé"
            : "Journal Windows : en cours de lecture ou indisponible";
        LifetimeDetailsText.Text =
            $"Depuis le {life.Since.ToString("d MMMM yyyy", fr)} : ≈ {life.Cost.ToString("N2", fr)} € · {life.Kwh.ToString("N0", fr)} kWh · {life.Hours.ToString("N0", fr)} h\n" +
            $"Dont jour : {life.DayHours.ToString("N0", fr)} h · soir : {life.NightHours.ToString("N0", fr)} h\n" +
            $"{logLine}\n" +
            $"Extrapolé avant le journal : {life.ExtrapolatedHours.ToString("N0", fr)} h\n" +
            $"Mesuré par OXYN : {life.MeasuredHours.ToString("N1", fr)} h\n" +
            $"Puissance moyenne appliquée au passé : {life.PastAverageWatts.ToString("N0", fr)} W";
    }

    private void ResetPower_Click(object sender, RoutedEventArgs e)
    {
        // Confirmation en deux clics, sans boîte de dialogue.
        if (!_confirmPowerReset)
        {
            _confirmPowerReset = true;
            ResetPowerButton.Content = "Cliquer à nouveau pour confirmer";
            return;
        }

        _confirmPowerReset = false;
        ResetPowerButton.Content = "Réinitialiser session, jour et mois";
        _widgetManager.ResetPowerUsage();
    }

    // ---------- Barre de raccourcis ----------

    private void DockOpacitySlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _refreshingFromProfile) return;
        _widgetManager.SetDockOpacity(DockPanelOpacitySlider.Value, DockBorderOpacitySlider.Value);
    }

    private void DockStyle_RadioChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _refreshingFromProfile) return;
        ApplyDockStyleFromControls();
    }

    private void DockStyle_SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _refreshingFromProfile) return;
        ApplyDockStyleFromControls();
    }

    private void ApplyDockStyleFromControls()
    {
        var orientation = OrientationVertical.IsChecked == true ? "Vertical" : "Horizontal";
        var direction = DirDown.IsChecked == true ? "Down"
            : DirLeft.IsChecked == true ? "Left"
            : DirRight.IsChecked == true ? "Right"
            : "Up";

        _widgetManager.SetDockStyle(orientation, direction, IconSizeSlider.Value, IconSpacingSlider.Value);
    }

    // ---------- Général : mesure des FPS ----------

    private bool _fpsPermissionGranted;

    private void UpdateFpsStatus()
    {
        if (FpsService.HasPermission)
        {
            FpsStatusText.Text = "Mesure autorisée. Lance un jeu : ses FPS s'affichent dans la tuile du module.";
            FpsPermissionButton.Visibility = Visibility.Collapsed;
        }
        else if (_fpsPermissionGranted)
        {
            FpsStatusText.Text = "Compte ajouté. Déconnecte-toi de Windows puis reconnecte-toi (ou redémarre) pour que l'autorisation prenne effet.";
            FpsPermissionButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            FpsStatusText.Text = "Mesure non autorisée : la tuile FPS reste vide.";
            FpsPermissionButton.Visibility = Visibility.Visible;
        }
    }

    private async void FpsPermission_Click(object sender, RoutedEventArgs e)
    {
        FpsPermissionButton.IsEnabled = false;
        FpsStatusText.Text = "Confirme dans la fenêtre de Windows (mot de passe administrateur si demandé)…";
        try
        {
            _fpsPermissionGranted = await FpsService.RequestPermissionAsync();
            if (!_fpsPermissionGranted)
            {
                FpsStatusText.Text = "Autorisation non accordée (confirmation refusée ou échec). Tu peux réessayer.";
                return;
            }
            UpdateFpsStatus();
        }
        finally
        {
            FpsPermissionButton.IsEnabled = true;
        }
    }

    // ---------- Alertes ----------

    private void OnAlertSettingsChanged(object? sender, PropertyChangedEventArgs e) => ScheduleSave();

    private void ResetAlertLook_Click(object sender, RoutedEventArgs e)
    {
        var a = _widgetManager.Config.Alerts;
        var defaults = new AlertSettings();
        a.BackgroundColor = defaults.BackgroundColor;
        a.BackgroundOpacity = defaults.BackgroundOpacity;
        a.CornerRadius = defaults.CornerRadius;
        a.AutoAccent = defaults.AutoAccent;
        a.AccentColor = defaults.AccentColor;
        a.ShowBorder = defaults.ShowBorder;
        a.ShowGlow = defaults.ShowGlow;
        a.Position = defaults.Position;
        a.Scale = defaults.Scale;
    }

    private void TestAlert_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<AlertKind>(tag, out var kind))
            _widgetManager.ShowSampleAlert(kind);
    }

    // ---------- Général : éléments masqués ----------

    /// <summary>
    /// Section « Éléments masqués » : chaque sortie audio et chaque application masquée a sa ligne et son bouton
    /// « Réafficher » ; « Tout réafficher » par groupe quand il y en a plusieurs.
    /// </summary>
    private void BuildHiddenItems()
    {
        var host = HiddenItemsHost;
        host.Children.Clear();
        var devices = _widgetManager.HiddenAudioDevices();
        var apps = _widgetManager.HiddenVolumeMixerApps();

        if (devices.Count == 0 && apps.Count == 0)
        {
            host.Children.Add(new Controls.SettingRow { Label = "Aucun élément masqué",
                Description = "Les sorties audio et les applications du mixeur masquées depuis leur module apparaissent ici." });
            return;
        }

        System.Windows.Controls.Button Show(string text, Action action)
        {
            var button = new System.Windows.Controls.Button { Content = text };
            button.Click += (_, _) => action();
            return button;
        }

        foreach (var (id, name) in devices)
            host.Children.Add(new Controls.SettingRow { Label = name, Description = "Sortie audio masquée",
                Content = Show("Réafficher", () => _widgetManager.ShowAudioDevice(id)) });
        if (devices.Count > 1)
            host.Children.Add(new Controls.SettingRow { Label = "Toutes les sorties audio",
                Content = Show("Tout réafficher", _widgetManager.ResetHiddenAudioDevices) });

        foreach (var app in apps)
            host.Children.Add(new Controls.SettingRow { Label = app, Description = "Application masquée du mixeur de volume",
                Content = Show("Réafficher", () => _widgetManager.ShowVolumeMixerApp(app)) });
        if (apps.Count > 1)
            host.Children.Add(new Controls.SettingRow { Label = "Toutes les applications du mixeur",
                Content = Show("Tout réafficher", _widgetManager.ResetHiddenVolumeMixerApps) });
    }

}
