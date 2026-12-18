using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode.Cheats;

/// <summary>
/// Page « Codes de triche » du menu Guide : codes Atmosphère du jeu (fichiers .txt, bases en ligne), activés un par un
/// à la manette (désactivés par défaut), recherche en ligne. Les codes cochés s'appliquent au prochain lancement du jeu.
/// </summary>
public sealed partial class CheatPanel
{
    private readonly ConsoleGame? _game;
    private readonly string? _cheatSlipsToken;
    private Dictionary<string, GameCheatCodes>? _codesAll;
    private GameCheatCodes? _codes;
    private string? _titleId;
    private int _codeSel;
    private bool _codesBusy;
    private string _codesMessage = "";

    /// <summary>Le jeu a un identifiant Switch : ses codes peuvent être gérés.</summary>
    private bool CodesAvailable => _game != null && PlayTimeSources.TitleIdOf(_game) != null;

    private int EnabledCodes
    {
        get
        {
            LoadCodes();
            return _codes?.Codes.Count(c => c.Enabled) ?? 0;
        }
    }

    private void LoadCodes()
    {
        if (_codes != null || _game == null || PlayTimeSources.TitleIdOf(_game) is not { } tid) return;
        _titleId = tid;
        _codesAll = CheatCodes.Load();
        if (!_codesAll.TryGetValue(tid, out var g)) _codesAll[tid] = g = new GameCheatCodes();
        if (g.BuildId == null && CheatCodes.FindBuildId(tid) is { } bid) g.BuildId = bid;
        _codes = g;
    }

    private void OpenCodes()
    {
        LoadCodes();
        if (_codes == null) return;
        _mode = Mode.Codes;
        _codeSel = 0;
        _codesMessage = _codes.Codes.Count == 0 ? "Aucun code pour ce jeu : cherche en ligne, ou ajoute un fichier .txt dans les Paramètres (bouton Triches)." : "";
        Sound?.Invoke(UiSound.Open);
        Render();
    }

    /// <summary>Ligne 0 = « Chercher en ligne », puis un code par ligne. Vrai = retour au menu Guide.</summary>
    private bool HandleCodes(PadButtons b)
    {
        if (_codes == null) return true;
        if (_codesBusy) return false;
        var count = 1 + _codes.Codes.Count;
        switch (b)
        {
            case PadButtons.Up: if (_codeSel > 0) { _codeSel--; Sound?.Invoke(UiSound.Move); } break;
            case PadButtons.Down: if (_codeSel < count - 1) { _codeSel++; Sound?.Invoke(UiSound.Move); } break;
            case PadButtons.B:
                Sound?.Invoke(UiSound.Back);
                if (_session == null) return true;   // mémoire inaccessible : pas de page de recherche derrière
                _mode = Mode.List;
                break;
            case PadButtons.A:
                if (_codeSel == 0) SearchCodesOnline().Forget("recherche de codes en ligne");
                else ToggleCode(_codes.Codes[_codeSel - 1]);
                break;
        }
        Render();
        return false;
    }

    private void ToggleCode(CheatCode c)
    {
        c.Enabled = !c.Enabled;
        CheatCodes.Save(_codesAll!);
        Sound?.Invoke(UiSound.Select);
        if (_codes!.BuildId == null)
        {
            _codesMessage = "Version du jeu inconnue : quitte puis relance le jeu, OXYN la notera et installera les codes cochés.";
            return;
        }
        var ok = CheatCodes.Apply(_titleId!, _codes);
        _codesMessage = !ok ? "Installation impossible dans l'émulateur (voir le journal)."
            : c.Enabled ? $"« {c.Name} » activé : effet au prochain lancement du jeu (Quitter puis relancer)."
            : $"« {c.Name} » désactivé (au prochain lancement).";
    }

