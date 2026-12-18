using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using static Oxyn.Interop.NativeMethods;

namespace Oxyn.ConsoleMode;

// Interface TV : lancement et suivi du jeu, quitter, reprendre, retour au menu, compteur FPS.
public partial class ConsoleWindow
{

    // ---------- Quitter le jeu ----------

    private bool _quitArmed;
    private DispatcherTimer? _quitTimer;

    /// <summary>
    /// 1er appui : « Confirmer ? » pendant 3 s ; 2e appui : ferme le jeu en cours.
    /// Émulateur : fin de tâche immédiate (lui et tout ce qu'il a lancé). Jeu PC : fermeture normale
    /// (comme la croix, pour ne pas perdre la sauvegarde), puis fin de tâche s'il est encore là 10 s après.
    /// </summary>
    private void QuitGame()
    {
        var game = _runningGame;
        if (game == null) return;
        if (!_quitArmed)
        {
            _quitArmed = true;
            QuitText.Text = "Confirmer ?";
            Feedback(UiSound.Back);
            RenderHints();
            _quitTimer?.Stop();
            _quitTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _quitTimer.Tick += (_, _) => { _quitTimer?.Stop(); _quitArmed = false; QuitText.Text = "Quitter"; RenderHints(); };
            _quitTimer.Start();
            return;
        }
        _quitTimer?.Stop();
        _quitArmed = false;
        CloseRunningGameAsync().Forget("fermeture du jeu");
        if (_action == 1) _action = 0;
        UpdateSelection(false);
        UpdateFocus();
    }

    /// <summary>
    /// Ferme le jeu en cours sans confirmation (déjà demandée par le menu ou le menu Guide). La tâche renvoyée se termine
    /// quand le processus est réellement fini (vrai) ou après la limite de temps (faux) : à attendre avant d'éteindre la TV.
    /// </summary>
    private Task<bool> CloseRunningGameAsync()
    {
        var game = _runningGame;
        if (game == null) return Task.FromResult(true);
        var pid = _gamePid;
        var hwnd = _lastGameHwnd;
        var emulator = game.UsesEmulator ? _library.FindEmulator(game.EmulatorId) : null;
        EndRun();
        Log.Info($"Mode console : fermeture de « {game.Title} » demandée depuis le menu.");
        Feedback(UiSound.Select);
        ShowToast($"Fermeture de « {game.Title} »…");
        return Task.Run(() =>
        {
            var dir = game.InstallDir is { Length: > 0 } d && Directory.Exists(d) ? d : null;
            return GameCloser.Close(pid, hwnd, emulator?.ExePath, force: game.UsesEmulator, installDir: dir);
        });
    }

    // ---------- Retour au PC (confirmation) ----------

    private bool _exitArmed;
    private DispatcherTimer? _exitTimer;

    /// <summary>
    /// Tuile « Retour au PC » : le 1er appui demande confirmation pendant 3 s (comme « Quitter le jeu »), le 2e quitte le mode.
    /// Un jeu encore ouvert est alors fermé proprement avant que la TV ne s'éteigne.
    /// </summary>
    private void RequestExit()
    {
        if (!_exitArmed)
        {
            _exitArmed = true;
            Feedback(UiSound.Back);
            _exitTimer?.Stop();
            _exitTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _exitTimer.Tick += (_, _) => DisarmExit();
            _exitTimer.Start();
            UpdateSelection(false);
            RenderHints();
            return;
        }
        DisarmExit();
        Feedback(UiSound.Select);
        ExitToPcAsync().Forget("retour au PC");
    }

    private void DisarmExit()
    {
        _exitTimer?.Stop();
        if (!_exitArmed) return;
        _exitArmed = false;
        if (_closed) return;
        UpdateSelection(false);
        RenderHints();
    }

