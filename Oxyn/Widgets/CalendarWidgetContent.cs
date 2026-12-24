using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Services;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>Ce que représente un élément cliquable du calendrier (porté par son DataContext : voir <see cref="CalendarWidgetContent.HandleClick"/>).</summary>
public enum CalendarTargetKind { Day, Event, Previous, Next, Today, Add, Delete }

/// <summary>Cible d'un clic : un jour (ajout), un rendez-vous de la liste (modification) ou une flèche de navigation.</summary>
public sealed record CalendarTarget(CalendarTargetKind Kind, DateTime Date, string? EventId = null);

/// <summary>
/// Module Calendrier : un vrai agenda. Grille du mois (premier jour de la semaine réglable, numéros de semaine ISO, jours fériés français),
/// pastilles de couleur sur les jours qui ont un événement, flèches de navigation et retour à aujourd'hui, puis la liste des prochains
/// rendez-vous. Un clic sur un jour ou un rendez-vous ouvre l'éditeur (<see cref="AgendaEditorWindow"/>) ; le clic arrive par
/// WidgetManager.RunClickAction, qui passe le DataContext de l'élément cliqué à <see cref="HandleClick"/> (le glisser du module reste possible
/// partout). Éléments déplaçables : « month », « nav », « weekdays », « grid », « upcoming » ; textes « month », « weekday », « day »,
/// « weeknum », « event », « eventTime ». Sur la Switch, le doigt passe par <see cref="HandleTouch"/> : toucher un jour montre ses rendez-vous
/// sous la grille, avec de quoi en ajouter, en modifier ou en supprimer (saisie au clavier de la Switch : <see cref="EntryRequested"/>).
/// </summary>
public sealed class CalendarWidgetContent : UserControl, ITickingWidget
{
    private static readonly Brush HoverBrush = Frozen(Color.FromArgb(0x30, 0x5B, 0x8D, 0xEF));
    private static readonly Brush HolidayBrush = WidgetUi.Brush("#FFE8A04C", Color.FromRgb(0xE8, 0xA0, 0x4C));
    private const double CellHeight = 28, WeekColumn = 24, MarkSize = 26, SideWidth = 190, SideGap = 14;

