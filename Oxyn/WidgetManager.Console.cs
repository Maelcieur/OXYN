using System.Windows;
using Oxyn.ConsoleMode;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Services;
using Oxyn.Services.ConsoleMode;

namespace Oxyn;

// Mode console : bascule sur la TV (écrans, audio), interface manette plein écran, widgets du bureau masqués.
// L'écran de la Switch (Deck USB) n'est pas un écran Windows : il continue de fonctionner pendant le mode.
public sealed partial class WidgetManager
{
    private readonly ConsoleModeService _consoleService;
    private ConsoleWindow? _consoleWindow;
    private GlobalHotkey? _consoleHotkey;
    // Garde anti-appels simultanés (entrée et sortie prennent plusieurs secondes) ; une sortie demandée en cours d'entrée est reportée.
    private bool _consoleBusy, _consoleExitPending;
    private bool _desktopWidgetsHidden;
    // Applications réduites à l'entrée du mode console, rouvertes à la sortie.
    private List<IntPtr> _minimizedForConsole = new();

    private void RestoreConsoleMinimized()
    {
        var list = _minimizedForConsole;
        _minimizedForConsole = new();
        OpenAppWindows.RestoreAll(list);
    }

    /// <summary>Service du Mode console (liste des écrans pour les Paramètres, état).</summary>
    public ConsoleModeService ConsoleService => _consoleService;

    public bool IsConsoleModeActive => _consoleService.IsActive;

    /// <summary>Le Mode console vient d'être activé ou quitté (thread interface).</summary>
    public event Action? ConsoleModeChanged;

    // TV par le réseau (allumage, veille, volume) et combinaison de la manette qui lance le mode console.
    private TvRemoteService? _tvRemote;
    private GamepadService? _pad;
    private DateTime _volumeAskedAt;

    /// <summary>TV par le réseau (appairage depuis les Paramètres).</summary>
    /// <summary>Service unique des manettes : veille de la combinaison de lancement, et interface TV quand elle est ouverte.</summary>
    public GamepadService? Pad => _pad;

    public TvRemoteService TvRemote => _tvRemote ??= new TvRemoteService(() => _config.Console, () => UpdateConfig(_ => { }));

