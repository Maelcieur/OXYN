using System.Diagnostics;
using System.Windows;
using Oxyn.Infrastructure;
using Oxyn.Services;

namespace Oxyn;

/// <summary>Page Général : mise à jour depuis la dernière release GitHub.</summary>
public partial class SettingsWindow
{
    private UpdateSettings UpdateConfig => _widgetManager.Config.Updates;
    private UpdateInfo? _update;
    private bool _updatesLoading, _updateBusy;

    private void InitUpdates()
    {
        _updatesLoading = true;
        UpdateAutoCheck.IsChecked = UpdateConfig.AutoCheck;
        _updatesLoading = false;
        _ = RefreshUpdateAsync();
    }

    /// <summary>Interroge GitHub et affiche l'état (version installée, version publiée).</summary>
    private async Task RefreshUpdateAsync()
    {
        if (_updateBusy) return;
        UpdateStatusText.Text = "Recherche sur GitHub…";
        var current = UpdateService.CurrentVersion;
        UpdateInfo? latest;
        try { latest = await UpdateService.LatestAsync(); }
        catch (Exception ex)
        {
            Log.WarnOnce("update-check", "Mise à jour : GitHub injoignable", ex);
            _update = null;
            UpdateInstallButton.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"Version {current}. GitHub est injoignable pour le moment (connexion internet ?).";
            return;
        }
        _update = latest != null && UpdateService.IsNewer(latest, current) ? latest : null;
        UpdateInstallButton.Visibility = _update != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateStatusText.Text = _update != null
            ? $"Mise à jour disponible : version {_update.Version} (publiée le {_update.PublishedUtc.ToLocalTime():dd/MM/yyyy}). Version installée : {current}."
            : latest != null
                ? $"OXYN est à jour (version {current})."
                : $"Version {current}. Aucune version publiée sur GitHub.";
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e) => await RefreshUpdateAsync();

    private void UpdateNotes_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(UpdateService.ReleasesPage) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn("Ouverture de la page des versions impossible", ex); }
    }

    private async void UpdateInstall_Click(object sender, RoutedEventArgs e)
    {
        var update = _update;
        if (update == null || _updateBusy) return;
        var answer = MessageBox.Show(this,
            $"Télécharger et installer la version {update.Version} ?\n\nOXYN va se fermer quelques secondes, s'installer par-dessus (réglages gardés) puis se relancer tout seul.",
            "Mise à jour d'OXYN", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;

        _updateBusy = true;
        UpdateInstallButton.IsEnabled = false;
        try
        {
            var progress = new Progress<double>(p => UpdateStatusText.Text = $"Téléchargement de la version {update.Version}… {p:P0}");
            UpdateStatusText.Text = $"Téléchargement de la version {update.Version}…";
            var setup = await UpdateService.DownloadAsync(update, progress);
            UpdateStatusText.Text = "Installation…";
            if (UpdateService.StartInstall(setup, update.Version))
            {
                App.Quit();
                return;
            }
            UpdateStatusText.Text = "L'installateur n'a pas pu être lancé (détails dans le journal).";
        }
        catch (Exception ex)
        {
            Log.Warn("Mise à jour : téléchargement impossible", ex);
            UpdateStatusText.Text = $"Mise à jour impossible : {ex.Message}";
        }
        finally
        {
            _updateBusy = false;
            UpdateInstallButton.IsEnabled = true;
        }
    }

    private void UpdateAuto_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatesLoading) return;
        UpdateConfig.AutoCheck = UpdateAutoCheck.IsChecked == true;
        ScheduleSave();
    }
}
