using System.ComponentModel;
using System.Windows;
using Oxyn.Infrastructure;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Fenêtre de premier lancement (et « Confidentialité et connexions » rouvrable) : liste les connexions externes d'OXYN et laisse
/// choisir la vérification des mises à jour, les suggestions de recherche, la lecture du jeton de Claude Code et le démarrage avec
/// Windows. Les réglages sont écrits dans la configuration à la validation ; l'appelant l'enregistre.
/// </summary>
public partial class PrivacyWindow : Window
{
    private readonly AppConfig _config;
    private readonly StartupService _startup;
    private bool _applied;

    public PrivacyWindow(AppConfig config, StartupService startup, bool firstRun)
    {
        InitializeComponent();
        _config = config;
        _startup = startup;

        if (!firstRun)
        {
            TitleText.Text = "Connexions et confidentialité";
            IntroText.Text = "Voici les connexions qu'OXYN peut faire vers Internet ou vers d'autres logiciels de ce PC.";
        }
        UpdatesCheck.IsChecked = config.Updates.AutoCheck;
        SuggestionsCheck.IsChecked = config.SearchBar.Suggestions;
        ClaudeCheck.IsChecked = config.Privacy.AllowClaudeToken;
        StartupCheck.IsChecked = startup.IsEnabled;
    }

    /// <summary>Vrai si les choix ont été appliqués à la configuration (validation ou fermeture de la fenêtre).</summary>
    public bool Applied => _applied;

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        Apply();
        DialogResult = true;
    }

    /// <summary>Fermer la fenêtre garde les choix affichés (par défaut : mises à jour oui, le reste non) : elle ne revient pas à chaque lancement.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        Apply();
        base.OnClosing(e);
    }

    private void Apply()
    {
        if (_applied) return;
        _applied = true;
        _config.Updates.AutoCheck = UpdatesCheck.IsChecked == true;
        _config.SearchBar.Suggestions = SuggestionsCheck.IsChecked == true;
        var claudeBefore = _config.Privacy.AllowClaudeToken;
        _config.Privacy.AllowClaudeToken = ClaudeCheck.IsChecked == true;
        _config.Privacy.FirstRunDone = true;

        var startup = StartupCheck.IsChecked == true;
        if (startup != _startup.IsEnabled && !_startup.SetEnabled(startup))
            MessageBox.Show(this, "Windows a refusé de modifier le démarrage automatique (stratégie du PC ?). Le réglage n'a pas été changé.",
                "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);

        Log.Info($"Connexions choisies : mises à jour {(_config.Updates.AutoCheck ? "oui" : "non")}, suggestions {(_config.SearchBar.Suggestions ? "oui" : "non")}, " +
                 $"jeton Claude {(_config.Privacy.AllowClaudeToken ? "autorisé" : "refusé")}, démarrage avec Windows {(startup ? "oui" : "non")}.");
        if (claudeBefore != _config.Privacy.AllowClaudeToken) ClaudeUsageService.NotifyConsentChanged();
    }
}
