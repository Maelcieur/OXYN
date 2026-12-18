using System.Diagnostics;
using System.Windows;
using Oxyn.Infrastructure;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Message d'erreur d'OXYN avec le bouton « Copier le rapport » (version, pile d'appels, 200 dernières lignes du journal). Le rapport
/// est aussi écrit dans le dossier des rapports (logs\rapports).
/// </summary>
public partial class ErrorReportWindow : Window
{
    private readonly string _report;
    private readonly string? _savedPath;

    private ErrorReportWindow(string title, string message, string report, string? savedPath)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        _report = report;
        _savedPath = savedPath;
        SavedText.Text = savedPath is null ? "" : $"Rapport enregistré : {savedPath}";
        FolderButton.IsEnabled = savedPath is not null;
    }

    /// <summary>
    /// Affiche le message avec le bouton de copie ; le rapport est préparé et enregistré avant l'affichage. Ne lève jamais d'exception
    /// (en dernier recours : une boîte de message simple). Renvoie le chemin du rapport enregistré.
    /// </summary>
    public static string? Show(string title, string message, Exception? exception, string context)
    {
        string? saved = null;
        try
        {
            var report = CrashReport.Build(exception, context);
            saved = CrashReport.Save(report);
            new ErrorReportWindow(title, message, report, saved).ShowDialog();
        }
        catch (Exception ex)
        {
            Log.Warn("Fenêtre d'erreur indisponible", ex);
            MessageBox.Show(message, "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        return saved;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_report);
            CopyButton.Content = "Rapport copié";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            CopyButton.Content = "Presse-papiers occupé : réessaie"; // un autre programme le tient
        }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (_savedPath is null) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_savedPath}\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn("Ouverture du dossier des rapports impossible", ex); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