    /// <summary>
    /// Bouton ☰ sur une valeur trouvée : en fait un code Atmosphère (comme EdiZon) avec sa valeur de recharge (ou actuelle).
    /// Valeur dans « main » : code direct, installé. Valeur dans le tas : code à pointeurs (un chemin par copie), seulement
    /// quand ses chemins ont tenu au moins une relance ; sans chemin mémorisé, ☰ les cherche d'abord.
    /// Code installé = ajouté activé aux codes du jeu, mis dans l'émulateur et copié en .txt.
    /// </summary>
    private void MakeCode(LiveCheat c)
    {
        var session = _session;
        if (session == null) return;
        if (_game == null || PlayTimeSources.TitleIdOf(_game) is not { } tid)
        {
            Fail("Ce jeu n'a pas d'identifiant Switch : impossible d'en faire un code.");
            return;
        }
        if (CheatCodeMaker.FindLoadedProgram(tid) is not { } program)
        {
            Fail("Version du jeu introuvable dans le journal de l'émulateur (Lichii, Eden, Citron...).");
            return;
        }
        if ((c.Saved.LastSet ?? session.Value(c)) is not { } value)
        {
            Fail("Valeur illisible : l'émulateur est-il toujours lancé ?");
            return;
        }
        GuestMemory? guest;
        try { guest = session.FindGuest(program); }
        catch (Exception ex)
        {
            Infrastructure.Log.Warn("Triches : mémoire du jeu illisible", ex);
            guest = null;
        }
        if (guest == null)
        {
            Fail("Mémoire du jeu introuvable dans l'émulateur.\nLes codes se créent avec Lichii, Eden ou Citron, option « fastmem » activée (réglage par défaut).");
            return;
        }
        var addresses = session.GuestAddresses(c, guest);
        if (addresses.Count == 0)
        {
            Fail("Cette valeur n'est pas dans la mémoire du jeu : impossible d'en faire un code.\nTu peux toujours la modifier ici (Ⓐ).");
            return;
        }
        var name = $"{c.Name} = {CheatValue.Format(value)}";
        var type = addresses[0].Type;
        if (addresses.Any(a => program.InMain(a.Guest)))
        {
            // Variable du programme : même place à chaque lancement, le code direct est sûr.
            if (session.CreateCode(c, name, value, guest, program).Code is { } direct) Install(program, direct, "");
            else Fail("Impossible de traduire cette adresse en code.");
            return;
        }
        // Valeur dans le tas : un code n'est fait qu'avec des chemins vérifiés par au moins une relance du jeu
        // (un mauvais chemin écrirait n'importe où dans la mémoire du jeu).
        if (!c.ByPointers)
        {
            LearnPointers(c).Forget("apprentissage des pointeurs");
            return;
        }
        if (c.Saved.PointersChecks == 0)
        {
            ShowMessage("Chemin pas encore vérifié : sauvegarde, quitte et relance le jeu une fois, puis ☰ sur cette valeur.\n" +
                        "(Ⓐ et ◀ ▶ marchent déjà en direct.)");
            return;
        }
        var chains = session.ChainsPerCopy(c);
        if (chains.Count == 0)
        {
            Fail("Les chemins ne mènent pas à la valeur en ce moment (jeu pas encore chargé ?). Réessaie en pleine partie.");
            return;
        }
        Install(program, CheatCodeMaker.CreatePointers(name, chains, type, value),
            $"Chemin{(chains.Count > 1 ? "s" : "")} vérifié{(chains.Count > 1 ? "s" : "")} sur {c.Saved.PointersChecks} relance{(c.Saved.PointersChecks > 1 ? "s" : "")}, " +
            $"{chains.Count} copie{(chains.Count > 1 ? "s" : "")} de la valeur.\n" +
            "Attention : le code suit une PLACE en mémoire. Si le jeu y range autre chose (objet changé de case dans le sac), " +
            "il écrira au mauvais endroit. Choisir le nombre ici (Ⓐ) est plus sûr : OXYN vérifie l'empreinte avant chaque écriture.");
    }

    /// <summary>
    /// Mémorise les chemins de pointeurs d'une valeur (en arrière-plan, avec la barre) : elle sera retrouvée toute seule
    /// aux prochains lancements (rien n'y est écrit tant que le joueur ne choisit pas un nombre).
    /// </summary>
    private async Task LearnPointers(LiveCheat c)
    {
        var session = _session;
        if (session == null) return;
        _busyCts?.Cancel();
        var cts = _busyCts = new CancellationTokenSource();
        _mode = Mode.Busy;
        _busyText = "Mémorisation du chemin vers cette valeur…";
        _progress = 0;
        Render();
        var progress = BusyProgress();
        int found;
        try { found = await Task.Run(() => session.LearnPointers(c, progress, cts.Token), cts.Token); }
        catch (OperationCanceledException)
        {
            ShowMessage("Mémorisation annulée. La valeur reste enregistrée (☰ pour réessayer).");
            return;
        }
        catch (Exception ex)
        {
            Infrastructure.Log.Warn("Triches : recherche de pointeurs impossible", ex);
            ShowMessage("La recherche du chemin a échoué (émulateur fermé ?).");
            return;
        }
        Sound?.Invoke(found > 0 ? UiSound.Launch : UiSound.Back);
        ShowMessage(found switch
        {
            < 0 => "Valeur enregistrée. Mémoire du jeu introuvable : pas de chemin mémorisé (émulateur non pris en charge ?).",
            0 => "Valeur enregistrée, mais aucun chemin trouvé : au prochain lancement elle sera recherchée par son empreinte.",
            _ => "Valeur enregistrée et chemin mémorisé : aux prochains lancements elle sera retrouvée toute seule.\n\n" +
                 "Pour la changer : sélectionne-la ici et choisis le nombre (le dernier choisi est proposé). Il est écrit une fois, " +
                 "puis le jeu le fait évoluer normalement.",
        });
    }

