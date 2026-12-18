using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Oxyn.Services.ConsoleMode;

namespace Oxyn;

public partial class App : Application
{
    private SingleInstance? _singleInstance;
    private WidgetManager? _widgetManager;
    private TrayIconService? _trayIcon;
    private SettingsWindow? _settingsWindow;
    private DateTime _lastErrorDialog = DateTime.MinValue;
    private bool _startupComplete;
    private readonly StartupService _startup = new();
    // Activation (second lancement) reçue avant que le gestionnaire de modules existe : traitée une fois prêt.
    private bool _openSettingsWhenReady;

    /// <summary>
    /// Vrai dès qu'OXYN se ferme (Quitter, fermeture de session) : WPF ferme alors lui-même les
    /// fenêtres des modules, ce qui ne doit pas être pris pour un redémarrage d'Explorer.
    /// </summary>
    public static bool IsExiting { get; private set; }

    /// <summary>Quelques secondes après le démarrage : bulle si une version plus récente est publiée sur GitHub.</summary>
    private async Task CheckForUpdateLater()
    {
        try
        {
            var settings = _widgetManager?.Config.Updates;
            if (settings is not { AutoCheck: true }) return;
            await Task.Delay(TimeSpan.FromSeconds(8));
            var update = await UpdateService.AvailableAsync();
            if (update == null) return;
            Log.Info($"Mise à jour disponible : {update.Version} ({update.Tag}).");
            TrayIconService.ShowNotice($"Mise à jour {update.Version} disponible : Paramètres → Système → Mises à jour.");
        }
        catch (Exception ex)
        {
            Log.Warn("Recherche de mise à jour au démarrage", ex);
        }
    }

    /// <summary>Quitte OXYN (menu de l'icône, bouton des Paramètres).</summary>
    public static void Quit()
    {
        IsExiting = true;
        Current.Shutdown();
    }