    /// <summary>
    /// Quitte le mode console : ferme d'abord le jeu en cours et ATTEND sa fin (limite 30 s, journalisée), pour que sa
    /// sauvegarde soit terminée avant que la TV ne s'éteigne, puis demande la sortie à l'appelant.
    /// </summary>
    private async Task ExitToPcAsync()
    {
        try
        {
            if (_runningGame != null)
            {
                var title = _runningGame.Title;
                var closing = CloseRunningGameAsync();
                if (_playing) ReturnToMenu();
                ShowBusy("Fermeture de « " + title + " »…");
                if (await Task.WhenAny(closing, Task.Delay(TimeSpan.FromSeconds(30))) != closing)
                    Log.Warn($"Mode console : « {title} » ne s'est pas fermé en 30 s, retour au PC quand même.");
            }
            else if (_playing) ReturnToMenu();
            if (_closed) return;
            ShowBusy("Retour au PC…");
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : retour au PC", ex);
            if (!_closed) ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---------- Lancement ----------

    private void Activate_()
    {
        if (_playing || _choice != null || _import != null) return;
        if (IsReturnSelected)
        {
            if (_all.Count == 0) { OpenImport().Forget("import des jeux"); return; }   // bibliothèque vide : détection des jeux installés
            RequestExit();
            return;
        }
        Launch(_view[_sel]).Forget("lancement d'un jeu");
    }

    // Jeu lancé (même quand le menu est réaffiché par-dessus) ; dernière fenêtre du jeu vue au premier plan.
    private ConsoleGame? _runningGame;
    private IntPtr _lastGameHwnd;
    private int _gamePid;
    private Stopwatch? _shownAt;
    private bool _gameIsLauncher;
    private bool _gameShown;
    private int _launchGen;
    private bool _launchDone;       // le suivi du processus lancé est terminé
    private bool _gamePending;      // le jeu est en cours de chargement sans fenêtre connue (la console est revenue au menu)

    private bool IsRunning(ConsoleGame g) => _runningGame?.Id == g.Id;

    /// <summary>Lance un jeu (async void : tout est rattrapé ici, une exception ne doit jamais faire tomber l'interface TV).</summary>
    private async Task Launch(ConsoleGame game)
    {
        try { await LaunchCoreAsync(game); }
        catch (Exception ex)
        {
            Log.Error("Mode console : lancement en échec", ex);
            try
            {
                EndRun();
                if (_playing && !_closed) ReturnToMenu();
                ShowToast("Lancement impossible");
            }
            catch (Exception ex2) { Log.Warn("Mode console : retour au menu après un lancement en échec", ex2); }
        }
    }

    /// <summary>Un autre jeu tourne déjà : on propose de le reprendre ou de le quitter pour lancer le nouveau.</summary>
    private void AskReplaceRunning(ConsoleGame running, ConsoleGame wanted)
    {
        OpenChoice($"« {running.Title} » est en cours",
            $"Un seul jeu à la fois. Que veux-tu faire avant de lancer « {wanted.Title} » ?",
            ($"Reprendre « {running.Title} »", () => ResumeGame()),
            ($"Quitter « {running.Title} » et lancer « {wanted.Title} »", () => _ = QuitThenLaunchAsync(wanted)),
            ("Annuler", () => { }));
    }

    private async Task QuitThenLaunchAsync(ConsoleGame wanted)
    {
        try
        {
            var closing = CloseRunningGameAsync();
            ShowLoading(wanted.Title, "Fermeture du jeu précédent…", wanted.CoverPath, wanted.HeroPath);
            if (await Task.WhenAny(closing, Task.Delay(TimeSpan.FromSeconds(30))) != closing)
                Log.Warn("Mode console : le jeu précédent ne s'est pas fermé en 30 s, lancement quand même.");
            if (_closed) return;
            HideLoading();
            Launch(_library.Current(wanted)).Forget("lancement d'un jeu");
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : fermer puis lancer", ex);
        }
    }

    private async Task LaunchCoreAsync(ConsoleGame game)
    {
        if (_runningGame != null)
        {
            if (IsRunning(game)) { ResumeGame(); return; }
            AskReplaceRunning(_runningGame, game);
            return;
        }
        GameSuspender.ResumeAll();
        CloseCheats();
        _launchDone = false;
        _gamePending = false;
        var gen = ++_launchGen;
        _runningGame = game;
        _runStart = DateTime.Now;
        _lastGameHwnd = IntPtr.Zero;
        _gamePid = 0;
        _gameIsLauncher = false;
        _gameShown = false;
        _playing = true;
        var cts = _cts = new CancellationTokenSource();
        Feedback(UiSound.Launch);
        var launchedBox = _covers3D && _sel < _boxes.Count && _sel < _view.Count && _view[_sel] == game ? _boxes[_sel] : null;
        if (launchedBox != null) await launchedBox.PlayLaunchAsync();   // le boîtier fait un tour en venant vers l'écran
        ShowLoading(game.Title, "Lancement…", game.CoverPath, game.HeroPath);
        launchedBox?.Reset();   // remis en place derrière l'écran de chargement
        _backdrop?.SetGame(game.Title, game.HeroPath, "En jeu – bouton central de la manette : menu rapide (maintenu : menu de la console)");
        GameWindowTracker.AllowAnyForeground();
        Log.Info($"Mode console : lancement de « {game.Title} ».");
        WatchGame(gen);

        var start = DateTime.Now;
        var sw = Stopwatch.StartNew();
        var recorded = new System.Runtime.CompilerServices.StrongBox<TimeSpan>();   // temps déjà enregistré par le suivi régulier
        PlayTimeTickerAsync(game, start, sw, recorded, gen, cts.Token).Forget("suivi du temps de jeu");
        LaunchOutcome outcome;
        try
        {
            // Démarrage du processus et suivi du dossier du jeu : sur le pool de threads (voir GameLauncher.RunAsync).
            outcome = await GameLauncher.RunAsync(game, _library, cts.Token);
        }
        catch (Exception ex)
        {
            Log.Warn("Lancement du jeu", ex);
            outcome = new LaunchOutcome(false, "Lancement impossible");
        }
        if (gen == _launchGen) _launchDone = true;
        if (_closed) return;
        // La bibliothèque a pu être relue pendant la partie : on met à jour l'objet actuel.
        game = _library.Current(game);
        if (outcome.Started && sw.Elapsed > TimeSpan.FromSeconds(5)) _library.MarkPlayed(game, start, sw.Elapsed - recorded.Value);
        // Jeu d'émulateur sans identifiant dans son nom de fichier : l'émulateur vient de noter lequel il a lancé.
        if (outcome.Started && game.UsesEmulator && PlayTimeSources.TitleIdOf(game) == null
            && await Task.Run(() => PlayTimeSources.LearnTitleId(start)) is { } titleId)
        {
            game.SwitchTitleId = titleId;
            _library.Save();
            Log.Info($"Mode console : « {game.Title} » = jeu Switch {titleId} (temps de jeu de l'émulateur).");
        }
        PlayTimeSources.Invalidate();
        ApplyPlayTimes();
        // Version du jeu (pour les codes de triche) : lue maintenant que l'émulateur l'a écrite dans son journal.
        if (outcome.Started && game.UsesEmulator && PlayTimeSources.TitleIdOf(game) is { } switchId)
            Task.Run(() => Cheats.CheatCodes.Remember(switchId)).Forget("mémorisation des triches");
        if (gen != _launchGen || _closed) return;   // remplacé par un autre lancement, ou mode console quitté
        Log.Info($"Mode console : le processus lancé pour « {game.Title} » est terminé.");
        // Comme Playnite / Big Picture : la fin du processus lancé ne ramène PAS le menu (raccourcis, Xbox, Steam
        // passent par des lanceurs qui se ferment tout de suite). Le menu revient quand le bureau reprend la main.
        if (outcome.Error != null)
        {
            _gameWatch?.Stop();
            _runningGame = null;
            if (_playing) ReturnToMenu();
            ShowToast(outcome.Error);
            return;
        }
        // Un émulateur ne passe pas par un lanceur : s'il se ferme avant d'avoir affiché le jeu, il a planté
        // (ou refusé le jeu) : retour au menu au lieu de laisser tourner la roue.
        if (game.UsesEmulator && !_gameShown && sw.Elapsed < TimeSpan.FromSeconds(20))
        {
            var name = _library.FindEmulator(game.EmulatorId)?.Name ?? "L'émulateur";
            Log.Warn($"Mode console : {name} s'est fermé après {sw.Elapsed.TotalSeconds:0.0} s sans afficher le jeu.");
            EndRun();
            if (_playing) ReturnToMenu();
            ShowToast($"{name} s'est fermé tout de suite (plantage ?)");
        }
    }

    /// <summary>
    /// Enregistre le temps de jeu toutes les 5 minutes pendant la partie : un jeu suivi sans processus (lanceur, adresse)
    /// peut durer des heures, et un plantage d'OXYN ne doit pas faire perdre la séance.
    /// </summary>
    private async Task PlayTimeTickerAsync(ConsoleGame game, DateTime start, Stopwatch sw,
        System.Runtime.CompilerServices.StrongBox<TimeSpan> recorded, int gen, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (gen != _launchGen || _closed) return;
                var delta = sw.Elapsed - recorded.Value;
                if (delta < TimeSpan.FromMinutes(1)) continue;
                recorded.Value += delta;
                _library.MarkPlayed(_library.Current(game), start, delta);
            }
        }
        catch (OperationCanceledException) { /* attendu : annulation voulue */ }
        catch (Exception ex) { Log.WarnOnce("console-playtime-tick", "Mode console : enregistrement du temps de jeu", ex); }
    }

