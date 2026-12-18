using System.Windows;
using Oxyn.Infrastructure;
using Oxyn.Services;

namespace Oxyn;

/// <summary>Page Général : démarrage avec Windows, fenêtre « Connexions et confidentialité » et consentement au jeton de Claude Code.</summary>
public partial class SettingsWindow
{
    private readonly StartupService _startupService = new();
    private bool _privacyLoading;

    private void InitPrivacy()
    {
        _privacyLoading = true;
        StartupCheck.IsChecked = _startupService.IsEnabled;
        ClaudeTokenCheck.IsChecked = _widgetManager.Config.Privacy.AllowClaudeToken;
        _privacyLoading = false;
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_privacyLoading) return;
        var wanted = StartupCheck.IsChecked == true;
        if (_startupService.SetEnabled(wanted)) return;
        // Le registre a refusé (stratégie d'entreprise) : l'interrupteur reprend l'état réel.
        Log.WarnOnce("startup-toggle", "Démarrage avec Windows : modification refusée par le registre");
        _privacyLoading = true;
        StartupCheck.IsChecked = _startupService.IsEnabled;
        _privacyLoading = false;
        MessageBox.Show(this, "Windows a refusé la modification du démarrage automatique (stratégie de l'ordinateur ?).", "OXYN",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OpenPrivacy_Click(object sender, RoutedEventArgs e)
    {
        App.ShowPrivacy();
        // La fenêtre peut avoir changé ces réglages : les interrupteurs les relisent à son retour.
        InitPrivacy();
    }

    private void ClaudeToken_Changed(object sender, RoutedEventArgs e)
    {
        if (_privacyLoading) return;
        var allowed = ClaudeTokenCheck.IsChecked == true;
        if (_widgetManager.Config.Privacy.AllowClaudeToken == allowed) return;
        _widgetManager.Config.Privacy.AllowClaudeToken = allowed;
        ScheduleSave();
        ClaudeUsageService.NotifyConsentChanged();
    }
}
