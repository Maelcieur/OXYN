using System.Windows;
using System.Windows.Controls;
using Oxyn.Deck;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode.Cheats;

/// <summary>
/// Nom d'une valeur (nouvelle, ou à renommer avec Ⓧ) : « Nom personnalisé… » en tête de liste, puis les noms proposés.
/// Le nom personnalisé se tape sur un clavier AZERTY à la manette (même logique que le clavier tactile de la Switch :
/// lettres, chiffres et symboles, accents, majuscule).
/// </summary>
public sealed partial class CheatPanel
{
    private const int MaxNameLength = 32;
    private const string CustomName = "✎  Nom personnalisé…";

    /// <summary>Valeur à renommer ; null = on nomme le résultat de la recherche.</summary>
    private LiveCheat? _renaming;
    private TextEntryModel? _keyboard;
    private int _keyRow, _keyCol;

    private static int NameCount => CheatSession.Names.Length + 1;

    private static string NameAt(int i) => i == 0 ? CustomName : CheatSession.Names[i - 1];

    private void OpenNames(LiveCheat? renaming = null)
    {
        _renaming = renaming;
        _mode = Mode.Names;
        _nameSel = 0;
        Sound?.Invoke(renaming == null ? UiSound.Launch : UiSound.Open);
        Render();
    }

    private void HandleNames(PadButtons b)
    {
        var n = NameCount;
        switch (b)
        {
            case PadButtons.Up: _nameSel = (_nameSel + n - 1) % n; Sound?.Invoke(UiSound.Move); break;
            case PadButtons.Down: _nameSel = (_nameSel + 1) % n; Sound?.Invoke(UiSound.Move); break;
            case PadButtons.B:
                _mode = Mode.List;
                _renaming = null;
                Sound?.Invoke(UiSound.Back);
                break;
            case PadButtons.A:
                if (_nameSel == 0) OpenKeyboard();
                else CommitName(CheatSession.Names[_nameSel - 1]);
                return;
        }
        Render();
    }

    /// <summary>Nom choisi : renomme la valeur, ou enregistre le résultat de la recherche (et mémorise son chemin).</summary>
    private void CommitName(string name)
    {
        _keyboard = null;
        if (_renaming is { } target)
        {
            _renaming = null;
            _session?.Rename(target, name);
            Sound?.Invoke(UiSound.Select);
            _mode = Mode.List;
            _sel = Math.Max(0, Rows().FindIndex(r => r.Cheat == target));
            Render();
            return;
        }
        var live = _session?.SaveSearch(name);
        Sound?.Invoke(live != null ? UiSound.Select : UiSound.Error);
        _mode = Mode.List;
        if (live != null) _sel = Math.Max(0, Rows().FindIndex(r => r.Cheat == live));
        // Chemin de pointeurs mémorisé tout de suite : la valeur sera retrouvée seule aux prochains lancements.
        if (live != null && CodesAvailable) { LearnPointers(live).Forget("apprentissage des pointeurs"); return; }
        Render();
    }

    private void RenderNames()
    {
        Text(_renaming != null ? $"Nouveau nom pour « {_renaming.Name} » :" : "Comment s'appelle cette valeur ?", _t.SubText, 20);
        // Fenêtre de 8 noms autour de la sélection.
        var first = Math.Clamp(_nameSel - 3, 0, Math.Max(0, NameCount - 8));
        for (var i = first; i < Math.Min(NameCount, first + 8); i++)
            _body.Children.Add(Row(NameAt(i), null, i == _nameSel, false));
        SetHints(_renaming != null ? "Ⓐ Choisir     Ⓑ Annuler" : "Ⓐ Enregistrer     Ⓑ Plus tard");
    }

    // ---------- Clavier à la manette ----------

    private void OpenKeyboard()
    {
        _keyboard = new TextEntryModel(MaxNameLength, _renaming?.Name);
        _keyRow = 0;
        _keyCol = 0;
        _mode = Mode.Keyboard;
        Sound?.Invoke(UiSound.Open);
        Render();
    }