    /// <summary>Option « Plein écran fenêtré » du jeu : fenêtre sans bordure sur toute la TV.</summary>
    private void ApplyBorderless(IntPtr hwnd)
    {
        if (_runningGame is not { Borderless: true } game) return;
        if (BorderlessWindow.Apply(hwnd, _bounds))
            Log.Info($"Mode console : « {game.Title} » en plein écran fenêtré ({(int)_bounds.Width}x{(int)_bounds.Height}).");
    }

    /// <summary>
    /// Suivi par le PREMIER PLAN (comme Playnite / Big Picture), sans deviner la fenêtre du jeu :
    /// - Pendant le chargement, la roue reste devant tout. Elle s'efface quand une application qui n'est ni un
    ///   lanceur (écran Xbox, Steam...) ni le bureau garde le premier plan 1 s : c'est le jeu. Un lanceur seul
    ///   pendant 20 s est laissé visible (il attend peut-être une action).
    /// - En jeu : dès que la fenêtre du jeu se ferme ou se réduit (1 s de grâce pour un jeu qui change de
    ///   fenêtre), ou que le bureau reprend la main, retour au menu.
    /// </summary>
    private void WatchGame(int gen)
    {
        var since = Stopwatch.StartNew();
        var self = Environment.ProcessId;
        IntPtr candidate = IntPtr.Zero;
        Stopwatch? candidateFor = null, launcherFor = null, goneFor = null;
        _gameWatch?.Stop();
        _gameWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _gameWatch.Tick += (_, _) =>
        {
            if (_closed || gen != _launchGen || _runningGame == null) { _gameWatch?.Stop(); return; }
            var fg = GetForegroundWindow();
            var pid = fg == IntPtr.Zero ? 0 : GameWindowTracker.ProcessOf(fg);
            var ours = pid == self;
            var shell = fg == IntPtr.Zero || GameWindowTracker.IsShell(pid);
            var launcher = !ours && !shell && GameWindowTracker.IsLauncher(pid);
            var foreign = !ours && !shell && !launcher;

            if (_playing && !_gameShown)
            {
                // Chargement : on attend le vrai jeu au premier plan.
                if (foreign)
                {
                    if (fg != candidate) { candidate = fg; candidateFor = Stopwatch.StartNew(); }
                    else if (candidateFor!.Elapsed >= TimeSpan.FromSeconds(1))
                    {
                        // Émulateurs : la fenêtre au premier plan peut être la « liste des jeux » ; s'il existe une
                        // fenêtre du même programme qui couvre tout l'écran (le jeu), c'est elle qu'on met devant.
                        var full = GameWindowTracker.FullscreenWindowOf(pid);
                        var target = full != IntPtr.Zero ? full : fg;
                        _lastGameHwnd = target;
                        _gamePid = pid;
                        _gameIsLauncher = false;
                        _shownAt = Stopwatch.StartNew();
                        Log.Info($"Mode console : « {GameWindowTracker.Title(target)} » au premier plan après {since.Elapsed.TotalSeconds:0.0} s, le jeu s'affiche.");
                        EnterGame();
                        ApplyBorderless(target);
                        GameWindowTracker.ForceForeground(target);
                    }
                    launcherFor = null;
                }
                else
                {
                    candidate = IntPtr.Zero;
                    if (launcher) launcherFor ??= Stopwatch.StartNew(); else launcherFor = null;
                    if (launcherFor?.Elapsed > TimeSpan.FromSeconds(20) || since.Elapsed > GameWindowTimeout)
                    {
                        Log.Warn($"Mode console : pas de jeu au premier plan (devant : « {GameWindowTracker.Title(fg)} »).");
                        var title = _runningGame?.Title ?? "Le jeu";
                        if (launcher)
                        {
                            // Un lanceur attend peut-être une action (connexion...) : la console s'efface pour le laisser visible.
                            _lastGameHwnd = fg; _gamePid = pid; _gameIsLauncher = true;
                            EnterGame();
                        }
                        else if (_launchDone)
                        {
                            // Le processus est terminé et aucune fenêtre n'est apparue : le jeu ne s'est pas lancé.
                            EndRun();
                            ReturnToMenu();
                            ShowToast($"« {title} » ne s'est pas ouvert");
                        }
                        else
                        {
                            // Le jeu tourne encore (chargement long) : l'état « en cours » est gardé, « Reprendre » revient à l'attente.
                            _gamePending = true;
                            ReturnToMenu();
                            ShowToast($"« {title} » se charge encore : choisis Reprendre pour y revenir");
                        }
                    }
                }
                return;
            }

            if (!_playing || !_gameShown) return;
            if (_guide != null || _resuming)
            {
                // Menu Guide ouvert (ou jeu en train de reprendre) : le jeu a perdu le focus (il peut se réduire), ce n'est pas un retour au bureau.
                goneFor = null;
                if (_gamePid != 0 && !_gameIsLauncher && GameWindowTracker.ProcessExited(_gamePid)) { CloseGuide(); EndRun(); ReturnToMenu(); }
                return;
            }

            // Premières secondes : si le programme du jeu remet une autre de ses fenêtres devant (liste des jeux de
            // l'émulateur...), on repasse sa fenêtre plein écran au premier plan.
            if (_shownAt?.Elapsed < TimeSpan.FromSeconds(8) && pid == _gamePid)
            {
                var full = GameWindowTracker.FullscreenWindowOf(_gamePid);
                if (full != IntPtr.Zero && fg != full)
                {
                    Log.Info($"Mode console : fenêtre plein écran du jeu remise devant (« {GameWindowTracker.Title(full)} » au lieu de « {GameWindowTracker.Title(fg)} »).");
                    _lastGameHwnd = full;
                    GameWindowTracker.ForceForeground(full);
                    return;
                }
            }

            // En jeu (comme Playnite) : on suit le PROCESSUS du jeu, pas « la fenêtre au premier plan ».
            if (_gamePid == 0 || _gameIsLauncher)
            {
                // Le lanceur (écran Xbox...) a laissé la place au vrai jeu : on suit désormais le jeu.
                if (foreign) { _lastGameHwnd = fg; _gamePid = pid; _gameIsLauncher = false; }
            }
            else if (foreign && pid == _gamePid && fg != _lastGameHwnd) _lastGameHwnd = fg;   // le jeu a changé de fenêtre
            // Plein écran fenêtré : le jeu peut remettre sa bordure (changement de résolution, nouvelle fenêtre).
            if (foreign && pid == _gamePid && fg == _lastGameHwnd) ApplyBorderless(fg);

            if (_gamePid != 0 && !_gameIsLauncher && GameWindowTracker.ProcessExited(_gamePid))
            {
                Log.Info("Mode console : processus du jeu terminé, retour au menu.");
                EndRun();
                ReturnToMenu();
                return;
            }
            var windowGone = !GameWindowTracker.IsAlive(_lastGameHwnd) && !GameWindowTracker.HasVisibleWindow(_gamePid);
            var gone = windowGone || GameWindowTracker.IsMinimized(_lastGameHwnd) || shell;
            if (!gone) { goneFor = null; return; }
            goneFor ??= Stopwatch.StartNew();
            if (goneFor.Elapsed < TimeSpan.FromSeconds(0.5)) return;
            Log.Info(windowGone ? "Mode console : fenêtre du jeu fermée, retour au menu." : "Mode console : jeu réduit ou bureau au premier plan, retour au menu.");
            if (windowGone) EndRun();
            ReturnToMenu();
        };
        _gameWatch.Start();
    }

