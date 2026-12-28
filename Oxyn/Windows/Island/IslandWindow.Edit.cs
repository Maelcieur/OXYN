using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Oxyn.Services;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

// Modification d'une page à la souris : chaque élément se déplace, se redimensionne et se retire directement dans l'île.
internal sealed partial class IslandWindow
{
    private const double SnapDistance = 6;

    private bool _editing;
    private Canvas? _editLayer;
    private IslandBoard? _board;
    private readonly Dictionary<string, Border> _frames = new();
    private readonly WrapPanel _editBar = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(Side, 0, Side, 2) };
    private TextBlock _pencil = null!;

    /// <summary>État de la page avant la modification, pour « Annuler ».</summary>
    private (IslandPage Page, List<string> Items, Dictionary<string, IslandPlace>? Places, double Width)? _editStart;

    private string? _dragKey;
    private bool _dragResize, _dragMoved;
    private Point _dragFrom;
    private Rect _dragRect;

    /// <summary>Page modifiée dans l'île : la liste des Paramètres se remet à jour.</summary>
    public event Action? PageEdited;

    private void BuildEditBar()
    {
        Button("Ajouter", "Ajouter ou retirer des éléments de cette page", OpenAddMenu);
        Button("Icônes", "Choisir les petites icônes avec valeurs, île dépliée ou repliée", OpenIndicatorMenu);
        Border bars = null!;
        bars = Button("Barres", "Choisir le style des barres (volume, luminosité, applications)", () => PickBarStyle(bars));
        Button("Ranger", "Remettre le rangement automatique", () =>
        {
            if (_settings.Pages.ElementAtOrDefault(_page) is not { } page) return;
            page.Places = null;
            _board?.InvalidateMeasure();
            EditSaved();
        });
        Border icon = null!, delete = null!;
        icon = Small("\uE790", "Changer l'icône de la page", () =>
        {
            if (_settings.Pages.ElementAtOrDefault(_page) is not { } page) return;
            IslandUi.PickIcon(icon, page.Glyph, chosen =>
            {
                page.Glyph = chosen.Glyph;
                BuildTabs();
                EditSaved();
            });
        });
        // Second appui exigé dans les 3 secondes : la page et sa disposition seraient perdues.
        var armedUntil = DateTime.MinValue;
        delete = Small("\uE74D", "Supprimer cette page (deux clics)", () =>
        {
            if (_settings.Pages.Count < 2) return;
            var glyph = (TextBlock)delete.Child;
            if (DateTime.UtcNow > armedUntil)
            {
                armedUntil = DateTime.UtcNow.AddSeconds(3);
                glyph.Foreground = Brushes.OrangeRed;
                Task.Delay(3000).ContinueWith(_ => Dispatcher.BeginInvoke(() => glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush")));
                return;
            }
            armedUntil = DateTime.MinValue;
            DeletePage();
        });
        Button("Annuler", "Revenir à la page d'avant", CancelEdit);
        Button("Terminer", "Garder cette disposition", EndEdit);

        Border Small(string glyph, string tip, Action click)
        {
            var symbol = IslandUi.Glyph(glyph, 12);
            symbol.HorizontalAlignment = HorizontalAlignment.Center;
            var button = IslandUi.Pressable(symbol, 10, tip, () => Guard(click, "modification de la page"), filled: true);
            (button.Width, button.Height, button.Margin) = (32, 28, new Thickness(0, 0, 6, 6));
            _editBar.Children.Add(button);
            return button;
        }

        Border Button(string text, string tip, Action click)
        {
            var label = IslandUi.Label(text, 12);
            label.Margin = new Thickness(12, 0, 12, 0);
            var button = IslandUi.Pressable(label, 10, tip, () => Guard(click, "modification de la page"), filled: true);
            button.Height = 28;
            button.Margin = new Thickness(0, 0, 6, 6);
            _editBar.Children.Add(button);
            return button;
        }
    }

    /// <summary>Ouvre une page prête à être modifiée à la souris (crayon de l'île ou Paramètres).</summary>
    public void EditPage(int index)
    {
        if (_closed || _suspended) return;
        Open(focusSearch: false);
        if (_mode != Mode.Open) return;
        EndTyping();
        if (index != _page) ShowPage(index, animate: false);
        BeginEdit();
    }

    private void BeginEdit()
    {
        if (_editing || _settings.Pages.ElementAtOrDefault(_page) is not { } page) return;
        EndTyping();
        _editing = true;
        _editStart = (page, page.Items.ToList(), page.Places?.ToDictionary(p => p.Key, p => p.Value), page.PlacesWidth);
        _editBar.Visibility = Visibility.Visible;
        _pencil.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        BuildFrames();
    }

    private void EndEdit()
    {
        if (!_editing) return;
        IslandUi.ClosePanel();
        _editing = false;
        _editStart = null;
        _newPage = null;
        _dragKey = null;
        _outsideSince = null;
        _editBar.Visibility = Visibility.Collapsed;
        _pencil.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        BuildFrames();
    }

    // ---------- Pages ----------

    private IslandPage? _newPage;

    /// <summary>Nouvelle page à l'icône choisie, ouverte et prête à recevoir ses éléments.</summary>
    private void AddPage(IslandCatalog.PageIcon icon)
    {
        EndEdit();
        var page = new IslandPage { Name = icon.Name, Glyph = icon.Glyph };
        _settings.Pages.Add(page);
        ShowPage(_settings.Pages.Count - 1, animate: true);
        BeginEdit();
        _newPage = page;
        EditSaved();
    }

    private void DeletePage()
    {
        if (_settings.Pages.Count < 2 || _page >= _settings.Pages.Count) return;
        EndEdit();
        PausePage(true);
        _settings.Pages.RemoveAt(_page);
        DropPages(); // pages gardées par numéro : elles ont changé de place
        ShowPage(Math.Max(0, _page - 1), animate: true);
        _settings.PagesChanged();
        PageEdited?.Invoke();
    }

    private void CancelEdit()
    {
        if (_newPage is { } added && _settings.Pages.ElementAtOrDefault(_page) == added)
        {
            DeletePage(); // page tout juste créée : l'annuler la retire
            return;
        }
        if (_editStart is { } start) (start.Page.Items, start.Page.Places, start.Page.PlacesWidth) = (start.Items, start.Places, start.Width);
        EndEdit();
        _settings.PagesChanged();
        PageEdited?.Invoke();
    }

    /// <summary>Places enregistrées sans reconstruire la page.</summary>
    private void EditSaved()
    {
        _settings.PlacesChanged();
        PageEdited?.Invoke();
    }

    // ---------- Cadres ----------

    /// <summary>Un cadre par élément, au-dessus de la page : il reçoit la souris à la place du contenu.</summary>
    private void BuildFrames()
    {
        _frames.Clear();
        if (_editLayer is not { } layer || _board is not { } board) return;
        layer.Children.Clear();
        layer.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
        board.IsHitTestVisible = !_editing;
        if (!_editing) return;
        foreach (var (key, label, _) in board.Items)
        {
            var frame = Frame(key, label, _settings.Pages.ElementAtOrDefault(_page) is { } page ? WidgetOf(page, key) : null);
            _frames[key] = frame;
            layer.Children.Add(frame);
        }
        PlaceFrames();
    }

    private void PlaceFrames()
    {
        if (!_editing || _board is not { } board) return;
        foreach (var (key, _, rect) in board.Items)
        {
            if (!_frames.TryGetValue(key, out var frame)) continue;
            (frame.Width, frame.Height) = (Math.Max(1, rect.Width), Math.Max(1, rect.Height));
            Canvas.SetLeft(frame, rect.X);
            Canvas.SetTop(frame, rect.Y);
        }
    }

    /// <summary>Module d'un élément de la page (null si ce n'est pas un widget).</summary>
    private static string? WidgetOf(IslandPage page, string key)
        => IslandBoard.KeysOf(page.Items).IndexOf(key) is >= 0 and var i && page.Items[i].StartsWith("widget:", StringComparison.Ordinal) ? page.Items[i]["widget:".Length..] : null;

    private Border Frame(string key, string label, string? widget)
    {
        var grip = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8, 0, 9, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = Cursors.SizeNWSE, ToolTip = "Glisser pour changer la taille"
        };
        grip.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        var cross = IslandUi.Glyph("\uE711", 9);
        cross.HorizontalAlignment = HorizontalAlignment.Center;
        var remove = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Child = cross, Margin = new Thickness(0, 2, 2, 0), Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3B, 0x45)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, ToolTip = $"Retirer « {label} »"
        };
        cross.Foreground = Brushes.White;
        remove.MouseLeftButtonDown += (_, e) => e.Handled = true;
        remove.MouseLeftButtonUp += (_, e) => { e.Handled = true; Guard(() => RemoveItem(key), "retrait d'un élément"); };

        var parts = new Grid { Children = { grip, remove } };
        if (widget is not null)
        {
            var brush = IslandUi.Glyph("\uE790", 10);
            brush.HorizontalAlignment = HorizontalAlignment.Center;
            brush.Foreground = Brushes.White;
            var style = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Child = brush, Margin = new Thickness(0, 2, 24, 0), Background = remove.Background,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand, ToolTip = $"Personnaliser « {label} » dans l'île"
            };
            style.MouseLeftButtonDown += (_, e) => e.Handled = true;
            style.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                EndEdit();
                Collapse();
                _host.OpenSettings("ile:" + widget);
            };
            parts.Children.Add(style);
        }

        var frame = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            Cursor = Cursors.SizeAll, Child = parts
        };
        frame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        frame.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            StartDrag(key, resize: grip.IsMouseOver, e.GetPosition(_board));
            frame.CaptureMouse();
        };
        frame.MouseMove += (_, e) => { if (_dragKey == key) Guard(() => Drag(e.GetPosition(_board)), "déplacement d'un élément"); };
        frame.MouseLeftButtonUp += (_, e) => { e.Handled = true; frame.ReleaseMouseCapture(); };
        frame.LostMouseCapture += (_, _) => Guard(EndDrag, "déplacement d'un élément");
        return frame;
    }

    // ---------- Glisser ----------

    private void StartDrag(string key, bool resize, Point at)
    {
        if (_board is not { } board) return;
        (_dragKey, _dragResize, _dragMoved, _dragFrom, _dragRect) = (key, resize, false, at, board.RectOf(key));
    }

    private void Drag(Point at)
    {
        if (_board is not { } board || _dragKey is not { } key) return;
        var delta = at - _dragFrom;
        if (!_dragMoved)
        {
            if (Math.Abs(delta.X) < 3 && Math.Abs(delta.Y) < 3) return;
            _dragMoved = true;
            board.Freeze();
        }
        var others = board.Items.Where(i => i.Key != key).Select(i => i.Rect).ToList();
        var free = (Keyboard.Modifiers & ModifierKeys.Alt) != 0; // Alt : sans aimantation
        ClearGuides();
        if (_dragResize)
        {
            board.Resize(key, _dragRect, delta.X, delta.Y, right =>
            {
                if (free) return right;
                var target = others.SelectMany(r => new[] { r.Right, r.Left - IslandBoard.Gap }).Append(board.Width).OrderBy(x => Math.Abs(x - right)).First();
                return Math.Abs(target - right) <= SnapDistance ? target : right;
            });
            return;
        }

        var moving = Rect.Offset(_dragRect, delta);
        var bottom = others.Count == 0 ? 0 : others.Max(r => r.Bottom);
        if (!free)
        {
            // Bords et centres des voisins, et la même distance entre éléments que le rangement automatique.
            var targets = others.Concat(others.Select(r => Rect.Inflate(r, IslandBoard.Gap, IslandBoard.Gap)));
            var snapped = LayoutSnapper.Snap(moving, targets, new Rect(0, 0, board.Width, Math.Max(bottom, _dragRect.Bottom)),
                new SnapOptions(IslandBoard.Gap, SnapToGrid: false, SnapToGuides: true, SnapDistance));
            moving = snapped.Rect;
            foreach (var guide in snapped.Guides) DrawGuide(guide);
        }
        board.Move(key, moving.X, Math.Min(moving.Y, bottom + 80));
    }

    private void EndDrag()
    {
        var moved = _dragMoved && _dragKey is not null;
        (_dragKey, _dragMoved) = (null, false);
        ClearGuides();
        if (moved) EditSaved();
    }

    private void DrawGuide(SnapGuide guide)
    {
        var line = guide.Vertical
            ? new Line { X1 = guide.Position, X2 = guide.Position, Y1 = guide.From, Y2 = guide.To }
            : new Line { Y1 = guide.Position, Y2 = guide.Position, X1 = guide.From, X2 = guide.To };
        line.StrokeThickness = 1;
        line.IsHitTestVisible = false;
        line.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        _editLayer?.Children.Add(line);
    }

    private void ClearGuides()
    {
        if (_editLayer is not { } layer) return;
        foreach (var line in layer.Children.OfType<Line>().ToList()) layer.Children.Remove(line);
    }

    // ---------- Ajouter, retirer ----------

    private void RemoveItem(string key)
    {
        if (_settings.Pages.ElementAtOrDefault(_page) is not { } page) return;
        page.RemoveAt(IslandBoard.KeysOf(page.Items).IndexOf(key));
        _settings.PagesChanged();
        PageEdited?.Invoke();
    }

    /// <summary>Panneau de tous les éléments : un clic ajoute ou retire, le panneau reste ouvert.</summary>
    private void OpenAddMenu()
    {
        if (_settings.Pages.ElementAtOrDefault(_page) is not { } page) return;
        IslandUi.PickItems(_editBar, () => new (string, IEnumerable<IslandItem>)[]
        {
            ("Widgets", IslandCatalog.Widgets), ("Boutons", IslandCatalog.Tiles), ("Réglettes et outils", IslandCatalog.Tools)
        }, page.Items.Contains, item => Guard(() =>
        {
            var index = page.Items.IndexOf(item.Id);
            if (index >= 0) page.RemoveAt(index); else page.Items.Add(item.Id);
            _settings.PagesChanged();
            PageEdited?.Invoke();
        }, "ajout d'un élément"));
    }

    /// <summary>Petites icônes avec valeurs : île dépliée (sous les onglets) ou côtés de l'île repliée.</summary>
    private void OpenIndicatorMenu()
    {
        var zones = new[] { ("Dépliée", _settings.Status), ("Gauche", _settings.Left), ("Milieu", _settings.Center), ("Droite", _settings.Right) };
        var zone = zones[0].Item2;
        IslandUi.PickItems(_editBar, () =>
        {
            var sensors = _host.Sensors.Values.Where(r => r.Id != BuilderSources.GpuFps).OrderBy(r => r.Group).ThenBy(r => r.Name).GroupBy(r => r.Group)
                .Select(g => ($"Capteurs · {g.Key}", g.Select(r => new IslandItem(IslandCatalog.SensorPrefix + r.Id, $"{r.Name} ({r.Unit})", "\uE9D9"))));
            return new[] { ("Icônes et valeurs", (IEnumerable<IslandItem>)IslandCatalog.Indicators) }.Concat(sensors);
        }, id => zone.Contains(id), item => Guard(() =>
        {
            if (!zone.Remove(item.Id)) zone.Add(item.Id);
            if (ReferenceEquals(zone, _settings.Status) && zone.Contains(item.Id)) _settings.ShowStatus = true; // ajoutée : elle doit se voir
            _settings.IndicatorsChanged();
            IndicatorsEdited?.Invoke();
        }, "ajout d'une icône"), zones.Select(z => z.Item1).ToList(), index => zone = zones[index].Item2,
            ("Afficher la rangée d'icônes dans l'île dépliée", () => _settings.ShowStatus, () => Guard(() =>
            {
                _settings.ShowStatus = !_settings.ShowStatus;
                IndicatorsEdited?.Invoke();
            }, "rangée d'icônes")));
    }

    /// <summary>Icônes choisies dans l'île : les listes des Paramètres se remettent à jour.</summary>
    public event Action? IndicatorsEdited;
}