    private readonly AgendaService _agenda;
    private readonly TextBlock _title;
    private readonly Ellipse _todayMark = new() { Width = 8, Height = 8, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _weekdays = new() { Margin = new Thickness(0, 6, 0, 4) };
    private readonly Grid _days = new();
    private readonly StackPanel _upcoming = new();
    private readonly StackPanel _monthPart = new();
    private readonly ColumnDefinition _monthColumn = new();
    private readonly Border _sideLine = new() { Width = 1, Opacity = 0.15, HorizontalAlignment = HorizontalAlignment.Left };
    private CalendarOptions _options;
    private DateTime _month, _today = DateTime.MinValue, _lastNow = DateTime.Now;
    private bool _followToday = true, _structureNotified;
    private string _upcomingKey = "";
    private int _lastMinute = -1;
    // Écran tactile (Switch) : jour choisi au doigt, et rendez-vous dont la suppression attend un second appui.
    private DateTime? _touchDay;
    private string? _confirmDelete;

    /// <summary>Saisie demandée depuis l'écran tactile : jour, et rendez-vous à modifier (null : ajout).</summary>
    public event Action<DateTime, AgendaEvent?>? EntryRequested;

    public CalendarWidgetContent() : this(new ExtraWidgetSettings(), new AgendaService()) { }

    public CalendarWidgetContent(ExtraWidgetSettings settings, AgendaService agenda)
    {
        _agenda = agenda;
        _options = CalendarOptions.From(settings);
        Background = Brushes.Transparent;
        _month = new DateTime(_lastNow.Year, _lastNow.Month, 1);

        _title = WidgetUi.Text("month", 15, weight: FontWeights.SemiBold);
        _title.VerticalAlignment = VerticalAlignment.Center;
        Movable.SetKey(_title, "month");
        var nav = BuildNav();
        var header = new Grid { Children = { _title } };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(nav, 1);
        header.Children.Add(nav);

        Movable.SetKey(_weekdays, "weekdays");
        Movable.SetKey(_days, "grid");
        ElementUses.SetFamilies(_days, Oxyn.Services.Styling.ElementFamily.Accent); // le jour courant est peint avec le dégradé d'accent
        Movable.SetKey(_upcoming, "upcoming");
        foreach (var part in new FrameworkElement[] { header, _weekdays, _days }) _monthPart.Children.Add(part);
        _sideLine.SetResourceReference(Border.BackgroundProperty, "TextBrush");
        // Une seule grille pour les deux dispositions : rendez-vous sous le mois, ou dans une colonne à droite.
        var root = new Grid { Children = { _monthPart, _sideLine, _upcoming } };
        root.ColumnDefinitions.Add(_monthColumn);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = root;

        WeakChange.Attach(agenda, this);
        Tick(_lastNow);
    }

    private static double BaseWidth(CalendarOptions o) => o.WeekNumbers ? 280 : 250;

    /// <summary>Place de la liste (sous le mois ou à droite) et largeur du module ; la colonne disparaît quand il n'y a rien à lister.</summary>
    private void ArrangeParts()
    {
        var listed = _upcoming.Visibility == Visibility.Visible;
        var side = _options.Side && listed;
        // Largeur imposée : un long titre se coupe ou passe à la ligne au lieu d'élargir la colonne.
        _monthColumn.Width = new GridLength(BaseWidth(_options));
        Width = BaseWidth(_options) + (side ? SideGap * 2 + 1 + SideWidth : 0);
        Grid.SetRow(_upcoming, _options.Side ? 0 : 1);
        Grid.SetColumn(_upcoming, _options.Side ? 1 : 0);
        Grid.SetColumn(_sideLine, 1);
        _sideLine.Margin = new Thickness(SideGap, 2, 0, 2);
        _sideLine.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        _upcoming.Margin = _options.Side ? new Thickness(SideGap * 2 + 1, 2, 0, 0) : new Thickness(0, 8, 0, 0);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Reprend les réglages (premier jour, semaines, fériés, pastilles, liste) et redessine.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        var options = CalendarOptions.From(settings);
        if (options == _options) return;
        _options = options;
        RebuildAll();
    }

    /// <summary>Affiche le mois qui contient <paramref name="month"/>.</summary>
    public void ShowMonth(DateTime month)
    {
        _month = new DateTime(month.Year, month.Month, 1);
        _followToday = _month.Year == _today.Year && _month.Month == _today.Month;
        RebuildAll();
    }

    /// <summary>Mois précédent (-1) ou suivant (+1).</summary>
    public void Navigate(int months) => ShowMonth(_month.AddMonths(months));

    public void GoToToday() => ShowMonth(_today == DateTime.MinValue ? DateTime.Today : _today);

    public void Tick(DateTime now)
    {
        _lastNow = now;
        if (now.Date != _today)
        {
            var follow = _followToday;
            _today = now.Date;
            if (follow) _month = new DateTime(now.Year, now.Month, 1);
            _followToday = _month.Year == now.Year && _month.Month == now.Month;
            RebuildAll();
            return;
        }
        // Un rendez-vous qui se termine sort de la liste : vérifié à chaque minute, la liste n'est refaite que si elle change.
        if (now.Minute == _lastMinute || _options.Upcoming <= 0) return;
        _lastMinute = now.Minute;
        if (UpcomingKey(_agenda.Upcoming(now, _options.Upcoming)) != _upcomingKey)
        {
            BuildUpcoming();
            NotifyElementsChanged();
        }
    }

    /// <summary>Le contenu de l'agenda a changé : pastilles et liste sont refaites.</summary>
    internal void OnAgendaChanged()
    {
        BuildGrid();
        BuildUpcoming();
        NotifyElementsChanged();
    }

    /// <summary>
    /// Clic reçu du gestionnaire de modules, avec ce qu'il y avait sous la souris (DataContext de l'élément). Une flèche change de mois ;
    /// un jour ouvre l'ajout d'un événement ; un rendez-vous de la liste ouvre sa modification. Faux si le clic ne concerne rien du calendrier.
    /// </summary>
    public bool HandleClick(object? clicked)
    {
        if (clicked is not CalendarTarget target) return false;
        switch (target.Kind)
        {
            case CalendarTargetKind.Previous: Navigate(-1); break;
            case CalendarTargetKind.Next: Navigate(1); break;
            case CalendarTargetKind.Today: GoToToday(); break;
            default: AgendaEditorWindow.Open(_agenda, target.Date, target.EventId); break;
        }
        return true;
    }

    /// <summary>
    /// Toucher reçu de l'écran de la Switch. Contrairement au clic du bureau, rien ne s'ouvre sur le PC : un jour touché affiche ses
    /// rendez-vous sous la grille ; ajouter ou modifier demande une saisie sur la Switch ; supprimer exige un second appui.
    /// </summary>
    public void HandleTouch(CalendarTarget target)
    {
        var confirming = _confirmDelete;
        _confirmDelete = null;
        switch (target.Kind)
        {
            case CalendarTargetKind.Previous: _touchDay = null; Navigate(-1); break;
            case CalendarTargetKind.Next: _touchDay = null; Navigate(1); break;
            case CalendarTargetKind.Today: _touchDay = null; GoToToday(); break;
            case CalendarTargetKind.Day:
                _touchDay = _touchDay == target.Date ? null : target.Date;
                if (target.Date.Month != _month.Month) ShowMonth(target.Date);
                else OnAgendaChanged();
                break;
            case CalendarTargetKind.Add:
                EntryRequested?.Invoke(target.Date, null);
                break;
            case CalendarTargetKind.Event:
                if (_agenda.Events.FirstOrDefault(e => e.Id == target.EventId) is { IsReadOnly: false } edited) EntryRequested?.Invoke(edited.FirstDay, edited);
                break;
            case CalendarTargetKind.Delete:
                if (target.EventId is not { } id) break;
                if (confirming == id) _agenda.Remove(id); // Changed redessine le module
                else
                {
                    _confirmDelete = id;
                    OnAgendaChanged();
                }
                break;
        }
    }

    /// <summary>Élément cliquable sous le doigt, ou le plus proche à moins de <paramref name="tolerance"/> (les flèches sont petites pour un doigt).</summary>
    public CalendarTarget? TargetNear(Point point, double tolerance)
    {
        CalendarTarget? best = null;
        var bestDistance = tolerance;
        void Visit(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Border { IsVisible: true, DataContext: CalendarTarget target } border)
                {
                    var r = border.TransformToAncestor(this).TransformBounds(new Rect(border.RenderSize));
                    var dx = Math.Max(0, Math.Max(r.Left - point.X, point.X - r.Right));
                    var dy = Math.Max(0, Math.Max(r.Top - point.Y, point.Y - r.Bottom));
                    var distance = Math.Sqrt(dx * dx + dy * dy);
                    // À distance égale, l'élément le plus profond gagne (la corbeille posée dans la ligne d'un rendez-vous).
                    if (distance <= bestDistance) (best, bestDistance) = (target, distance);
                }
                Visit(child);
            }
        }
        Visit(this);
        return best;
    }

    // ---------- Construction ----------

    private void RebuildAll()
    {
        BuildTitle();
        BuildWeekdays();
        BuildGrid();
        BuildUpcoming();
        NotifyElementsChanged();
    }

    /// <summary>Les textes ont été recréés : la carte relit ses éléments et réapplique les réglages de chaque texte.</summary>
    private void NotifyElementsChanged()
    {
        if (!IsLoaded || _structureNotified) return;
        _structureNotified = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _structureNotified = false;
            RaiseEvent(new RoutedEventArgs(Movable.ElementsChangedEvent));
        });
    }

    private FrameworkElement BuildNav()
    {
        var previous = NavButton(new TextBlock { Text = "" }, CalendarTargetKind.Previous, "Mois précédent");
        var today = NavButton(_todayMark, CalendarTargetKind.Today, "Revenir à aujourd'hui");
        var next = NavButton(new TextBlock { Text = "" }, CalendarTargetKind.Next, "Mois suivant");
        _todayMark.SetResourceReference(Shape.StrokeProperty, "SubTextBrush");
        var nav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { previous, today, next } };
        Movable.SetKey(nav, "nav");
        return nav;
    }

    private FrameworkElement NavButton(UIElement face, CalendarTargetKind kind, string tooltip)
    {
        if (face is TextBlock symbol)
        {
            symbol.FontFamily = new FontFamily(ShortcutIcons.SymbolFont);
            symbol.FontSize = 11;
            symbol.HorizontalAlignment = HorizontalAlignment.Center;
            symbol.VerticalAlignment = VerticalAlignment.Center;
            symbol.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        }
        var button = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = tooltip, DataContext = new CalendarTarget(kind, DateTime.MinValue), Child = face
        };
        AddHover(button);
        return button;
    }

    private static void AddHover(Border border)
    {
        border.MouseEnter += (_, _) => border.Background = HoverBrush;
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
    }

    private void BuildTitle()
    {
        _title.Text = AgendaFormat.MonthTitle(_month);
        // Le point du milieu est plein quand on est déjà sur le mois en cours.
        if (_followToday) _todayMark.SetResourceReference(Shape.FillProperty, "SubTextBrush");
        else _todayMark.Fill = Brushes.Transparent;
    }

    private void DefineColumns(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        if (_options.WeekNumbers) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(WeekColumn) });
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private void BuildWeekdays()
    {
        _weekdays.Children.Clear();
        DefineColumns(_weekdays);
        var offset = _options.WeekNumbers ? 1 : 0;
        if (_options.WeekNumbers)
        {
            var label = WidgetUi.Text("weeknum", 9.5, sub: true, weight: FontWeights.SemiBold);
            label.Text = "Sem.";
            label.HorizontalAlignment = HorizontalAlignment.Center;
            _weekdays.Children.Add(label);
        }
        var letters = AgendaFormat.WeekdayLetters(_options.FirstDay);
        for (var i = 0; i < 7; i++)
        {
            var t = WidgetUi.Text("weekday", 10.5, sub: true, weight: FontWeights.SemiBold);
            t.Text = letters[i];
            t.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(t, i + offset);
            _weekdays.Children.Add(t);
        }
    }

    private void BuildGrid()
    {
        _days.Children.Clear();
        _days.RowDefinitions.Clear();
        DefineColumns(_days);
        for (var r = 0; r < 6; r++) _days.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellHeight) });

        var offset = _options.WeekNumbers ? 1 : 0;
        var grid = AgendaFormat.MonthGrid(_month.Year, _month.Month, _options.FirstDay);
        // Un seul passage sur les événements pour tout le mois affiché.
        var events = _agenda.Events;
        for (var i = 0; i < grid.Count; i++)
        {
            var day = grid[i];
            var row = i / 7;
            if (i % 7 == 0 && _options.WeekNumbers)
            {
                var week = WidgetUi.Text("weeknum", 10, sub: true, number: true);
                week.Text = AgendaFormat.RowWeek(day).ToString(AgendaFormat.Fr);
                week.Opacity = 0.7;
                week.HorizontalAlignment = HorizontalAlignment.Center;
                week.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(week, row);
                _days.Children.Add(week);
            }
            var cell = DayCell(day, AgendaFormat.On(events, day));
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, i % 7 + offset);
            _days.Children.Add(cell);
        }
        BuildTitle();
    }

    private FrameworkElement DayCell(DateTime day, IReadOnlyList<AgendaEvent> dayEvents)
    {
        var inMonth = day.Month == _month.Month;
        var isToday = day == _today;
        var holiday = _options.Holidays ? AgendaFormat.HolidayName(day) : null;

        var text = WidgetUi.Text("day", 12, sub: !inMonth || day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
            number: true, weight: isToday ? FontWeights.Bold : FontWeights.Normal);
        text.Text = day.Day.ToString(AgendaFormat.Fr);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 0, dayEvents.Count > 0 && _options.Dots ? 5 : 0);
        if (!inMonth) text.Opacity = 0.4;

        // Forme de la case (ronde ou carrée à coins arrondis) : fond, jour courant, survol et jour choisi au doigt.
        var mark = new Border
        {
            Width = MarkSize, Height = MarkSize, CornerRadius = new CornerRadius(_options.Square ? 7 : MarkSize / 2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent
        };
        var hover = new Border { Width = MarkSize, Height = MarkSize, CornerRadius = mark.CornerRadius, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (isToday) mark.SetResourceReference(Border.BackgroundProperty, "GaugeGradientBrush");
        else if (_options.Filled)
        {
            mark.SetResourceReference(Border.BackgroundProperty, "TextBrush");
            mark.Opacity = inMonth ? 0.08 : 0.03;
        }
        var content = new Grid { Children = { mark, hover } };
        if (isToday) text.Foreground = Brushes.White;
        else if (holiday is not null)
            text.Foreground = HolidayBrush;
        content.Children.Add(text);

        if (_options.Dots && dayEvents.Count > 0)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3.5) };
            foreach (var hex in AgendaFormat.DotColors(dayEvents))
                dots.Children.Add(new Ellipse { Width = 4, Height = 4, Margin = new Thickness(1, 0, 1, 0), Fill = isToday ? Brushes.White : WidgetUi.Brush(hex, Colors.CornflowerBlue) });
            content.Children.Add(dots);
        }

        var cell = new Border
        {
            Height = CellHeight, Background = Brushes.Transparent, Cursor = Cursors.Hand,
            DataContext = new CalendarTarget(CalendarTargetKind.Day, day), Child = content, ToolTip = DayTip(holiday, dayEvents)
        };
        if (day == _touchDay)
        {
            hover.BorderThickness = new Thickness(1.5);
            hover.SetResourceReference(Border.BorderBrushProperty, "AccentBrush2");
        }
        cell.MouseEnter += (_, _) => hover.Background = HoverBrush;
        cell.MouseLeave += (_, _) => hover.Background = null;
        return cell;
    }

    private static object? DayTip(string? holiday, IReadOnlyList<AgendaEvent> dayEvents)
    {
        var lines = new List<string>();
        if (holiday is not null) lines.Add(holiday);
        lines.AddRange(dayEvents.Take(6).Select(e => (e.AllDay ? "Journée" : e.Start.ToString("HH:mm", AgendaFormat.Fr)) + "  " + e.Title));
        if (dayEvents.Count > 6) lines.Add($"… et {dayEvents.Count - 6} autre{(dayEvents.Count - 6 > 1 ? "s" : "")}");
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    private static string UpcomingKey(IReadOnlyList<AgendaEvent> events) => string.Join("|", events.Select(e => e.Id));

    private void BuildUpcoming()
    {
        _upcoming.Children.Clear();
        _upcomingKey = "";
        if (_touchDay is { } chosen)
        {
            _upcoming.Visibility = Visibility.Visible;
            ArrangeParts();
            BuildTouchDay(chosen);
            return;
        }
        var count = _options.Upcoming;
        _upcoming.Visibility = count <= 0 ? Visibility.Collapsed : Visibility.Visible;
        ArrangeParts();
        if (count <= 0) return;

        var now = _lastNow;
        var list = _agenda.Upcoming(now, count);
        _upcomingKey = UpcomingKey(list);
        if (_options.Side)
        {
            // À la hauteur du nom du mois.
            var heading = WidgetUi.Text("event", 12.5, weight: FontWeights.SemiBold);
            heading.Text = "À venir";
            heading.Margin = new Thickness(4, 2, 0, 8);
            _upcoming.Children.Add(heading);
        }
        else
        {
            var separator = new Border { Height = 1, Opacity = 0.15, Margin = new Thickness(0, 0, 0, 6) };
            separator.SetResourceReference(Border.BackgroundProperty, "TextBrush");
            _upcoming.Children.Add(separator);
        }

        if (list.Count == 0)
        {
            var none = WidgetUi.Text("eventTime", 11, sub: true);
            none.Text = "Aucun rendez-vous à venir. Clique sur un jour pour en ajouter un.";
            none.TextWrapping = TextWrapping.Wrap;
            _upcoming.Children.Add(none);
            return;
        }

        foreach (var e in list)
        {
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 8, 1), Background = WidgetUi.Brush(AgendaColors.Normalize(e.Color), Colors.CornflowerBlue) };
            var title = WidgetUi.Text("event", 12, weight: FontWeights.SemiBold);
            title.Text = string.IsNullOrWhiteSpace(e.Title) ? "Sans titre" : e.Title;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var when = WidgetUi.Text("eventTime", 10.5, sub: true);
            when.TextTrimming = TextTrimming.CharacterEllipsis;
            when.Text = AgendaFormat.UpcomingWhen(e, now);
            var body = new DockPanel { Children = { bar, new StackPanel { Children = { title, when } } } };
            DockPanel.SetDock(bar, Dock.Left);
            // Un événement déjà commencé s'ouvre sur son premier jour (celui qui le porte dans l'agenda).
            var row = new Border
            {
                Padding = new Thickness(4, 3, 4, 3), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                DataContext = new CalendarTarget(CalendarTargetKind.Event, e.FirstDay, e.Id), Child = body
            };
            AddHover(row);
            _upcoming.Children.Add(row);
        }
    }

    /// <summary>Jour touché sur la Switch : ses rendez-vous (toucher = modifier, corbeille = supprimer) et la ligne d'ajout.</summary>
    private void BuildTouchDay(DateTime day)
    {
        var heading = WidgetUi.Text("event", 12.5, weight: FontWeights.SemiBold);
        heading.Text = AgendaFormat.DayLabel(day, _today);
        heading.Margin = new Thickness(4, 0, 0, 4);
        _upcoming.Children.Add(heading);

        foreach (var e in AgendaFormat.On(_agenda.Events, day))
        {
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 8, 1), Background = WidgetUi.Brush(AgendaColors.Normalize(e.Color), Colors.CornflowerBlue) };
            var title = WidgetUi.Text("event", 12, weight: FontWeights.SemiBold);
            title.Text = string.IsNullOrWhiteSpace(e.Title) ? "Sans titre" : e.Title;
            var when = WidgetUi.Text("eventTime", 10.5, sub: true);
            when.Text = AgendaFormat.TimeText(e);
            var body = new DockPanel { Children = { bar } };
            DockPanel.SetDock(bar, Dock.Left);
            if (!e.IsReadOnly)
            {
                var confirm = _confirmDelete == e.Id;
                var glyph = new TextBlock { Text = confirm ? "Supprimer ?" : "\uE74D", FontSize = confirm ? 11 : 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (!confirm) glyph.FontFamily = new FontFamily(ShortcutIcons.SymbolFont);
                if (confirm) glyph.Foreground = Brushes.White;
                else glyph.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                var delete = new Border
                {
                    MinWidth = 30, Padding = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand,
                    Background = confirm ? WidgetUi.Brush("#FFD9534F", Colors.IndianRed) : Brushes.Transparent,
                    DataContext = new CalendarTarget(CalendarTargetKind.Delete, day, e.Id), Child = glyph
                };
                DockPanel.SetDock(delete, Dock.Right);
                body.Children.Add(delete);
            }
            body.Children.Add(new StackPanel { Children = { title, when } });
            _upcoming.Children.Add(new Border
            {
                Padding = new Thickness(4, 5, 2, 5), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
                DataContext = new CalendarTarget(CalendarTargetKind.Event, e.FirstDay, e.Id), Child = body
            });
        }

        var add = WidgetUi.Text("event", 12, weight: FontWeights.SemiBold);
        add.Text = "+  Ajouter un rendez-vous";
        add.HorizontalAlignment = HorizontalAlignment.Center;
        var addRow = new Border
        {
            Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(4, 7, 4, 7), CornerRadius = new CornerRadius(8),
            DataContext = new CalendarTarget(CalendarTargetKind.Add, day), Child = add
        };
        addRow.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
        _upcoming.Children.Add(addRow);
    }

    /// <summary>
    /// Abonnement à l'agenda sans retenir le module : un module fermé (page de la Switch changée, module masqué) est ramassé normalement,
    /// et son abonnement disparaît à la modification suivante.
    /// </summary>
    private sealed class WeakChange
    {
        private readonly WeakReference<CalendarWidgetContent> _target;
        private readonly AgendaService _agenda;

        private WeakChange(AgendaService agenda, CalendarWidgetContent target)
        {
            _agenda = agenda;
            _target = new WeakReference<CalendarWidgetContent>(target);
        }

        public static void Attach(AgendaService agenda, CalendarWidgetContent target)
        {
            var listener = new WeakChange(agenda, target);
            agenda.Changed += listener.OnChanged;
        }

        private void OnChanged()
        {
            if (!_target.TryGetTarget(out var target))
            {
                _agenda.Changed -= OnChanged;
                return;
            }
            if (target.Dispatcher.CheckAccess()) target.OnAgendaChanged();
            else target.Dispatcher.BeginInvoke(target.OnAgendaChanged);
        }
    }
}
