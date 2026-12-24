using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Oxyn.Widgets;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Controls;

/// <summary>
/// Champ de saisie et liste de la Barre de recherche (recherche, adresse, favoris, suggestions du moteur, commandes /xxx envoyées à l'IA
/// de Google, /correction hors ligne ; Haut/Bas, Entrée, Tab, Échap). Partagé par la fenêtre de saisie du module
/// (<see cref="SearchBarWindow"/>) : une seule logique de recherche.
/// </summary>
public sealed class SearchBarView : DockPanel
{
    private const int MaxSuggestions = 6, MaxBookmarkMatches = 3, MaxApps = 4;

    /// <summary>Ligne de la liste : symbole, titre, détail, action (Entrée ou clic) ; Complete = texte mis dans le champ par Tab.</summary>
    private sealed record Item(string Glyph, string Title, string? Detail, Action Run, string? Complete = null, string? AppId = null);

    private readonly SearchBarSettings _settings;
    private readonly Func<bool> _hostIsActive;
    private readonly TextBox _box = new();
    private readonly TextBlock _placeholder = new();
    private readonly StackPanel _list = new() { Margin = new Thickness(6, 0, 6, 6) };
    private readonly Border _listHost;
    private readonly DispatcherTimer _suggestTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly List<Item> _items = new();
    private List<string> _suggestions = new();
    private string _suggestedFor = "";
    private CancellationTokenSource? _suggestCts;
    private IReadOnlyList<Bookmark>? _bookmarks;
    private readonly Stack<(string Name, IReadOnlyList<Bookmark> Items)> _folders = new();
    private bool _favoritesMode, _closing;
    private int _selected;

    /// <param name="fieldHeight">Hauteur du champ (le texte et la pastille du moteur suivent).</param>
    /// <param name="listAbove">Liste au-dessus du champ (module en bas de l'écran) ; sinon en dessous.</param>
    /// <param name="hostIsActive">Vrai tant que la fenêtre qui porte la vue est active (la liste des moteurs ne doit pas la fermer).</param>
    public SearchBarView(SearchBarSettings settings, double fieldHeight, bool favorites, bool listAbove, Func<bool> hostIsActive)
    {
        _settings = settings;
        _hostIsActive = hostIsActive;
        _favoritesMode = favorites;
        var height = fieldHeight > 0 ? fieldHeight : settings.BarHeight;

        // Changer de moteur sans quitter la saisie : la liste est refaite (et les suggestions redemandées) aussitôt.
        var glass = SearchBarWidgetContent.EnginePill(() => _settings, () =>
        {
            _suggestions = new();
            _suggestedFor = "";
            if (_settings.Suggestions && _box.Text.Trim().Length > 0 && SearchBar.ParseCommand(_box.Text) is null) _suggestTimer.Start();
            Rebuild();
            FocusBox();
        }, () => Dispatcher.BeginInvoke(() => { if (!_hostIsActive()) CloseRequested?.Invoke(); }, DispatcherPriority.ApplicationIdle));
        SearchBarWidgetContent.SetPillText(glass, settings);
        SearchBarWidgetContent.SizePill(glass, height);
        var textSize = SearchBarWidgetContent.TextSize(height) + 1;

        _box.Background = Brushes.Transparent;
        _box.BorderThickness = new Thickness(0);
        _box.FontSize = textSize;
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextBrush");
        _box.SetResourceReference(TextBox.CaretBrushProperty, "TextBrush");
        _box.SetResourceReference(TextBox.SelectionBrushProperty, "AccentBrush");
        _box.TextChanged += (_, _) => OnTextChanged();
        _box.PreviewKeyDown += OnBoxKey;

        _placeholder.Text = SearchBarWidgetContent.Placeholder(settings);
        _placeholder.FontSize = textSize;
        _placeholder.IsHitTestVisible = false;
        _placeholder.VerticalAlignment = VerticalAlignment.Center;
        _placeholder.Margin = new Thickness(2, 0, 0, 0);
        _placeholder.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");

        var star = new Border
        {
            Width = 34, Height = 30, Margin = new Thickness(4, 0, 5, 0), CornerRadius = new CornerRadius(15), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, ToolTip = "Favoris du navigateur", Child = Symbol("", 12, sub: true),
            Visibility = settings.Bookmarks ? Visibility.Visible : Visibility.Collapsed
        };
        star.MouseEnter += (_, _) => star.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
        star.MouseLeave += (_, _) => star.Background = Brushes.Transparent;
        star.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _favoritesMode = !_favoritesMode || _box.Text.Length > 0;
            _folders.Clear();
            if (_box.Text.Length > 0) _box.Clear(); else Rebuild();
            _box.Focus();
        };

