using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Infrastructure;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

// Île dépliée : onglets, pages (boutons, réglettes, widgets, recherche, minuteur…) et activités passagères.
internal sealed partial class IslandWindow
{
    private const double Side = 16, Gap = 8;

    /// <summary>Une page construite : son contenu, ses modules et ce qui doit être remis à jour.</summary>
    private sealed record BuiltPage(FrameworkElement Root, List<ModuleCard> Cards, List<Action> Refreshers, SearchBarView? Search, bool HasBrightness, IReadOnlyList<UIElement> AudioLists);

    private readonly StackPanel _openHost = new();
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    /// <summary>Petites icônes avec leur valeur, sous les onglets ; à la ligne si elles sont nombreuses.</summary>
    private readonly WrapPanel _status = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(Side - 6, 0, Side - 6, 8) };
    private readonly ScrollViewer _scroller = new()
    {
        // Barre d'origine cachée : elle prendrait de la largeur et couperait les éléments ; un trait fin posé par-dessus la remplace.
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
    };
    private readonly Dictionary<int, BuiltPage> _built = new();
    private int _page;
    private TextBlock _pin = null!;

    private BuiltPage? Current => _built.GetValueOrDefault(_page);
    private SearchBarView? _searchView => Current?.Search;

    /// <summary>Contenus des modules montrés en ce moment (aucun quand l'île est repliée : rien n'est lu pour eux).</summary>
    public IEnumerable<UIElement> LiveContents => _mode == Mode.Open ? Cards.Select(c => c.ModuleContent).Concat(Current?.AudioLists ?? Array.Empty<UIElement>()) : Enumerable.Empty<UIElement>();

    /// <summary>Cartes de toutes les pages déjà construites.</summary>
    public IEnumerable<ModuleCard> BuiltCards => _built.Values.SelectMany(p => p.Cards);

    /// <summary>Cartes de la page montrée.</summary>
    public IEnumerable<ModuleCard> Cards => _mode == Mode.Open ? Current?.Cards ?? Enumerable.Empty<ModuleCard>() : Enumerable.Empty<ModuleCard>();

    private void BuildOpenHost()
    {
        _pin = IslandUi.Glyph("\uE718", 13, "SubTextBrush");
        var pin = IslandUi.Pressable(_pin, 9, "Garder l'île ouverte", () =>
        {
            _pinned = !_pinned;
            _pin.SetResourceReference(TextBlock.ForegroundProperty, _pinned ? "AccentBrush" : "SubTextBrush");
            _pin.Text = _pinned ? "\uE77A" : "\uE718";
        });
        var gear = IslandUi.Pressable(IslandUi.Glyph("\uE713", 13, "SubTextBrush"), 9, "Réglages de l'île", () =>
        {
            Collapse();
            _host.OpenSettings("ile");
        });
        _pencil = IslandUi.Glyph("\uE70F", 13, "SubTextBrush");
        var pencil = IslandUi.Pressable(_pencil, 9, "Placer les éléments de cette page", () => Guard(() => { if (_editing) EndEdit(); else BeginEdit(); }, "modification de la page"));
        pin.Width = pin.Height = gear.Width = gear.Height = pencil.Width = pencil.Height = 28;
        BuildEditBar();
        var header = new DockPanel { Margin = new Thickness(Side - 4, 10, Side - 4, 6) };
        DockPanel.SetDock(gear, Dock.Right);
        DockPanel.SetDock(pin, Dock.Right);
        header.Children.Add(gear);
        header.Children.Add(pin);
        DockPanel.SetDock(pencil, Dock.Right);
        header.Children.Add(pencil);
        // Beaucoup de pages : les onglets défilent, l'onglet courant et le bouton « + » restent visibles.
        Border add = null!;
        add = IslandUi.Pressable(IslandUi.Glyph("\uE710", 11, "SubTextBrush"), 14, "Ajouter une page", () => IslandUi.PickIcon(add, null, icon => Guard(() => AddPage(icon), "ajout d'une page")));
        add.Width = add.Height = 28;
        DockPanel.SetDock(add, Dock.Right);
        var strip = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 6, 0) };
        strip.Children.Add(add);
        header.Children.Add(strip);
        strip.Children.Add(new ScrollViewer
        {
            Content = _tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        });
        // Molette sur les onglets : page suivante ou précédente.
        header.Background = Brushes.Transparent;
        header.PreviewMouseWheel += (_, e) => { e.Handled = true; ShowPage(_page + (e.Delta > 0 ? -1 : 1), animate: true); };
        _openHost.Children.Add(header);
        _openHost.Children.Add(_status);
        _openHost.Children.Add(_editBar);
        var thumb = new Border
        {
            Width = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        thumb.SetResourceReference(Border.BackgroundProperty, "SubTextBrush");
        _scroller.ScrollChanged += (_, _) =>
        {
            var (view, all) = (_scroller.ViewportHeight, _scroller.ExtentHeight);
            thumb.Visibility = all > view + 1 && view > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (thumb.Visibility != Visibility.Visible) return;
            thumb.Height = Math.Max(24, view * view / all);
            thumb.Margin = new Thickness(0, (view - thumb.Height) * _scroller.VerticalOffset / (all - view), 5, 0);
        };
        _openHost.Children.Add(new Grid { Children = { _scroller, thumb } });
        _openHost.SizeChanged += (_, e) =>
        {
            // La liste de recherche ou un widget a changé de hauteur : la forme suit.
            if (e.HeightChanged) FollowContent();
        };
    }

    // ---------- Pages ----------

    private void ShowPage(int index, bool animate)
    {
        var pages = _settings.Pages;
        if (pages.Count == 0) return;
        index = Math.Clamp(index, 0, pages.Count - 1);
        var changed = index != _page || _scroller.Content is null;
        if (changed)
        {
            PausePage(true);
            EndTyping();
            if (index != _page)
            {
                IslandUi.ClosePanel();
                EndEdit();
            }
        }
        _page = index;
        if (!_built.TryGetValue(index, out var page)) _built[index] = page = BuildPage(pages[index]);
        if (!ReferenceEquals(_scroller.Content, page.Root))
        {
            _scroller.Content = page.Root;
            _scroller.ScrollToTop();
            (_board, _editLayer) = page.Root.Tag is (IslandBoard board, Canvas layer) ? (board, layer) : (null, null);
            BuildFrames();
        }
        _scroller.MaxHeight = Math.Max(160, _screenHeight * 0.8 / _settings.Scale - 60);
        BuildTabs();
        PausePage(false);
        RefreshPage();
        _host.System.RefreshAsync(page.HasBrightness).Forget("état des commandes de l'île");
        if (page.Search is not null) AppCatalog.EnsureLoadedAsync().Forget("applications installées");
        if (_mode != Mode.Open) return;
        if (animate)
        {
            page.Root.Opacity = 0;
            Animate(page.Root, OpacityProperty, 1, 180, null);
        }
        // Données d'abord : la hauteur visée est tout de suite la bonne.
        if (changed) _host.ContentChanged();
        SetMode(Mode.Open, animate);
    }

    private void BuildTabs()
    {
        _tabs.Children.Clear();
        for (var i = 0; i < _settings.Pages.Count; i++)
        {
            var index = i;
            var page = _settings.Pages[i];
            var current = i == _page;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(IslandUi.Glyph(page.Glyph, 13, current ? "TextBrush" : "SubTextBrush"));
            if (current)
            {
                var name = IslandUi.Label(page.Name, 12.5, weight: FontWeights.SemiBold);
                name.Margin = new Thickness(7, 0, 0, 0);
                name.MaxWidth = 140;
                row.Children.Add(name);
            }
            var tab = IslandUi.Pressable(row, 14, page.Name, () =>
            {
                ShowPage(index, animate: true);
                BeginTyping(); // sans effet si la page n'a pas de recherche
            }, filled: current);
            tab.Height = 28;
            tab.Margin = new Thickness(0, 0, 4, 0);
            _tabs.Children.Add(tab);
            if (current) Dispatcher.BeginInvoke(() => tab.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private BuiltPage BuildPage(IslandPage page)
    {
        var root = new StackPanel { Margin = new Thickness(Side, 2, Side, Side) };
        var cards = new List<ModuleCard>();
        var refreshers = new List<Action>();
        var audioLists = new List<UIElement>();
        SearchBarView? search = null;
        var width = _settings.Width - 2 * Side;

        var board = new IslandBoard(page, width, _settings.WidgetScale);
        var keys = IslandBoard.KeysOf(page.Items);
        for (var i = 0; i < page.Items.Count; i++)
        {
            var (id, key) = (page.Items[i], keys[i]);
            var label = IslandCatalog.Element(id)?.Label ?? id;
            if (id.StartsWith("tile:", StringComparison.Ordinal)) board.AddTile(key, label, ControlTile(id, refreshers));
            else if (id.StartsWith("widget:", StringComparison.Ordinal))
            {
                if (WidgetCard(id["widget:".Length..]) is not { } card) continue;
                cards.Add(card);
                board.AddWidget(key, label, card);
            }
            else
            {
                FrameworkElement AudioList(FrameworkElement list)
                {
                    audioLists.Add(list); // tenue à jour par le gestionnaire tant que la page est ouverte
                    return list;
                }
                FrameworkElement? block = id switch
                {
                    "bar:volume" => VolumeBar(refreshers),
                    "bar:brightness" => BrightnessBar(refreshers),
                    "bar:apps" => AudioList(new IslandAppVolumes(_host)),
                    "outputs" => AudioList(new IslandOutputs(_host)),
                    "search" => search is null ? SearchField(out search) : null,
                    "shortcuts" => ShortcutGrid(width),
                    "timer" => TimerPanel(refreshers),
                    "alerts" => AlertList(refreshers),
                    _ => null
                };
                if (block is not null && id.StartsWith("bar:", StringComparison.Ordinal))
                    block.MouseRightButtonUp += (_, e) =>
                    {
                        e.Handled = true;
                        PickBarStyle(block);
                    };
                if (block is not null) board.AddBlock(key, label, block, id switch { "timer" => 410, "search" => 220, "shortcuts" => 90, _ => 150 });
            }
        }
        if (board.Items.Any())
        {
            var layer = new Canvas { Visibility = Visibility.Collapsed };
            board.Arranged += () => { if (ReferenceEquals(board, _board)) PlaceFrames(); };
            root.Children.Add(new Grid { Width = width, HorizontalAlignment = HorizontalAlignment.Left, Children = { board, layer } });
            root.Tag = (board, layer);
        }
        if (root.Children.Count == 0)
        {
            var empty = IslandUi.Label("Page vide : clique sur le crayon, puis sur Ajouter.", 12.5, sub: true);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 14, 0, 10);
            root.Children.Add(empty);
        }
        return new BuiltPage(root, cards, refreshers, search, page.Items.Contains("bar:brightness"), audioLists);
    }

    private void PausePage(bool paused)
    {
        if (Current is not { } page) return;
        foreach (var card in page.Cards) card.SetAnimationsPaused(paused);
    }

    private void RefreshPage()
    {
        if (Current is not { } page) return;
        foreach (var refresh in page.Refreshers) Guard(refresh, "affichage d'un élément");
    }

    private void OnSystemChanged()
    {
        RefreshIndicators();
        if (_mode == Mode.Open) RefreshPage();
    }

    /// <summary>Oublie les pages construites (réglage, thème ou apparence d'un module changés).</summary>
    public void DropPages()
    {
        foreach (var page in _built.Values) page.Search?.Shutdown();
        _built.Clear();
        _scroller.Content = null;
        (_board, _editLayer) = (null, null);
    }

    /// <summary>La recherche repart d'un champ vide à chaque ouverture.</summary>
    private void ForgetSearchPages()
    {
        foreach (var (index, page) in _built.Where(p => p.Value.Search is not null).ToList())
        {
            page.Search!.Shutdown();
            _built.Remove(index);
        }
    }

    /// <summary>Reconstruit la page montrée si l'île est ouverte (sinon elle le sera à l'ouverture).</summary>
    public void RebuildOpenPage()
    {
        if (_mode != Mode.Open) return;
        Guard(() =>
        {
            ShowPage(_page, animate: false);
            _host.ContentChanged();
        }, "reconstruction de la page");
    }

    // ---------- Boutons ----------

    /// <summary>Grille des raccourcis : le nombre de colonnes suit la largeur donnée à l'élément.</summary>
    private static FrameworkElement TileGrid(IReadOnlyList<FrameworkElement> tiles, double width)
    {
        var grid = new UniformGrid { Columns = IslandBoard.Columns(tiles.Count, width) };
        foreach (var tile in tiles)
        {
            tile.Margin = new Thickness(Gap / 2);
            grid.Children.Add(tile);
        }
        // La demi-marge extérieure est compensée : la grille s'aligne sur les autres éléments de la page.
        var outer = new Grid { Children = { new Grid { Margin = new Thickness(-Gap / 2), Children = { grid } } } };
        outer.SizeChanged += (_, e) => { if (e.WidthChanged) grid.Columns = IslandBoard.Columns(tiles.Count, e.NewSize.Width); };
        return outer;
    }

    private Border Tile(FrameworkElement icon, string label, string tip, Action click, out TextBlock text)
    {
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        text = IslandUi.Label(label, 11, sub: true);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.Margin = new Thickness(4, 5, 4, 0);
        var tile = IslandUi.Pressable(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, text } }, 14, tip, click, filled: true);
        tile.Height = 62;
        return tile;
    }

    private FrameworkElement ControlTile(string id, List<Action> refreshers)
    {
        var item = IslandCatalog.Element(id)!;
        var system = _host.System;
        var glyph = IslandUi.Glyph(item.Glyph, 18);
        var armedUntil = DateTime.MinValue;
        TextBlock label = null!;
        Border tile = null!;
        tile = Tile(glyph, item.Label, item.Label, Press, out label);
        refreshers.Add(Refresh);
        Refresh();
        return tile;

        void Press() => Guard(() =>
        {
            switch (id)
            {
                case "tile:wifi": system.ToggleRadioAsync(wifi: true).Forget("Wi-Fi"); break;
                case "tile:bluetooth": system.ToggleRadioAsync(wifi: false).Forget("Bluetooth"); break;
                case "tile:mute": system.ToggleMute(); break;
                case "tile:mic": system.ToggleMic(); break;
                case "tile:dark": system.ToggleDarkMode(); break;
                case "tile:sleep":
                    // Second appui exigé : un clic de travers ne met pas le PC en veille.
                    if (DateTime.UtcNow > armedUntil) { armedUntil = DateTime.UtcNow.AddSeconds(3); Refresh(); return; }
                    armedUntil = DateTime.MinValue;
                    Collapse();
                    PowerActions.Sleep();
                    break;
                case "tile:lock": Collapse(); PowerActions.Lock(); break;
                case "tile:screenoff": Collapse(); PowerActions.ScreenOff(); break;
                case "tile:capture": Collapse(); PowerActions.Open("ms-screenclip:"); break;
                case "tile:taskmgr": Collapse(); PowerActions.Open("taskmgr.exe"); break;
                case "tile:desktop": Collapse(); PowerActions.Open("explorer.exe", "shell:::{3080F90D-D7AD-11D9-BD98-0000947B0257}"); break;
                case "tile:winsettings": Collapse(); PowerActions.Open("ms-settings:"); break;
                case "tile:console": Collapse(); _host.ToggleConsole(); break;
                case "tile:oxyn": Collapse(); _host.OpenSettings(""); break;
            }
        }, "bouton " + id);

        void Refresh()
        {
            bool? on = id switch
            {
                "tile:wifi" => system.WifiOn,
                "tile:bluetooth" => system.BluetoothOn,
                "tile:mute" => system.Volume is null ? null : !system.Muted,
                "tile:mic" => system.MicMuted is { } muted ? !muted : null,
                "tile:dark" => system.DarkMode,
                _ => null
            };
            var isSwitch = id is "tile:wifi" or "tile:bluetooth" or "tile:mute" or "tile:mic" or "tile:dark";
            var armed = DateTime.UtcNow < armedUntil;
            glyph.SetResourceReference(TextBlock.ForegroundProperty, on == true || armed ? "AccentBrush" : "TextBrush");
            glyph.Opacity = isSwitch && on != true ? 0.5 : 1;
            label.Text = armed ? "Confirmer ?" : item.Label;
            if (id == "tile:mute") glyph.Text = system.Muted ? "\uE74F" : "\uE767";
            if (id == "tile:mic") glyph.Text = system.MicMuted == true ? "\uF781" : "\uE720";
            tile.ToolTip = !isSwitch ? item.Label : $"{item.Label} : {(on switch { true => "activé", false => "coupé", _ => "non disponible" })}";
        }
    }

    private FrameworkElement? ShortcutGrid(double width)
    {
        var tiles = new List<FrameworkElement>();
        foreach (var item in _host.Shortcuts)
        {
            var shortcut = item;
            FrameworkElement icon;
            try { icon = ShortcutIcons.Create(item, 26) ?? IslandUi.Glyph("\uECAA", 20); }
            catch (Exception ex)
            {
                Log.WarnOnce("island:shortcut-icon", $"Île : icône de « {item.Name} » illisible", ex);
                icon = IslandUi.Glyph("\uECAA", 20);
            }
            tiles.Add(Tile(icon, item.Name, item.Name, () => { Collapse(); _host.Launch(shortcut); }, out _));
        }
        if (tiles.Count > 0) return TileGrid(tiles, width);
        var none = IslandUi.Label("Aucun raccourci dans la barre de raccourcis.", 12, sub: true);
        none.HorizontalAlignment = HorizontalAlignment.Center;
        return none;
    }

    // ---------- Réglettes ----------

    private void PickBarStyle(UIElement target) => IslandUi.PickBarStyle(target, _settings.BarStyle, style => _settings.BarStyle = style);

    private FrameworkElement VolumeBar(List<Action> refreshers)
    {
        var system = _host.System;
        var symbol = IslandUi.Glyph("\uE767", 16);
        return Bar(symbol, "Couper ou rétablir le son", system.ToggleMute, v => system.SetVolume(v),
            () => system.Volume, () => symbol.Text = IslandUi.VolumeGlyph(system.Volume ?? 0, system.Muted), refreshers, style: _settings.BarStyle);
    }

    private FrameworkElement BrightnessBar(List<Action> refreshers)
    {
        var system = _host.System;
        return Bar(IslandUi.Glyph("\uE706", 16), "Luminosité au maximum", () => system.SetBrightness(100), system.SetBrightness, () => system.Brightness, () => { }, refreshers, style: _settings.BarStyle);
    }

    /// <summary>Icône, réglette et pourcentage ; grisée tant que la valeur est inconnue (écran qui ne se laisse pas régler).</summary>
    internal static FrameworkElement Bar(FrameworkElement symbol, string tip, Action press, Action<int> set, Func<int?> read, Action showIcon, List<Action> refreshers, string? name = null, string style = "Horizontal")
    {
        var button = IslandUi.Pressable(symbol, 10, tip, press);
        button.Width = button.Height = 32;
        var slider = new VolumeControl { Shape = style, Height = 28, VerticalAlignment = VerticalAlignment.Center };
        slider.SetResourceReference(VolumeControl.StartColorProperty, "GaugeStartColor");
        slider.SetResourceReference(VolumeControl.EndColorProperty, "GaugeEndColor");
        slider.UserValueChanged += (_, _) => set((int)Math.Round(slider.Value));
        var value = IslandUi.Label("", 12.5, weight: FontWeights.SemiBold);
        value.Width = 46;
        value.TextAlignment = TextAlignment.Right;
        var row = new DockPanel { Margin = new Thickness(6, 4, 14, 4) };
        DockPanel.SetDock(button, Dock.Left);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(value);
        row.Children.Add(slider);
        var card = new Border { CornerRadius = new CornerRadius(14), Child = row };
        card.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
        refreshers.Add(Refresh);
        Refresh();
        return card;

        void Refresh()
        {
            var level = read();
            row.IsEnabled = level is not null;
            row.Opacity = level is null ? 0.4 : 1;
            showIcon();
            value.Text = level is null ? "—" : $"{level} %";
            if (level is { } v && !slider.IsMouseCaptured) slider.Value = v;
            card.ToolTip = level is null ? "Non disponible sur ce PC" : (name is null ? "" : name + "\n") + "Clic droit : style des barres";
        }
    }

    // ---------- Widgets ----------

    private ModuleCard? WidgetCard(string id)
    {
        if (_host.BuildCard(id) is not { } card) return null;
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _host.CardClicked(card, WidgetWindow.FindItemAt(card, e.GetPosition(card), card.DataContext));
        };
        return card;
    }

    // ---------- Recherche ----------

    private FrameworkElement SearchField(out SearchBarView view)
    {
        var search = view = new SearchBarView(_host.Config.SearchBar, 42, favorites: false, listAbove: false, () => IsActive) { SearchApps = _settings.SearchApps, MaxRows = 8 };
        search.CloseRequested += () => Dispatcher.BeginInvoke(() => { _pinned = false; Collapse(); });
        search.PreviewMouseLeftButtonDown += (_, _) => { if (!_typing) BeginTyping(); };
        var card = new Border { CornerRadius = new CornerRadius(21), Child = search };
        card.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
        return card;
    }

    // ---------- Minuteur et alertes ----------

    private FrameworkElement TimerPanel(List<Action> refreshers)
    {
        var text = IslandUi.Label("", 22, weight: FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        var pauseGlyph = IslandUi.Glyph("\uE769", 14);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Add(UIElement child, string tip, double wide, Action click)
        {
            var button = IslandUi.Pressable(child, 10, tip, () => { click(); Refresh(); RefreshIndicators(); }, filled: true);
            (button.Width, button.Height, button.Margin) = (wide, 32, new Thickness(6, 0, 0, 0));
            actions.Children.Add(button);
        }
        var presets = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var minutes in new[] { 1, 5, 10, 15, 30, 60 })
        {
            var label = IslandUi.Label($"{minutes} min", 12);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var button = IslandUi.Pressable(label, 10, $"Minuteur de {minutes} min", () =>
            {
                _countdown.Start(TimeSpan.FromMinutes(minutes));
                Refresh();
                RefreshIndicators();
            }, filled: true);
            (button.Width, button.Height, button.Margin) = (54, 32, new Thickness(6, 0, 0, 0));
            presets.Children.Add(button);
        }
        Add(IslandUi.Label("+1 min", 12), "Ajouter une minute", 58, () => _countdown.Add(TimeSpan.FromMinutes(1)));
        ((Border)actions.Children[0]).Padding = new Thickness(9, 0, 0, 0);
        Add(pauseGlyph, "Pause ou reprise", 36, _countdown.TogglePause);
        Add(IslandUi.Glyph("\uE71A", 14), "Arrêter", 36, _countdown.Stop);

        var icon = IslandUi.Glyph("\uE916", 16);
        icon.Margin = new Thickness(6, 0, 10, 0);
        var row = new DockPanel { Margin = new Thickness(8), MinHeight = 34, LastChildFill = false };
        DockPanel.SetDock(actions, Dock.Right);
        DockPanel.SetDock(presets, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(text);
        row.Children.Add(actions);
        row.Children.Add(presets);
        var card = new Border { CornerRadius = new CornerRadius(14), Child = row };
        card.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
        refreshers.Add(Refresh);
        Refresh();
        return card;

        void Refresh()
        {
            var active = _countdown.Active;
            text.Text = active ? _countdown.Text : "";
            actions.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            presets.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            pauseGlyph.Text = _countdown.Running ? "\uE769" : "\uE768";
        }
    }

    private FrameworkElement AlertList(List<Action> refreshers)
    {
        var list = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
        var card = new Border { CornerRadius = new CornerRadius(14), Child = list };
        card.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
        Alert? shown = null;
        Fill();
        refreshers.Add(() => { if (!ReferenceEquals(shown, _host.RecentAlerts.FirstOrDefault())) Fill(); });
        return card;

        void Fill()
        {
            list.Children.Clear();
            shown = _host.RecentAlerts.FirstOrDefault();
            if (shown is null) list.Children.Add(IslandUi.Label("Aucune alerte depuis le démarrage.", 12, sub: true));
            foreach (var alert in _host.RecentAlerts)
            {
                var title = IslandUi.Label(alert.Title, 12.5, weight: FontWeights.SemiBold);
                var message = IslandUi.Label(alert.Message, 11.5, sub: true);
                list.Children.Add(new StackPanel { Margin = new Thickness(0, 3, 0, 3), Children = { title, message } });
            }
        }
    }

    // ---------- Activités ----------

    private string _activityKey = "";

    /// <summary>
    /// Agrandit un instant l'île repliée : icône (ou pochette), titre, détail et jauge facultative. Ignoré si l'île est ouverte ou masquée ; une
    /// activité de même <paramref name="key"/> est mise à jour sur place (volume maintenu enfoncé).
    /// </summary>
    public void ShowActivity(string key, string glyph, string title, string? detail, int? percent, double? seconds = null)
    {
        if (_closed || !IsVisible || _mode == Mode.Open) return;
        Guard(() =>
        {
            var again = _mode == Mode.Activity && _activityKey == key;
            _activityKey = key;
            _activityHost.Children.Clear();
            var row = new DockPanel { Margin = new Thickness(16, 7, 18, 7), MinWidth = 200, MaxWidth = 420, MinHeight = Math.Max(22, _settings.Height - 10) };
            FrameworkElement icon;
            if (key == "track")
            {
                var cover = new IslandCover(_host, 32);
                cover.Refresh();
                icon = cover;
            }
            else icon = IslandUi.Glyph(glyph, 16);
            icon.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(icon);
            if (percent is { } value)
            {
                var number = IslandUi.Label(title, 12.5, weight: FontWeights.SemiBold);
                number.MinWidth = 44;
                number.TextAlignment = TextAlignment.Right;
                DockPanel.SetDock(number, Dock.Right);
                row.Children.Add(number);
                const double track = 150;
                var fill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Width = track * Math.Clamp(value, 0, 100) / 100, HorizontalAlignment = HorizontalAlignment.Left };
                fill.SetResourceReference(Border.BackgroundProperty, "GaugeGradientBrush");
                var rail = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Width = track, VerticalAlignment = VerticalAlignment.Center, Child = fill };
                rail.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
                row.Children.Add(rail);
            }
            else
            {
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { IslandUi.Label(title, 12.5, weight: FontWeights.SemiBold) } };
                if (!string.IsNullOrWhiteSpace(detail)) texts.Children.Add(IslandUi.Label(detail, 11.5, sub: true));
                row.Children.Add(texts);
            }
            _activityHost.Children.Add(row);
            SetMode(Mode.Activity, animate: !again);
            _activityTimer.Stop();
            _activityTimer.Interval = TimeSpan.FromSeconds(seconds ?? _settings.ActivitySeconds);
            _activityTimer.Start();
        }, "activité");
    }

    private void EndActivity()
    {
        _activityTimer.Stop();
        if (_mode != Mode.Activity) return;
        _outsideSince = null;
        SetMode(Mode.Collapsed, animate: true);
    }
}