    /// <summary>Le jeu est fermé : on arrête de le suivre (le bouton redevient « Jouer »).</summary>
    private void EndRun()
    {
        _gameWatch?.Stop();
        _cts?.Cancel();
        _launchGen++;
        _runningGame = null;
        _gamePending = false;
        CloseCheats();
        GameSuspender.ResumeAll();   // un jeu suspendu ne traiterait pas la demande de fermeture
    }


    // ---------- Compteur d'images par seconde (réglage « Compteur FPS en jeu ») ----------

    /// <summary>FPS d'un processus et état de la mesure (fourni par WidgetManager, qui possède PresentMon).</summary>
    public Func<int, (double? Fps, Services.FpsState State)>? FpsReader { get; set; }

    /// <summary>Compteur affiché ou masqué depuis le menu Guide : à enregistrer par l'appelant.</summary>
    public event Action<bool>? ShowFpsChanged;

    private readonly DispatcherTimer _fpsTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private FpsOverlay? _fpsOverlay;
    private bool _showFps;

    /// <summary>Visible seulement pendant le jeu (pas dans le menu de la console ni pendant le menu Guide).</summary>
    private void UpdateFpsOverlay()
    {
        var show = _showFps && FpsReader != null && !_closed && _playing && _gameShown && _guide == null && !_resuming && _runningGame != null;
        if (!show)
        {
            if (_fpsOverlay?.IsVisible == true) _fpsOverlay.Hide();
            return;
        }
        try
        {
            var (fps, state) = FpsReader!(_gamePid);
            if (fps == null)
            {
                // Jeu lancé par un lanceur (Steam, Xbox...) : son processus d'affichage est celui au premier plan.
                var fg = GameWindowTracker.ProcessOf(GetForegroundWindow());
                if (fg != 0 && fg != Environment.ProcessId) (fps, state) = FpsReader(fg);
            }
            _fpsOverlay ??= new FpsOverlay(_bounds);
            _fpsOverlay.SetFps(fps, state switch
            {
                Services.FpsState.NoPermission => "FPS : autorisation à donner (Paramètres)",
                Services.FpsState.Unavailable => "FPS indisponible",
                _ => null,
            });
        }
        catch (Exception ex)
        {
            Log.WarnOnce("console-fps", "Compteur FPS du mode console", ex);
        }
    }