    /// <summary>Ajoute le code activé aux codes du jeu, l'installe dans l'émulateur, en garde la copie .txt et l'annonce.</summary>
    private void Install(LoadedProgram program, CheatCode code, string note)
    {
        LoadCodes();
        var all = _codesAll ??= CheatCodes.Load();
        if (!all.TryGetValue(program.TitleId, out var game)) all[program.TitleId] = game = new GameCheatCodes();
        game.BuildId = program.BuildId;
        var i = game.Codes.FindIndex(x => string.Equals(x.Name, code.Name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) game.Codes[i] = code;
        else game.Codes.Add(code);
        CheatCodes.Save(all);
        var installed = CheatCodes.Apply(program.TitleId, game);
        var copy = CheatCodeMaker.Export(program.TitleId, game);
        Infrastructure.Log.Info($"Triches : code « {code.Name} » créé pour {program.TitleId} ({program.BuildId}).");
        Sound?.Invoke(installed ? UiSound.Launch : UiSound.Error);
        var text = installed
            ? $"Code « {code.Name} » créé et activé : il agira au prochain lancement du jeu (Quitter puis relancer)."
            : $"Code « {code.Name} » créé, mais pas installé dans l'émulateur (voir le journal).";
        if (note.Length > 0) text += "\n\n" + note;
        if (copy != null) text += $"\n\nFichier texte : {copy}";
        ShowMessage(text);
    }

    private void Fail(string message)
    {
        Sound?.Invoke(UiSound.Error);
        ShowMessage(message);
    }

    private async Task SearchCodesOnline()
    {
        _codesBusy = true;
        _codesMessage = "Recherche en ligne (switch-cheats-db, CheatSlips)…";
        Sound?.Invoke(UiSound.Select);
        Render();
        try
        {
            var (added, message) = await CheatCodes.SearchOnlineAsync(_codes!, _titleId!, _cheatSlipsToken);
            CheatCodes.Save(_codesAll!);
            _codesMessage = message;
            Sound?.Invoke(added > 0 ? UiSound.Launch : UiSound.Back);
        }
        catch (Exception ex)
        {
            Infrastructure.Log.Warn("Codes de triche en ligne (menu Guide)", ex);
            _codesMessage = "Recherche impossible (pas de connexion ?).";
            Sound?.Invoke(UiSound.Error);
        }
        _codesBusy = false;
        if (_mode == Mode.Codes) Render();
    }

    private void RenderCodes()
    {
        var t = _t;
        if (_codes == null) return;
        Text(_codes.BuildId == null ? "Version du jeu inconnue (notée à la fin de la partie)." : $"Version {_codes.BuildId}", t.SubText, 17);
        var total = 1 + _codes.Codes.Count;
        // Fenêtre de 8 lignes autour de la sélection.
        var first = Math.Clamp(_codeSel - 3, 0, Math.Max(0, total - 8));
        for (var i = first; i < Math.Min(total, first + 8); i++)
        {
            var on = i == _codeSel;
            if (i == 0)
            {
                _body.Children.Add(Row(_codesBusy ? "Recherche…" : "Chercher en ligne", null, on, false, ""));
                continue;
            }
            var c = _codes.Codes[i - 1];
            _body.Children.Add(Row(c.Name, null, on, false, c.Enabled ? "" : ""));
        }
        if (_codesMessage.Length > 0) Text(_codesMessage, t.SubText, 17);
        SetHints(_codeSel == 0 ? "Ⓐ Chercher     Ⓑ Retour" : "Ⓐ Activer / désactiver     Ⓑ Retour");
    }
}