    private void StartConsoleMode()
    {
        TvRemote.VolumeChanged += (level, max, muted) =>
        {
            // Volume reçu de la TV : affiché seulement juste après un appui sur LT / RT.
            if (DateTime.UtcNow - _volumeAskedAt > TimeSpan.FromSeconds(3)) return;
            Application.Current?.Dispatcher.BeginInvoke(() => _consoleWindow?.ShowVolume(level, max, muted));
        };
        _pad = new GamepadService(Application.Current.Dispatcher) { ComboProvider = () => _config.Console.StartCombo };
        _pad.ComboTriggered += () => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || _consoleBusy || _consoleWindow is not null || _consoleService.IsActive) return;
            ToggleConsoleModeAsync().Forget("bascule du mode console");
        });
        _pad.VolumeStep += direction => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || _consoleWindow is not { } w) return;
            ChangeConsoleVolumeAsync(w, direction).Forget("volume du mode console");
        });
        _pad.Start();
        TileRuntime.ConsoleActive = _consoleService.IsActive;
        _consoleService.StateChanged += (_, _) =>
        {
            // Levé depuis un thread de fond : l'interface suit sur le thread interface.
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || _disposed) return;
            dispatcher.BeginInvoke(OnConsoleStateChanged);
        };
    }

    private void OnConsoleStateChanged()
    {
        if (_disposed) return;
        TileRuntime.ConsoleActive = _consoleService.IsActive;
        RefreshTiles();
        ConsoleModeChanged?.Invoke();
    }

    /// <summary>
    /// Au démarrage : si la TV est le seul écran allumé (hors mode console), les écrans du PC sont rallumés ; puis, si
    /// « Désactiver la TV hors mode console » est coché, la TV est désactivée (sans effet si elle n'est pas branchée).
    /// </summary>
    public void EnsureTvDisabledIfConfigured()
    {
        var settings = _config.Console;
        if (string.IsNullOrWhiteSpace(settings.TvTargetId)) return;
        var tvId = settings.TvTargetId;
        var disable = settings.DisableTvWhenIdle;
        _ = Task.Run(async () =>
        {
            var recovered = _consoleService.RecoverFromTvOnly(tvId);
            if (!recovered.Success) Log.Warn($"Mode console : écrans du PC non rallumés au démarrage ({recovered.Message}).");
            else if (recovered.Message == "OK") await Task.Delay(2500);   // écrans rallumés : on les laisse revenir avant de couper la TV
            if (!disable) return;
            var result = _consoleService.EnsureTvDisabled(tvId);
            if (!result.Success) Log.Warn($"Mode console : la TV n'a pas pu être désactivée au démarrage ({result.Message}).");
        });
    }

    // ---------- Raccourci de secours ----------

    private void InitConsoleHotkey()
    {
        _consoleHotkey = new GlobalHotkey(_hiddenOwner, id: 3);
        _consoleHotkey.Pressed += () =>
        {
            if (_consoleService.IsActive || _consoleWindow is not null || _consoleBusy) ExitConsoleModeAsync().Forget("sortie du mode console");
        };
        if (HotkeyGesture.Parse(_config.Console.EmergencyHotkey) is { } gesture && !_consoleHotkey.Register(gesture))
            Log.Warn($"Raccourci de secours du Mode console ({gesture}) déjà utilisé par une autre application.");
    }

    /// <summary>Change le raccourci de secours (null = valeur par défaut). Faux si la combinaison est déjà prise : l'ancienne est remise.</summary>
    public bool SetConsoleEmergencyHotkey(HotkeyGesture? gesture)
    {
        if (_consoleHotkey is null) return false;
        gesture ??= HotkeyGesture.Parse(ConsoleSettings.DefaultEmergencyHotkey)!;
        var previous = HotkeyGesture.Parse(_config.Console.EmergencyHotkey);
        if (!_consoleHotkey.Register(gesture))
        {
            if (previous is not null) _consoleHotkey.Register(previous);
            return false;
        }
        UpdateConfig(c => c.Console.EmergencyHotkey = gesture.Serialize());
        return true;
    }

    public bool IsConsoleHotkeyActive => _consoleHotkey?.IsRegistered == true;

    // ---------- Bascule ----------

    /// <summary>Entre dans le Mode console, ou le quitte s'il est actif. Ignoré si une bascule est déjà en cours.</summary>
    public async Task ToggleConsoleModeAsync()
    {
        if (_consoleBusy || _disposed) return;
        if (_consoleWindow is not null || _consoleService.IsActive)
        {
            await ExitConsoleModeAsync();
            return;
        }

        _consoleBusy = true;
        try
        {
            await EnterConsoleCoreAsync();
            if (_consoleExitPending && (_consoleWindow is not null || _consoleService.IsActive))
                await ExitConsoleCoreAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Mode console : bascule en échec", ex);
            ShowWarning($"Le mode console a rencontré une erreur :\n{ex.Message}");
        }
        finally
        {
            _consoleBusy = false;
            _consoleExitPending = false;
        }
    }

    /// <summary>Quitte le Mode console (interface, écrans, audio, widgets). Pendant une entrée, la sortie est faite dès qu'elle se termine.</summary>
    public async Task ExitConsoleModeAsync()
    {
        if (_disposed) return;
        if (_consoleBusy)
        {
            _consoleExitPending = true;
            return;
        }
        _consoleBusy = true;
        try
        {
            await ExitConsoleCoreAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Mode console : sortie en échec", ex);
        }
        finally
        {
            _consoleBusy = false;
            _consoleExitPending = false;
        }
    }

    private async Task EnterConsoleCoreAsync()
    {
        var settings = _config.Console;
        if (string.IsNullOrWhiteSpace(settings.TvTargetId))
        {
            ShowWarning("Aucune TV n'est configurée pour le mode console.\n\nChoisis ta TV dans Paramètres › Mode console.");
            return;
        }

        // Écran de chargement sur tous les écrans AVANT la bascule : le bureau n'est jamais visible.
        var splash = ConsoleSplash.Show("Passage en mode console…");
        HideDesktopWidgets();
        _minimizedForConsole = OpenAppWindows.MinimizeAll();
        // Fenêtres réduites et option de son notées dans le fichier d'état (reprise après un plantage).
        var options = new ConsoleModeOptions(settings.TvTargetId,
            string.IsNullOrWhiteSpace(settings.TvAudioDeviceId) ? null : settings.TvAudioDeviceId, settings.DisableTvWhenIdle,
            _minimizedForConsole.Select(h => h.ToInt64()).ToList(), settings.KeepTvAudioForced);
        if (settings.TvAutoPower && TvRemote.IsPaired)
        {
            splash.SetMessage("Allumage de la TV…");
            if (!await TvRemote.WakeAsync()) Log.Warn("Mode console : la TV ne s'est pas allumée par le réseau.");
            await TvRemote.SelectPcInputAsync();   // entrée HDMI du PC (si réglée)
            splash.SetMessage("Passage en mode console…");
        }
        var result = await _consoleService.EnterAsync(options);
        if (result.Success && TvRemote.IsPaired && settings.TvHdmiInput > 0)
        {
            // Quand l'image du PC arrive, certaines TV restent sur l'entrée précédente : on redemande l'entrée du PC.
            _ = Task.Delay(1500).ContinueWith(_ => TvRemote.SelectPcInputAsync());
        }
        if (result.Success)
        {
            // Les applications Chromium/Electron se rouvrent quand leur écran disparaît : on les re-réduit sur la TV.
            var minimized = _minimizedForConsole;
            OpenAppWindows.MinimizeAgain(minimized);
            _ = Task.Delay(2000).ContinueWith(_ => OpenAppWindows.MinimizeAgain(minimized));
        }
        if (_disposed)
        {
            // OXYN s'est fermé pendant l'entrée : la TV seule ne doit pas rester. On ressort aussitôt.
            if (result.Success)
            {
                Log.Warn("Mode console : entrée aboutie après la fermeture d'OXYN, sortie immédiate.");
                await _consoleService.ExitAsync();
            }
            await splash.CloseAsync(0);
            return;
        }

        if (!result.Success || result.Bounds is not { } bounds)
        {
            if (result.Success) await _consoleService.ExitAsync();
            RestoreDesktopWidgets();
            RestoreConsoleMinimized();
            await splash.CloseAsync();
            var error = result.Error ?? "L'écran de la TV est introuvable.";
            if (error.Contains("n'est pas connectée", StringComparison.OrdinalIgnoreCase))
                error += "\nAllume la TV (ou vérifie le câble HDMI), puis réessaie.";
            ShowWarning($"Impossible d'entrer en mode console :\n{error}");
            return;
        }

        try
        {
            var window = new ConsoleWindow(new ConsoleLibrary(),
                new ConsoleUiOptions(settings.ThemeId, settings.IntroEnabled,
                    string.IsNullOrWhiteSpace(settings.TvAudioDeviceId) ? null : settings.TvAudioDeviceId,
                    Sounds: settings.UiSounds, Vibration: settings.Vibration, PauseGame: settings.PauseGameInMenus, CheatSlipsToken: settings.CheatSlipsToken, ShowFps: settings.ShowFps, Covers3D: settings.Covers3D, Colors: settings.Colors),
                _pad);
            // Compteur FPS en jeu : même mesure que le widget GPU (PresentMon), lancée à la demande.
            window.FpsReader = pid => { _fps.EnsureRunning(); return (_fps.ReadFps(pid), _fps.State); };
            window.ShowFpsChanged += on => UpdateConfig(c => c.Console.ShowFps = on);
            window.Covers3DChanged += on => UpdateConfig(c => c.Console.Covers3D = on);
            window.ThemeChosen += id => UpdateConfig(c => c.Console.ThemeId = id);
            window.VolumeRequested += direction => ChangeConsoleVolumeAsync(window, direction).Forget("volume du mode console");
            window.ExitRequested += (_, _) => ExitConsoleModeAsync().Forget("sortie du mode console");
            window.Closed += (_, _) =>
            {
                // Fermée autrement que par nous (Alt+F4...) : on rebascule les écrans.
                if (ReferenceEquals(_consoleWindow, window)) ExitConsoleModeAsync().Forget("sortie du mode console");
            };
            _consoleWindow = window;
            if (_pad != null) _pad.VolumeEnabled = true;   // View + LT / RT
            // La fenêtre console (avec son propre écran d'intro) passe au-dessus du chargement, qui peut alors partir.
            window.ShowOn(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
            await Task.Delay(300);
            await splash.CloseAsync(0);
        }
        catch (Exception ex)
        {
            Log.Error("Mode console : interface TV impossible à afficher", ex);
            await splash.CloseAsync(0);
            await ExitConsoleCoreAsync();
            ShowWarning($"L'interface du mode console n'a pas pu s'afficher :\n{ex.Message}");
        }
    }

    private async Task ExitConsoleCoreAsync()
    {
        // Écran de chargement par-dessus tout pendant la remise en place des écrans, des icônes et des modules.
        if (_pad != null) _pad.VolumeEnabled = false;
        var splash = ConsoleSplash.Show("Retour au PC…");
        var window = _consoleWindow;
        _consoleWindow = null;
        if (window is not null)
        {
            try { window.Close(); }
            catch (Exception ex) { Log.Warn("Mode console : fermeture de l'interface TV", ex); }
        }

        // Sortie hors du thread d'interface (l'écran « Retour au PC… » reste animé) ; la durée est journalisée.
        var exitWatch = System.Diagnostics.Stopwatch.StartNew();
        var exitTask = _consoleService.ExitAsync();
        if (await Task.WhenAny(exitTask, Task.Delay(TimeSpan.FromSeconds(45))) != exitTask)
            Log.Warn("Mode console : la restauration des écrans dépasse 45 s, elle continue en arrière-plan.");
        var restored = await exitTask;
        Log.Info($"Mode console : sortie terminée en {exitWatch.Elapsed.TotalSeconds:0.0} s.");
        RestoreDesktopWidgets();
        RestoreConsoleMinimized();
        if (_config.Console.TvAutoOff && TvRemote.IsPaired) TvRemote.SleepAsync().Forget("mise en veille de la TV");
        await Task.Delay(400);
        await splash.CloseAsync(450);
        if (_disposed) return;
        if (!restored)
            ShowWarning(_consoleService.RestorePending
                ? "Les écrans n'ont pas pu être entièrement restaurés.\n\nOXYN réessaiera à la prochaine ouverture de session ou au prochain démarrage. " +
                  "Sinon, rétablis tes écrans dans Paramètres Windows › Affichage."
                : "Les écrans n'ont pas pu être restaurés après plusieurs essais.\n\nRétablis tes écrans dans Paramètres Windows › Affichage.");
    }

    /// <summary>Gâchettes LT / RT : volume de la TV par le réseau si elle est appairée, sinon volume Windows de la sortie TV.</summary>
    private async Task ChangeConsoleVolumeAsync(ConsoleWindow window, int direction)
    {
        _volumeAskedAt = DateTime.UtcNow;
        if (TvRemote.IsPaired && await TvRemote.VolumeStepAsync(direction)) return;   // la TV renvoie son volume -> jauge
        var level = MasterVolume.ChangeAndGet(direction * 2);
        window.ShowVolume(level, 100, false);
    }

    /// <summary>
    /// Fermeture d'OXYN : quitte le mode (écrans, icônes, audio). Une entrée encore en cours est attendue puis défaite
    /// (le service refuse toute nouvelle entrée) ; l'attente garde l'interface vivante (écran « Retour au PC… ») et ne
    /// dépasse pas 60 s. Au-delà, console-state.json et l'entrée Run de Windows assurent la reprise.
    /// </summary>
    private void StopConsoleMode()
    {
        try
        {
            _consoleService.BeginShutdown();
            var window = _consoleWindow;
            _consoleWindow = null;
            try { window?.Close(); } catch (Exception ex) { Log.Warn("Mode console : fermeture de l'interface TV", ex); }
            if (_consoleService.IsActive || _consoleBusy || _consoleService.RestorePending)
            {
                ConsoleSplash? splash = null;
                try { splash = ConsoleSplash.Show("Retour au PC…"); } catch (Exception ex) { Log.WarnOnce("console-splash", "Écran de retour au PC impossible", ex); }
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var done = WaitPumping(_consoleService.ExitAsync(), TimeSpan.FromSeconds(60));
                Log.Info(done ? $"Mode console : sortie à la fermeture en {watch.Elapsed.TotalSeconds:0.0} s."
                              : "Mode console : sortie à la fermeture trop longue (60 s), reprise au prochain démarrage.");
                try { splash?.CloseAsync(0).Forget("fermeture"); } catch { /* attendu : ressource déjà libérée ou fermée */ }
            }
            RestoreConsoleMinimized();
            _pad?.Dispose();
            _tvRemote?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : sortie à la fermeture en échec", ex);
        }
        _desktopWidgetsHidden = false;
        TileRuntime.ConsoleActive = false;
    }

    /// <summary>Attend une tâche au plus <paramref name="timeout"/> sans geler l'interface (boucle de messages imbriquée).</summary>
    private static bool WaitPumping(Task task, TimeSpan timeout)
    {
        if (task.IsCompleted) return true;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || !dispatcher.CheckAccess()) return task.Wait(timeout);
        var frame = new System.Windows.Threading.DispatcherFrame();
        _ = task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        var guard = new System.Windows.Threading.DispatcherTimer { Interval = timeout };
        guard.Tick += (_, _) => { guard.Stop(); frame.Continue = false; };
        guard.Start();
        if (!task.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(frame);
        guard.Stop();
        return task.IsCompleted;
    }

    // ---------- Widgets du bureau ----------

    /// <summary>
    /// Les widgets du bureau seraient affichés sur la TV : ils sont FERMÉS pendant le mode (sans toucher à
    /// Config.Layout), car le bureau de Windows (WorkerW qui les héberge) est reconstruit à chaque bascule d'écrans.
    /// </summary>
    private void HideDesktopWidgets()
    {
        _desktopWidgetsHidden = true;
        foreach (var id in _windows.Keys.ToList())
            CloseWidget(id);
        UpdateSensorDemand();
    }

    /// <summary>Recrée les widgets exactement comme au démarrage : positions lues dans Config.Layout, rattachés au bureau.</summary>
    private void RestoreDesktopWidgets()
    {
        _desktopWidgetsHidden = false;
        foreach (var id in _windows.Keys.ToList())
            CloseWidget(id); // créés pendant le mode (cachés) : recréés proprement
        try
        {
            CreateWidgets();
            RefreshAll();
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : recréation des modules impossible", ex);
        }
    }
}