    private void EnterGame()
    {
        _gameShown = true;
        _playing = true;
        Topmost = false;
        Hide();
        // Fenêtre cachée : plus aucune animation infinie derrière le jeu (le boîtier flottant repart au retour au menu).
        foreach (var box in _boxes) box?.StopIdle();
    }

    /// <summary>Menu au premier plan ; le jeu (s'il tourne encore) peut être repris avec « Reprendre ».</summary>
    private void ReturnToMenu()
    {
        if (_closed) return;
        CloseGuide();
        _playing = false;
        _gameShown = false;
        LoadingText.Text = "Retour au menu…";
        // Pas de relecture complète : seulement l'ordre (dernier joué en premier) et les temps, sauf si les Paramètres ont modifié la bibliothèque.
        RefreshAfterGame();
        Present();
        Layout(false);   // remet le boîtier choisi en place (et son flottement)
        HideLoading(200);
        UpdateSelection(false);
        UpdateFocus();
        PauseGame();   // le jeu resté ouvert ne reçoit pas les touches du menu
    }

    /// <summary>Retour au menu après un jeu : réordonne les jeux et rafraîchit les temps, sans tout reconstruire.</summary>
    private void RefreshAfterGame()
    {
        if (_library.ChangedOnDisk()) { Reload(); return; }
        var sorted = _library.Sorted();
        if (!sorted.Select(g => g.Id).SequenceEqual(_all.Select(g => g.Id)))
        {
            var keep = _sel < _view.Count ? _view[_sel].Id : null;
            _all = sorted;
            BuildTabs();
            BuildView(keep);
        }
        ApplyPlayTimes();
    }