    /// <summary>Quitte puis relance OXYN (après une restauration de réglages) : le nouveau processus attend la fin de celui-ci.</summary>
    public static void Restart()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & start \"\" \"{exe}\"") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn("Relance d'OXYN impossible", ex);
        }
        Quit();
    }

    /// <summary>
    /// Ouvre la fenêtre « Connexions et confidentialité » (celle du premier lancement) : à brancher sur un bouton des Paramètres
    /// (page Général) ; les choix sont enregistrés à la validation.
    /// </summary>
    public static void ShowPrivacy()
    {
        if (Current is App { _widgetManager: { } manager } app) app.ShowPrivacyWindow(manager, firstRun: false);
    }

    private void ShowPrivacyWindow(WidgetManager manager, bool firstRun)
    {
        new PrivacyWindow(manager.Config, _startup, firstRun).ShowDialog();
        manager.SaveConfig();
    }

    /// <summary>
    /// Premier lancement : la fenêtre des connexions externes, une seule fois (drapeau dans la configuration). Ignorée avec
    /// <c>--no-first-run</c> ou OXYN_SKIP_FIRST_RUN=1 (instances de test automatisées).
    /// </summary>
    private void ShowFirstRunThenCheckUpdates(string[] args)
    {
        var manager = _widgetManager;
        if (manager is null) return;
        var skip = args.Contains("--no-first-run", StringComparer.OrdinalIgnoreCase)
                   || Environment.GetEnvironmentVariable("OXYN_SKIP_FIRST_RUN") == "1";
        if (manager.Config.Privacy.FirstRunDone || skip)
        {
            CheckForUpdateLater().Forget("recherche de mise à jour");
            return;
        }
        // Après le démarrage complet : la fenêtre ne bloque ni les modules ni l'icône de la zone de notification.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            try { ShowPrivacyWindow(manager, firstRun: true); }
            catch (Exception ex) { Log.Warn("Fenêtre de premier lancement en échec", ex); }
            CheckForUpdateLater().Forget("recherche de mise à jour");
        });
    }

    /// <summary>
    /// Fichiers de données illisibles trouvés au chargement : l'utilisateur en est prévenu, et se voit proposer la dernière copie valide
    /// (une seule fois par fichier). Vrai si une restauration a été faite : OXYN redémarre.
    /// </summary>
    private bool WarnAboutCorruptFiles()
    {
        var restored = false;
        foreach (var (path, copy) in JsonFile.CorruptedThisSession.DistinctBy(c => c.Path))
        {
            var name = Path.GetFileName(path);
            if (JsonFile.PendingRestore(path) is { } pending)
            {
                var answer = MessageBox.Show(
                    $"Le fichier « {name} » d'OXYN était illisible : OXYN a démarré avec des valeurs par défaut (le fichier abîmé est gardé : {Path.GetFileName(copy)}).\n\n" +
                    $"Une copie valide du {pending.Date:dd/MM/yyyy à HH:mm} existe. La restaurer ? OXYN va redémarrer.",
                    "OXYN", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer == MessageBoxResult.Yes && JsonFile.Restore(path)) restored = true;
                else JsonFile.DiscardRestore(path);
            }
            else
            {
                MessageBox.Show(
                    $"Le fichier « {name} » d'OXYN était illisible : OXYN a démarré avec des valeurs par défaut. Le fichier abîmé est gardé dans {Path.GetDirectoryName(path)} sous le nom {Path.GetFileName(copy)} ; aucune copie valide n'était disponible.",
                    "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        return restored;
    }

    /// <summary>Reprise des réglages de SysDeck au premier lancement après le renommage : journalisée et annoncée (plus silencieuse).</summary>
    private static void ReportLegacyMigration()
    {
        switch (AppPaths.LegacyMigration)
        {
            case LegacyMigrationResult.Moved:
                Log.Info("Anciens réglages SysDeck déplacés vers le dossier d'OXYN.");
                TrayIconService.ShowNotice("Tes réglages SysDeck ont été repris dans OXYN.");
                break;
            case LegacyMigrationResult.Copied:
                Log.Warn("Anciens réglages SysDeck copiés (dossier verrouillé) : l'ancien dossier est conservé.");
                TrayIconService.ShowNotice("Tes réglages SysDeck ont été copiés dans OXYN (l'ancien dossier est conservé).");
                break;
            case LegacyMigrationResult.Failed:
                Log.Error($"Reprise des réglages SysDeck impossible : {AppPaths.LegacyMigrationDetail}");
                MessageBox.Show(
                    "OXYN n'a pas pu reprendre tes réglages de SysDeck (dossier utilisé par un autre programme ?).\n\n" +
                    "Ton ancien dossier est intact : %AppData%\\SysDeck. OXYN démarre avec des réglages neutres ; pour retrouver les anciens, " +
                    "ferme OXYN puis copie le contenu de %AppData%\\SysDeck dans %AppData%\\Oxyn.",
                    "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        RegisterGlobalErrorHandlers();
        ConfigStore.AnySaveFailed += OnConfigSaveFailed;

        try
        {
            // AppPaths.DataDir crée le dossier de données (variable OXYN_DATA_DIR invalide, droits...) :
            // sans ce try, l'erreur sortirait comme un plantage muet au démarrage.
            _ = AppPaths.DataDir;
            // Lancé par l'entrée Run « --recover-console » après un plantage en mode console : reprise seule, puis fin.
            if (Oxyn.Services.ConsoleMode.ConsoleRecovery.RunIfRequested(e.Args)) { Shutdown(); return; }
            _singleInstance = new SingleInstance(() => Dispatcher.BeginInvoke(OpenSettings));
        }
        catch (Exception ex)
        {
            var folder = Environment.GetEnvironmentVariable("OXYN_DATA_DIR");
            Log.Error("Dossier de données inutilisable", ex);
            MessageBox.Show($"OXYN ne peut pas utiliser son dossier de données"
                            + (string.IsNullOrWhiteSpace(folder) ? "" : $" (« {folder} », défini par OXYN_DATA_DIR)")
                            + $" :\n{ex.Message}\n\nVérifiez que le dossier existe, est accessible en écriture, ou supprimez la variable OXYN_DATA_DIR.",
                "OXYN", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (!_singleInstance.IsFirst)
        {
            // OXYN tourne déjà : on lui demande d'ouvrir ses Paramètres et on s'arrête là.
            _singleInstance.ActivateFirstInstance();
            Shutdown();
            return;
        }

        Log.Info($"Démarrage d'OXYN {typeof(App).Assembly.GetName().Version} (données : {AppPaths.DataDir})");

        // Mode console interrompu (plantage, coupure) : écrans, icônes et audio sont remis AVANT de créer les modules.
        var consoleService = new ConsoleModeService();
        try
        {
            if (Oxyn.Services.ConsoleMode.ConsoleRecovery.RecoverAtStartup(consoleService)) Log.Info("Mode console : configuration d'avant le plantage restaurée.");
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : reprise au démarrage en échec", ex);
        }

        // Accord pour le jeton de Claude Code et clé Voicemod personnelle : lus dans la configuration, une fois les modules créés
        // (les premières lectures, pendant la construction, sont refaites juste après).
        ClaudeUsageService.ConsentProvider = () => _widgetManager?.Config.Privacy.AllowClaudeToken == true;
        string? cachedProtectedKey = null, cachedKey = null;
        VoicemodService.CustomKeyProvider = () =>
        {
            if (_widgetManager?.Config.Voicemod is not { } voicemod) return null;
            if (voicemod.CustomKeyProtected != cachedProtectedKey)   // déchiffrement DPAPI seulement quand la valeur change
            {
                cachedProtectedKey = voicemod.CustomKeyProtected;
                cachedKey = voicemod.CustomKey;
            }
            return cachedKey;
        };

        try
        {
            Oxyn.ConsoleMode.CursorHider.RepairAfterCrash();   // curseur resté invisible après un plantage ?
            _widgetManager = new WidgetManager(consoleService);
        }
        catch (Exception ex)
        {
            Log.Error("Échec du démarrage", ex);
            ErrorReportWindow.Show("OXYN n'a pas pu démarrer", $"{ex.Message}\n\nDétails dans {AppPaths.LogDir}\\oxyn.log", ex, "démarrage");
            Shutdown(1);
            return;
        }
        if (_widgetManager.Config.Privacy.AllowClaudeToken) ClaudeUsageService.NotifyConsentChanged();
        if (_widgetManager.Config.Voicemod.CustomKeyProtected is not null) _widgetManager.Voicemod.Reconnect();

        _trayIcon = new TrayIconService();
        _trayIcon.SettingsRequested += OpenSettings;
        _trayIcon.ExitRequested += Quit;
        SessionEnding += (_, _) => IsExiting = true;
        _widgetManager.CustomizeRequested += id =>
        {
            OpenSettings();
            _settingsWindow?.ShowModule(id);
        };

        // « Oxyn.exe --settings » ouvre directement les Paramètres (raccourci, tests) ; « --settings=systeme » ouvre cette page du menu.
        var settingsArg = e.Args.FirstOrDefault(a => a.StartsWith("--settings=", StringComparison.OrdinalIgnoreCase));
        if (_openSettingsWhenReady || settingsArg is not null || e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            OpenSettings();
            if (settingsArg is not null) _settingsWindow?.ShowPage(settingsArg["--settings=".Length..]);
        }

        _widgetManager.EnsureTvDisabledIfConfigured();
        ReportLegacyMigration();
        _startupComplete = true;

        // Réglage illisible : prévenir, proposer la dernière copie valide (restaurée = redémarrage, rien d'autre à faire ici).
        if (WarnAboutCorruptFiles())
        {
            Restart();
            return;
        }
        ShowFirstRunThenCheckUpdates(e.Args);
    }

    /// <summary>
    /// Toute exception non rattrapée est journalisée (pile complète). Celles du thread d'interface sont absorbées
    /// une fois OXYN démarré : un widget qui échoue ne doit pas faire disparaître tous les autres. Pendant le
    /// démarrage, ou pour une erreur fatale (mémoire...), on n'absorbe rien : continuer à moitié initialisé
    /// cacherait le vrai problème.
    /// </summary>
    private void RegisterGlobalErrorHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Exception non gérée (interface)", args.Exception);
            if (!_startupComplete || args.Exception is OutOfMemoryException or AccessViolationException or System.Runtime.InteropServices.SEHException)
                return; // non absorbée : WPF termine l'application après la journalisation
            args.Handled = true;
            ShowErrorReport(args.Exception, "interface");
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            // Une tâche lancée sans await a échoué : journalisée avec sa pile, puis le rapport est proposé (au lieu d'être avalée).
            var error = args.Exception.Flatten();
            Log.Error("Exception non observée (tâche)", error);
            args.SetObserved();
            if (_startupComplete) Dispatcher.BeginInvoke(() => ShowErrorReport(error.InnerException ?? error, "tâche en arrière-plan"));
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var exception = args.ExceptionObject as Exception;
            Log.Error($"Exception fatale (arrêt : {args.IsTerminating})", exception);
            Log.Flush();
            // Plus d'interface possible : le rapport est écrit dans le dossier des rapports (logs\rapports).
            if (args.IsTerminating && CrashReport.Save(CrashReport.Build(exception, "erreur fatale")) is { } path)
                Log.Info($"Rapport d'erreur enregistré : {path}");
        };
    }

    /// <summary>
    /// Propose le rapport d'erreur (fenêtre avec copie et enregistrement). Une erreur qui se répète à chaque rafraîchissement
    /// ne doit pas ouvrir une fenêtre par seconde : une seule fois par minute.
    /// </summary>
    private void ShowErrorReport(Exception exception, string context)
    {
        if (DateTime.Now - _lastErrorDialog < TimeSpan.FromMinutes(1)) return;
        _lastErrorDialog = DateTime.Now;
        Log.Flush();   // le rapport embarque les dernières lignes du journal
        ErrorReportWindow.Show("Une erreur inattendue s'est produite",
            $"OXYN continue de fonctionner.\n\n{exception.Message}\n\nDétails dans {AppPaths.LogDir}\\oxyn.log",
            exception, context);
    }

    private bool _saveFailureShown;

    /// <summary>
    /// Les réglages n'ont pas pu être écrits (disque plein, fichier verrouillé...) : bulle discrète de la zone de notification ;
    /// à défaut d'icône, une boîte de dialogue une seule fois. L'écriture est retentée toute seule (voir <see cref="ConfigStore"/>).
    /// </summary>
    private void OnConfigSaveFailed()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_trayIcon is not null)
            {
                TrayIconService.ShowNotice("Réglages non enregistrés : nouvel essai automatique (détails dans le journal).");
                return;
            }
            if (_saveFailureShown) return;
            _saveFailureShown = true;
            MessageBox.Show("Réglages non enregistrés : OXYN réessaie automatiquement. Détails dans le journal.", "OXYN",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    private void OpenSettings()
    {
        if (_widgetManager is null)
        {
            _openSettingsWhenReady = true;
            return;
        }

        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_widgetManager);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            ConfigStore.Current?.FlushPending();   // sauvegarde différée encore en attente
            _widgetManager?.Dispose();
            _trayIcon?.Dispose();
            Oxyn.ConsoleMode.CursorHider.Show();   // jamais de curseur invisible après OXYN
        }
        catch (Exception ex)
        {
            Log.Error("Erreur pendant la fermeture", ex);
        }
        finally
        {
            _singleInstance?.Dispose();
            if (_widgetManager is not null) Log.Info("Arrêt d'OXYN");
            Log.Shutdown();
        }
        base.OnExit(e);
    }
}
