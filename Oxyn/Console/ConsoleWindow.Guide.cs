using System.Diagnostics;
using System.Windows.Threading;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode;

// Interface TV : menu Guide en jeu, triches et pause du jeu pendant les menus.
public partial class ConsoleWindow
{
    // ---------- Menu Guide (appui court en jeu) ----------

    private GuideMenuWindow? _guide;
    private DateTime _runStart = DateTime.Now;
    private bool _resuming;

    /// <summary>Panneau rapide à gauche de la TV, par-dessus le jeu (mis en pause pendant ce temps).</summary>
    private void OpenGuide()
    {
        var game = _runningGame;
        if (game == null || _guide != null || _resuming || _closed) return;
        var pads = _pad.Controllers;
        var canCheat = game.UsesEmulator && _gamePid != 0 && !_gameIsLauncher;
        var info = new GuideMenuInfo(game, PlatformLabel(game), _runStart, pads.FirstOrDefault(c => c.Active) ?? pads.FirstOrDefault(),
            canCheat ? CheatSessionForGame : null, _options.CheatSlipsToken, FpsReader != null ? _showFps : null);
        var w = new GuideMenuWindow(_theme, info, _bounds);
        w.Moved += () => Feedback(UiSound.Move);
        w.Sound += Feedback;
        w.Opened += () => Feedback(UiSound.Open);
        w.Armed += () => Feedback(UiSound.Back);
        w.Command += GuideCommand;
        _guide = w;
        Feedback(UiSound.Open);
        Log.Info($"Mode console : menu Guide ouvert pendant « {game.Title} ».");
        w.Open();
        PauseGame();
    }

    // Triches du jeu d'émulateur en cours : ouverte au premier passage dans « Triches », gardée pendant toute la
    // partie (valeurs enregistrées, recherche en cours), fermée avec le jeu. Rien n'est écrit en continu : une valeur
    // n'est écrite dans la mémoire du jeu qu'au moment où le joueur la choisit.
    private Cheats.CheatSession? _cheatSession;

    private Cheats.CheatSession? CheatSessionForGame()
    {
        var game = _runningGame;
        if (game == null || _gamePid == 0) return null;
        if (_cheatSession != null && (_cheatSession.Pid != _gamePid || _cheatSession.GameId != game.Id)) CloseCheats();
        return _cheatSession ??= new Cheats.CheatSession(_gamePid, game.Id, titleId: PlayTimeSources.TitleIdOf(game));
    }

    private void CloseCheats()
    {
        _cheatSession?.Dispose();
        _cheatSession = null;
    }

    private void CloseGuide()
    {
        var w = _guide;
        _guide = null;
        w?.CloseAnimated();
    }

    private void GuideCommand(string id)
    {
        if (_guide == null) return;
        if (id == "fps")
        {
            _showFps = !_showFps;
            _guide.SetFps(_showFps);
            Feedback(UiSound.Select);
            ShowFpsChanged?.Invoke(_showFps);
            return;
        }
        CloseGuide();
        switch (id)
        {
            case "resume":
                Feedback(UiSound.Back);
                UnpauseGame(() =>
                {
                    if (_runningGame == null || !GameWindowTracker.IsAlive(_lastGameHwnd)) return;
                    GameWindowTracker.AllowAnyForeground();
                    GameWindowTracker.ForceForeground(_lastGameHwnd);
                });
                break;
            case "menu":
                Feedback(UiSound.Select);
                ReturnToMenu();
                break;
            case "quit":
                CloseRunningGameAsync().Forget("fermeture du jeu");
                ReturnToMenu();
                break;
            case "pc":
                // Ferme le jeu et ATTEND sa fin (sauvegarde) avant de rendre les écrans au PC.
                ExitToPcAsync().Forget("retour au PC");
                break;
        }
    }

    // ---------- Pause du jeu pendant les menus ----------

    /// <summary>
    /// Suspend le jeu en cours (réglage « Mettre le jeu en pause dans les menus ») : les jeux lisent la manette même
    /// sans le focus, il ne faut pas qu'ils reçoivent les touches du menu.
    /// </summary>
    private void PauseGame()
    {
        if (!_options.PauseGame || _runningGame == null || _gamePid == 0 || _gameIsLauncher) return;
        GameSuspender.Suspend(_gamePid);
    }

    /// <summary>
    /// Relâche le jeu une fois toutes les touches de la manette relâchées (sinon le jeu verrait encore A ou B
    /// enfoncé), au plus 1 s, puis exécute <paramref name="then"/>.
    /// </summary>
    private void UnpauseGame(Action then)
    {
        if (_gamePid == 0 || !GameSuspender.IsSuspended(_gamePid)) { then(); return; }
        _resuming = true;
        var since = Stopwatch.StartNew();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        t.Tick += (_, _) =>
        {
            if (_pad.AnyHeld && since.ElapsedMilliseconds < 1000 && !_closed) return;
            t.Stop();
            _resuming = false;
            GameSuspender.Resume(_gamePid);
            if (!_closed) then();
        };
        t.Start();
    }
}