    /// <summary>Croix : touche ; Ⓐ : taper ; Ⓑ : effacer ; Ⓨ : retour aux noms ; touche OK : valider.</summary>
    private void HandleKeyboard(PadButtons b)
    {
        var kb = _keyboard;
        if (kb == null) { _mode = Mode.Names; Render(); return; }
        var rows = kb.CurrentRows;
        switch (b)
        {
            case PadButtons.Up:
                _keyRow = (_keyRow + rows.Count - 1) % rows.Count;
                _keyCol = Math.Min(_keyCol, rows[_keyRow].Length - 1);
                Sound?.Invoke(UiSound.Move);
                break;
            case PadButtons.Down:
                _keyRow = (_keyRow + 1) % rows.Count;
                _keyCol = Math.Min(_keyCol, rows[_keyRow].Length - 1);
                Sound?.Invoke(UiSound.Move);
                break;
            case PadButtons.Left:
                _keyCol = (_keyCol + rows[_keyRow].Length - 1) % rows[_keyRow].Length;
                Sound?.Invoke(UiSound.Move);
                break;
            case PadButtons.Right:
                _keyCol = (_keyCol + 1) % rows[_keyRow].Length;
                Sound?.Invoke(UiSound.Move);
                break;
            case PadButtons.B:
                kb.Backspace();
                Sound?.Invoke(UiSound.Back);
                break;
            case PadButtons.Y:
                _keyboard = null;
                _mode = Mode.Names;
                Sound?.Invoke(UiSound.Back);
                break;
            case PadButtons.A:
                if (kb.Press(rows[_keyRow][_keyCol]))
                {
                    var text = kb.Text.Trim();
                    if (text.Length > 0) { CommitName(text); return; }
                    Sound?.Invoke(UiSound.Error);
                    break;
                }
                Sound?.Invoke(UiSound.Select);
                // Changement de couche (123, éà, ABC) : la position reste sur une touche existante.
                rows = kb.CurrentRows;
                _keyRow = Math.Min(_keyRow, rows.Count - 1);
                _keyCol = Math.Min(_keyCol, rows[_keyRow].Length - 1);
                break;
        }
        Render();
    }

    private void RenderKeyboard()
    {
        var t = _t;
        var kb = _keyboard!;
        _body.Children.Add(new Border
        {
            Background = t.Brush(t.WithAlpha(t.Text, 0x18)), CornerRadius = new CornerRadius(Math.Max(6, t.Corner)),
            Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 0, 0, 14),
            Child = new TextBlock { Text = kb.Text + "▏", FontSize = 26, Foreground = t.Brush(t.Text), TextTrimming = TextTrimming.CharacterEllipsis },
        });
        var keys = new StackPanel();
        var rows = kb.CurrentRows;
        for (var r = 0; r < rows.Count; r++)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            for (var c = 0; c < rows[r].Length; c++)
            {
                var key = rows[r][c];
                var on = r == _keyRow && c == _keyCol;
                var label = key switch
                {
                    TextEntryModel.EnterKey => "OK",
                    TextEntryModel.ShiftKey when kb.Shift == ShiftMode.Locked => "⇪",
                    _ => kb.Label(key),
                };
                var lit = key == TextEntryModel.ShiftKey && kb.Shift != ShiftMode.Off;
                line.Children.Add(new Border
                {
                    Width = key == TextEntryModel.SpaceKey ? 200 : TextEntryModel.IsSpecial(key) ? 72 : 46, Height = 46,
                    Margin = new Thickness(3), CornerRadius = new CornerRadius(Math.Max(6, t.Corner)),
                    Background = on ? t.Brush(t.Accent) : t.Brush(t.WithAlpha(t.Text, lit ? (byte)0x45 : (byte)0x18)),
                    Child = new TextBlock
                    {
                        Text = label, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = on ? t.Brush(t.OnAccent) : t.Brush(t.Text),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center,
                    },
                });
            }
            keys.Children.Add(line);
        }
        // Le clavier se réduit si le panneau est plus étroit que lui.
        _body.Children.Add(new Viewbox { Child = keys, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = System.Windows.HorizontalAlignment.Center });
        SetHints("✚ Touche   Ⓐ Taper   Ⓑ Effacer   Ⓨ Retour   OK Valider");
    }
}