    /// <summary>Remet le jeu en cours au premier plan (sans le relancer). Fenêtre disparue : attente du jeu qui se charge, sinon nouveau lancement.</summary>
    private void ResumeGame()
    {
        var game = _runningGame;
        if (game == null) return;
        if (!GameWindowTracker.IsAlive(_lastGameHwnd))
        {
            if (!_launchDone && (_gamePending || _gamePid == 0))
            {
                // Le jeu se charge toujours (pas encore de fenêtre) : on reprend l'attente de sa fenêtre.
                Log.Info($"Mode console : « {game.Title} » se charge encore, reprise de l'attente.");
                _gamePending = false;
                _playing = true;
                _gameShown = false;
                ShowLoading(game.Title, "Chargement…", game.CoverPath, game.HeroPath);
                WatchGame(_launchGen);
                return;
            }
            Log.Info($"Mode console : « {game.Title} » n'a plus de fenêtre, nouveau lancement.");
            _cts?.Cancel();
            _launchGen++;
            _runningGame = null;
            Launch(game).Forget("lancement d'un jeu");
            return;
        }
        if (_resuming) return;
        Feedback(UiSound.Launch);
        UnpauseGame(() =>
        {
            if (_runningGame == null) return;
            GameWindowTracker.AllowAnyForeground();
            EnterGame();
            GameWindowTracker.ForceForeground(_lastGameHwnd);
        });
    }
}
