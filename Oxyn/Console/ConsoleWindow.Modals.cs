using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode;

// Interface TV : fenêtres de dialogue en superposition, tout à la manette (choix entre plusieurs actions, import des jeux installés).
public partial class ConsoleWindow
{
    /// <summary>Grille 1920x1080 de l'interface : les dialogues s'y superposent au menu.</summary>
    private Grid ModalHost => (Grid)ThemePanel.Parent;

    private Border NewOverlay()
    {
        var overlay = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x05, 0x07, 0x0B)), Opacity = 0 };
        Panel.SetZIndex(overlay, 50);
        ModalHost.Children.Add(overlay);
        overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        return overlay;
    }

    private Border Card(UIElement content, double width) => new()
    {
        Width = width, Padding = new Thickness(52, 44, 52, 44), CornerRadius = new CornerRadius(_theme.Corner + 6),
        Background = _theme.Brush(_theme.Panel), BorderBrush = _theme.Brush(_theme.WithAlpha(_theme.Text, 0x40)), BorderThickness = new Thickness(1.5),
        HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center,
        Child = content,
    };

    private UIElement ModalButton(string label, bool selected, double fontSize = 30)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(Math.Max(8, _theme.Corner)), Padding = new Thickness(26, 14, 26, 14), Margin = new Thickness(0, 10, 0, 0),
            Background = selected ? _theme.Brush(_theme.Accent) : new SolidColorBrush(Soft(0x22)),
            BorderBrush = selected ? TextBrush : Brushes.Transparent, BorderThickness = new Thickness(2),
            Cursor = System.Windows.Input.Cursors.Hand,
            Child = new TextBlock
            {
                Text = label, FontSize = fontSize, FontWeight = selected ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                Foreground = selected ? _theme.Brush(_theme.OnAccent) : TextBrush,
            },
        };
    }

    // ---------- Choix entre plusieurs actions (jeu déjà en cours...) ----------

    private Border? _choice;
    private string _choiceTitle = "", _choiceMessage = "";
    private List<(string Label, Action Run)> _choiceItems = new();
    private int _choiceSel;

    /// <summary>Ouvre un dialogue : Haut / Bas choisit, A valide, B annule (la dernière entrée sert souvent d'« Annuler »).</summary>
    private void OpenChoice(string title, string message, params (string Label, Action Run)[] items)
    {
        if (_choice != null || _closed) return;
        _choiceTitle = title;
        _choiceMessage = message;
        _choiceItems = items.ToList();
        _choiceSel = 0;
        _choice = NewOverlay();
        Feedback(UiSound.Open);
        RenderChoice();
        RenderHints();
    }

    private void RenderChoice()
    {
        if (_choice == null) return;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = _choiceTitle, FontSize = 46, FontWeight = FontWeights.Bold, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = _choiceMessage, FontSize = 26, Foreground = SubBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 18) });
        for (var i = 0; i < _choiceItems.Count; i++)
        {
            var idx = i;
            var button = ModalButton(_choiceItems[i].Label, i == _choiceSel);
            button.MouseLeftButtonUp += (_, _) => { _choiceSel = idx; RunChoice(); };
            panel.Children.Add(button);
        }
        _choice.Child = Card(panel, 1200);
    }

    private void HandleChoiceKey(Key key)
    {
        switch (key)
        {
            case Key.Up: case Key.Left:
                if (_choiceSel > 0) { _choiceSel--; Feedback(UiSound.Move); RenderChoice(); }
                break;
            case Key.Down: case Key.Right:
                if (_choiceSel < _choiceItems.Count - 1) { _choiceSel++; Feedback(UiSound.Move); RenderChoice(); }
                break;
            case Key.Enter: RunChoice(); break;
            case Key.Escape: case Key.T: CloseChoice(); Feedback(UiSound.Back); break;
        }
    }

    private void RunChoice()
    {
        if (_choice == null || _choiceSel >= _choiceItems.Count) return;
        var run = _choiceItems[_choiceSel].Run;
        CloseChoice();
        Feedback(UiSound.Select);
        try { run(); }
        catch (Exception ex) { Log.Warn("Mode console : action du dialogue", ex); }
    }

    private void CloseChoice()
    {
        if (_choice == null) return;
        ModalHost.Children.Remove(_choice);
        _choice = null;
        RenderHints();
    }

    // ---------- Import des jeux installés (Steam, Epic, GOG, Game Pass) ----------

    private Border? _import;
    private List<DetectedGame> _importItems = new();
    private readonly HashSet<string> _importChecked = new();
    private int _importSel;
    private bool _importScanning, _importBusy;
    private const int ImportRows = 9;

    /// <summary>Cherche les jeux installés sur le PC et propose de les ajouter (liste à cocher, à la manette).</summary>
    private async Task OpenImport()
    {
        if (_import != null || _choice != null || _playing || _closed) return;
        _import = NewOverlay();
        _importItems = new();
        _importChecked.Clear();
        _importSel = 0;
        _importScanning = true;
        _importBusy = false;
        Feedback(UiSound.Open);
        RenderImport();
        RenderHints();
        try
        {
            var found = await GameDetector.ScanAsync();
            if (_closed || _import == null) return;
            _library.Load();
            _importItems = GameDetector.NewOnly(found, _library.Games);
            foreach (var g in _importItems) _importChecked.Add(g.Key);
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : détection des jeux", ex);
        }
        _importScanning = false;
        if (!_closed && _import != null) RenderImport();
    }

    private void RenderImport()
    {
        if (_import == null) return;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Jeux installés sur ce PC", FontSize = 46, FontWeight = FontWeights.Bold, Foreground = TextBrush });
        if (_importScanning || _importBusy)
        {
            panel.Children.Add(new TextBlock
            {
                Text = _importBusy ? "Ajout des jeux…" : "Recherche dans Steam, Epic, GOG et Game Pass…", FontSize = 28, Foreground = SubBrush, Margin = new Thickness(0, 24, 0, 8),
            });
            _import.Child = Card(panel, 1200);
            return;
        }
        if (_importItems.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Aucun nouveau jeu trouvé (Steam, Epic, GOG, Game Pass). Les jeux déjà ajoutés ne sont pas proposés de nouveau.",
                FontSize = 28, Foreground = SubBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 24, 0, 8),
            });
            _import.Child = Card(panel, 1200);
            return;
        }
        panel.Children.Add(new TextBlock
        {
            Text = $"{_importChecked.Count} jeu(x) coché(s) sur {_importItems.Count}. Les jaquettes sont téléchargées après l'ajout.",
            FontSize = 24, Foreground = SubBrush, Margin = new Thickness(0, 8, 0, 14),
        });
        // Fenêtre glissante de ImportRows lignes autour de la sélection.
        var first = Math.Clamp(_importSel - ImportRows / 2, 0, Math.Max(0, _importItems.Count - ImportRows));
        for (var i = first; i < Math.Min(_importItems.Count, first + ImportRows); i++)
        {
            var g = _importItems[i];
            var on = i == _importSel;
            var idx = i;
            var row = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 3, 0, 0),
                Background = on ? new SolidColorBrush(_theme.WithAlpha(_theme.Accent, 0x55)) : Brushes.Transparent,
                BorderBrush = on ? _theme.Brush(_theme.Accent) : Brushes.Transparent, BorderThickness = new Thickness(2),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            var line = new DockPanel();
            line.Children.Add(new TextBlock { Text = _importChecked.Contains(g.Key) ? "☑" : "☐", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 30, Foreground = _importChecked.Contains(g.Key) ? _theme.Brush(_theme.Accent) : SubBrush, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
            var source = new TextBlock { Text = g.Source == "Xbox" ? "Game Pass" : g.Source, FontSize = 22, Foreground = SubBrush, VerticalAlignment = System.Windows.VerticalAlignment.Center };
            DockPanel.SetDock(source, Dock.Right);
            line.Children.Add(source);
            line.Children.Add(new TextBlock { Text = g.Title, FontSize = 28, Foreground = TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            row.Child = line;
            row.MouseLeftButtonUp += (_, _) => { _importSel = idx; ToggleImport(); };
            panel.Children.Add(row);
        }
        _import.Child = Card(panel, 1300);
    }

    private void ToggleImport()
    {
        if (_importSel >= _importItems.Count) return;
        var key = _importItems[_importSel].Key;
        if (!_importChecked.Remove(key)) _importChecked.Add(key);
        Feedback(UiSound.Tab);
        RenderImport();
    }

    private void HandleImportKey(Key key)
    {
        if (_importScanning || _importBusy)
        {
            if (key == Key.Escape && !_importBusy) CloseImport();
            return;
        }
        switch (key)
        {
            case Key.Up: if (_importSel > 0) { _importSel--; Feedback(UiSound.Move); RenderImport(); } break;
            case Key.Down: if (_importSel < _importItems.Count - 1) { _importSel++; Feedback(UiSound.Move); RenderImport(); } break;
            case Key.Enter: ToggleImport(); break;
            case Key.I:   // Y : tout cocher, ou tout décocher si tout l'est déjà
                if (_importChecked.Count == _importItems.Count) _importChecked.Clear();
                else foreach (var g in _importItems) _importChecked.Add(g.Key);
                Feedback(UiSound.Tab);
                RenderImport();
                break;
            case Key.X: case Key.T: ImportCheckedAsync().Forget("import des jeux cochés"); break;
            case Key.Escape: CloseImport(); Feedback(UiSound.Back); break;
        }
    }

    private void CloseImport()
    {
        if (_import == null) return;
        ModalHost.Children.Remove(_import);
        _import = null;
        RenderHints();
    }

    private async Task ImportCheckedAsync()
    {
        var chosen = _importItems.Where(g => _importChecked.Contains(g.Key)).ToList();
        if (chosen.Count == 0) { Feedback(UiSound.Error); return; }
        _importBusy = true;
        RenderImport();
        try
        {
            var added = GameImporter.Import(_library, chosen);
            CloseImport();
            _importBusy = false;
            Feedback(UiSound.Select);
            if (_closed) return;
            Reload();
            ShowToast($"{added.Count} jeu(x) ajouté(s), téléchargement des jaquettes…");
            if (added.Count == 0) return;
            var results = await GameImporter.FetchArtworkAsync(added, "");   // magasin Steam seulement (pas de clé SteamGridDB ici)
            if (_closed) return;
            GameImporter.ApplyArtwork(_library, results);
            Reload();
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : import des jeux", ex);
            _importBusy = false;
            CloseImport();
            if (!_closed) ShowToast("Import impossible");
        }
    }
}