        var input = new Grid { Height = height };
        input.Children.Add(_box);
        input.Children.Add(_placeholder);
        var row = new DockPanel();
        DockPanel.SetDock(glass, Dock.Left);
        DockPanel.SetDock(star, Dock.Right);
        row.Children.Add(glass);
        row.Children.Add(star);
        row.Children.Add(input);

        _listHost = new Border { Child = _list, Visibility = Visibility.Collapsed };
        SetDock(row, listAbove ? Dock.Bottom : Dock.Top);
        SetDock(_listHost, listAbove ? Dock.Top : Dock.Bottom);
        Children.Add(row);
        Children.Add(_listHost);
        InputHeight = height;

        _suggestTimer.Tick += (_, _) => { _suggestTimer.Stop(); FetchSuggestionsAsync().Forget("suggestions de recherche"); };
        Loaded += (_, _) => Rebuild();
    }

    /// <summary>Nombre maximal de lignes affichées (au-delà, les moins pertinentes sont écartées).</summary>
    public int MaxRows { get; set; } = int.MaxValue;

    /// <summary>Proposer aussi les applications installées (recherche de l'île).</summary>
    public bool SearchApps { get; init; }

    /// <summary>Hauteur du champ de saisie.</summary>
    public double InputHeight { get; }

    /// <summary>Hauteur d'une ligne de la liste, marges comprises (pour calculer la place nécessaire).</summary>
    public const double RowHeight = 38;

    /// <summary>Échap sans rien à effacer, ou action terminée (adresse ouverte) : l'hôte referme la saisie.</summary>
    public event Action? CloseRequested;

    /// <summary>La liste a changé (nombre de lignes) : l'hôte ajuste sa taille.</summary>
    public event Action? ResultsChanged;

    public void FocusBox()
    {
        _box.Focus();
        Keyboard.Focus(_box);
    }

    /// <summary>Arrête les suggestions en cours (fermeture).</summary>
    public void Shutdown()
    {
        _closing = true;
        _suggestTimer.Stop();
        _suggestCts?.Cancel();
    }

    private static TextBlock Symbol(string glyph, double size, bool sub = false)
    {
        var t = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily(ShortcutIcons.SymbolFont), FontSize = size,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, sub ? "SubTextBrush" : "TextBrush");
        return t;
    }

    // ---------- Saisie ----------

    private void OnTextChanged()
    {
        _placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_box.Text.Length > 0) _favoritesMode = false;
        _suggestTimer.Stop();
        var text = _box.Text.Trim();
        if (_settings.Suggestions && text.Length > 0 && SearchBar.ParseCommand(text) is null && text != _suggestedFor)
            _suggestTimer.Start();
        if (text.Length == 0) { _suggestions = new(); _suggestedFor = ""; }
        Rebuild();
    }

    private async Task FetchSuggestionsAsync()
    {
        var text = _box.Text.Trim();
        _suggestCts?.Cancel();
        var cts = _suggestCts = new CancellationTokenSource();
        var result = await SearchBar.FetchSuggestionsAsync(SearchBar.Engine(_settings), text, cts.Token);
        if (cts.IsCancellationRequested || _closing || _box.Text.Trim() != text) return;
        _suggestions = result;
        _suggestedFor = text;
        Rebuild(keepSelection: true);
    }

    private void OnBoxKey(object sender, KeyEventArgs e)
    {
        if (HandleKey(e.Key)) e.Handled = true;
    }

    /// <summary>Touche de navigation (Haut, Bas, Entrée, Tab, Échap) : vrai si elle est traitée.</summary>
    internal bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Down:
                Select(_selected + 1);
                return true;
            case Key.Up:
                Select(_selected - 1);
                return true;
            case Key.Enter:
                if (_selected >= 0 && _selected < _items.Count) _items[_selected].Run();
                return true;
            case Key.Tab:
                if (_selected >= 0 && _selected < _items.Count && _items[_selected].Complete is { } complete) SetText(complete);
                return true;
            case Key.Escape:
                if (_folders.Count > 0) { _folders.Pop(); Rebuild(); }
                else if (_box.Text.Length > 0) _box.Clear();
                else CloseRequested?.Invoke();
                return true;
        }
        return false;
    }

    private void SetText(string text)
    {
        _box.Text = text;
        _box.CaretIndex = text.Length;
        _box.Focus();
    }

    // ---------- Liste ----------

    private void Rebuild(bool keepSelection = false)
    {
        var previous = keepSelection && _selected >= 0 && _selected < _items.Count ? _items[_selected].Title : null;
        var count = _items.Count;
        _items.Clear();
        var text = _box.Text.Trim();
        if (_favoritesMode || (text.Length == 0 && _settings.Bookmarks && _folders.Count > 0)) AddFavorites();
        else if (text.Length == 0) { /* rien : la liste reste fermée */ }
        else if (SearchBar.ParseCommand(_box.Text) is { } command) AddCommandItems(command.Name, command.Argument, _box.Text.TrimStart().Contains(' '));
        else AddSearchItems(text);

        if (_items.Count > MaxRows) _items.RemoveRange(MaxRows, _items.Count - MaxRows);
        _list.Children.Clear();
        for (var i = 0; i < _items.Count; i++) _list.Children.Add(BuildRow(_items[i], i));
        _listHost.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var index = previous is null ? 0 : _items.FindIndex(it => it.Title == previous);
        Select(index < 0 ? 0 : index);
        if (count != _items.Count) ResultsChanged?.Invoke();
    }

    private void AddSearchItems(string text)
    {
        var engine = SearchBar.Engine(_settings);
        // Applications d'abord : « Entrée » lance celle dont le nom commence par le texte tapé.
        if (SearchApps)
            foreach (var app in AppCatalog.Find(text, MaxApps))
                _items.Add(new("\uECAA", app.Name, "Application", () => { AppCatalog.Launch(app); CloseRequested?.Invoke(); }, app.Name, app.Id));
        if (SearchBar.AsUrl(text) is { } url) _items.Add(new("", $"Ouvrir {text}", url, () => Go(url)));
        _items.Add(new("", text, $"Rechercher avec {engine.Name}", () => Go(SearchBar.SearchUrl(engine, text))));
        if (_settings.Bookmarks)
            foreach (var b in SearchBar.FindBookmarks(Bookmarks, text).DistinctBy(b => b.Url).Take(MaxBookmarkMatches))
                _items.Add(new("", b.Name, b.Url, () => Go(b.Url!)));
        if (_suggestedFor == text || _suggestions.Count > 0)
            foreach (var s in _suggestions.Where(s => !string.Equals(s, text, StringComparison.CurrentCultureIgnoreCase)).Take(MaxSuggestions))
                _items.Add(new("", s, null, () => Go(SearchBar.SearchUrl(engine, s)), s));
    }

    /// <summary>Commandes choisies par l'utilisateur (aucune par défaut), avec leur nom tel qu'il se tape après « / ».</summary>
    private IEnumerable<(string Name, SearchCommand Command)> AllCommands()
        => _settings.Commands.Where(c => c.Name.Trim().Length > 0).Select(c => (SearchBar.CommandKey(c.Name), c));

    private static string Describe(SearchCommand c)
        => c.Correction ? "Corrige l'orthographe (correcteur de Windows, hors ligne) et copie le texte" : c.Prompt;

    private void AddCommandItems(string name, string argument, bool typedSpace)
    {
        if (_settings.Commands.Count == 0)
        {
            _items.Add(new("", "Aucune commande", "Choisis tes commandes dans Paramètres › Widgets › Barre de recherche", () => { }));
            return;
        }
        var known = AllCommands().FirstOrDefault(c => c.Name == name).Command;
        if (typedSpace && known is not null)
        {
            if (known.Correction)
            {
                if (argument.Length == 0) { _items.Add(new("", "Tape le texte à corriger", null, () => { })); return; }
                var corrected = SpellCorrector.Correct(argument);
                if (corrected is null) { _items.Add(new("", "Correcteur de Windows indisponible", "Installe le français dans les langues de Windows", () => { })); return; }
                _items.Add(new("", corrected, corrected == argument ? "Aucune faute trouvée · Entrée pour copier" : "Texte corrigé · Entrée pour copier", () => CopyAndClose(corrected)));
                return;
            }
            var prompt = SearchBar.BuildPrompt(known.Prompt, argument);
            _items.Add(new("", argument.Length == 0 ? $"/{name}" : prompt, "Demander à l'IA de Google", () => Go(SearchBar.AiUrl(prompt))));
            return;
        }
        // Nom en cours de frappe : commandes correspondantes ; Tab ou Entrée complète « /nom ».
        foreach (var (n, command) in AllCommands().Where(c => c.Name.StartsWith(name, StringComparison.Ordinal)))
        {
            var complete = $"/{n} ";
            _items.Add(new(command.Correction ? "" : "", $"/{n}", Describe(command), () => SetText(complete), complete));
        }
        if (_items.Count == 0) _items.Add(new("", $"Commande inconnue : /{name}", "Commandes modifiables dans Paramètres › Widgets › Barre de recherche", () => { }));
    }

    /// <summary>Favoris choisis dans les réglages (adresses invalides ignorées).</summary>
    private IReadOnlyList<Bookmark> Bookmarks => _bookmarks ??= _settings.Favorites
        .Where(f => f.Url.Trim().Length > 0)
        .Select(f => new Bookmark(f.Name.Trim().Length > 0 ? f.Name.Trim() : f.Url.Trim(), SearchBar.AsUrl(f.Url) ?? f.Url.Trim(), Array.Empty<Bookmark>()))
        .ToList();

    private void AddFavorites()
    {
        if (_folders.Count > 0)
        {
            _items.Add(new("", _folders.Peek().Name, "Retour", () => { _folders.Pop(); Rebuild(); }));
        }
        var items = _folders.Count > 0 ? _folders.Peek().Items : Bookmarks;
        if (items.Count == 0 && _folders.Count == 0)
        {
            _items.Add(new("", "Aucun favori", "Choisis tes favoris dans Paramètres › Widgets › Barre de recherche", () => { }));
            return;
        }
        foreach (var b in items)
        {
            if (b.IsFolder)
            {
                var folder = b;
                _items.Add(new("", b.Name, $"{b.Children.Count} élément{(b.Children.Count > 1 ? "s" : "")}",
                    () => { _folders.Push((folder.Name, folder.Children)); Rebuild(); }));
            }
            else _items.Add(new("", b.Name, b.Url, () => Go(b.Url!)));
        }
    }

    private Border BuildRow(Item item, int index)
    {
        var title = new TextBlock { Text = item.Title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        if (!string.IsNullOrEmpty(item.Detail))
        {
            var detail = new TextBlock { Text = item.Detail, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            text.Children.Add(detail);
        }
        FrameworkElement icon = item.AppId is { } appId ? AppIcon(appId, item.Glyph) : Symbol(item.Glyph, 14, sub: true);
        icon.Width = 22;
        icon.Margin = new Thickness(6, 0, 10, 0);
        var row = new DockPanel { Children = { icon, text } };
        SetDock(icon, Dock.Left);
        var border = new Border
        {
            MinHeight = RowHeight, Padding = new Thickness(4, 5, 10, 5), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand,
            Background = Brushes.Transparent, Child = row
        };
        border.MouseEnter += (_, _) => Select(index);
        border.MouseLeftButtonUp += (_, e) => { e.Handled = true; item.Run(); };
        return border;
    }

    /// <summary>Icône de l'application, lue en arrière-plan ; un symbole en attendant.</summary>
    private static FrameworkElement AppIcon(string appId, string glyph)
    {
        var host = new Grid { Height = 22 };
        void Show(System.Windows.Media.ImageSource? image)
        {
            host.Children.Clear();
            host.Children.Add(image is null ? Symbol(glyph, 14, sub: true) : new System.Windows.Controls.Image { Source = image, Width = 22, Height = 22 });
        }
        var known = AppCatalog.CachedIcon(appId);
        Show(known);
        if (known is null)
            SafeAsync.Run(async () =>
            {
                if (await AppCatalog.LoadIconAsync(appId) is { } image) Show(image);
            }, "icône d'application", notifyUser: false);
        return host;
    }

    private void Select(int index)
    {
        if (_items.Count == 0) { _selected = -1; return; }
        _selected = (index % _items.Count + _items.Count) % _items.Count;
        for (var i = 0; i < _list.Children.Count; i++)
        {
            var border = (Border)_list.Children[i];
            if (i == _selected) border.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
            else border.Background = Brushes.Transparent;
        }
    }

    // ---------- Actions ----------

    private void Go(string url)
    {
        SearchBar.Open(url);
        CloseRequested?.Invoke();
    }

    private void CopyAndClose(string text)
    {
        try
        {
            Clipboard.SetText(text);
            TrayIconService.ShowNotice("Texte corrigé copié dans le presse-papiers.");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Log.Warn("Presse-papiers occupé : texte corrigé non copié", ex);
        }
        CloseRequested?.Invoke();
    }
}
