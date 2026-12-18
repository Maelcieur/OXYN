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
public enum CalendarTargetKind { Day, Event, Previous, Next, Today }

/// <summary>Cible d'un clic : un jour (ajout), un rendez-vous de la liste (modification) ou une flèche de navigation.</summary>
public sealed record CalendarTarget(CalendarTargetKind Kind, DateTime Date, string? EventId = null);

/// <summary>
/// Module Calendrier : un vrai agenda. Grille du mois (premier jour de la semaine réglable, numéros de semaine ISO, jours fériés français),
/// pastilles de couleur sur les jours qui ont un événement, flèches de navigation et retour à aujourd'hui, puis la liste des prochains
/// rendez-vous. Un clic sur un jour ou un rendez-vous ouvre l'éditeur (<see cref="AgendaEditorWindow"/>) ; le clic arrive par
/// WidgetManager.RunClickAction, qui passe le DataContext de l'élément cliqué à <see cref="HandleClick"/> (le glisser du module reste possible
/// partout). Éléments déplaçables : « month », « nav », « weekdays », « grid », « upcoming » ; textes « month », « weekday », « day »,
/// « weeknum », « event », « eventTime ». Sur la Switch, le module est un affichage seul (pas de clic).
/// </summary>
public sealed class CalendarWidgetContent : UserControl, ITickingWidget
{
    private static readonly Brush HoverBrush = Frozen(Color.FromArgb(0x30, 0x5B, 0x8D, 0xEF));
    private static readonly Brush HolidayBrush = WidgetUi.Brush("#FFE8A04C", Color.FromRgb(0xE8, 0xA0, 0x4C));
    private const double CellHeight = 28, WeekColumn = 24;

    private readonly AgendaService _agenda;
    private readonly TextBlock _title;
    private readonly Ellipse _todayMark = new() { Width = 8, Height = 8, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _weekdays = new() { Margin = new Thickness(0, 6, 0, 4) };
    private readonly Grid _days = new();
    private readonly StackPanel _upcoming = new() { Margin = new Thickness(0, 8, 0, 0) };
    private CalendarOptions _options;
    private DateTime _month, _today = DateTime.MinValue, _lastNow = DateTime.Now;
    private bool _followToday = true, _structureNotified;
    private string _upcomingKey = "";
    private int _lastMinute = -1;

    public CalendarWidgetContent() : this(new ExtraWidgetSettings(), new AgendaService()) { }

    public CalendarWidgetContent(ExtraWidgetSettings settings, AgendaService agenda)
    {
        _agenda = agenda;
        _options = CalendarOptions.From(settings);
        Background = Brushes.Transparent;
        Width = BaseWidth(_options);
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
        Content = new StackPanel { Children = { header, _weekdays, _days, _upcoming } };

        WeakChange.Attach(agenda, this);
        Tick(_lastNow);
    }

    private static double BaseWidth(CalendarOptions o) => o.WeekNumbers ? 280 : 250;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Premier jour du mois affiché.</summary>
    public DateTime ShownMonth => _month;

    /// <summary>Reprend les réglages (premier jour, semaines, fériés, pastilles, liste) et redessine.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        var options = CalendarOptions.From(settings);
        if (options == _options) return;
        _options = options;
        Width = BaseWidth(options);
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
        text.Margin = new Thickness(0, 0, 0, dayEvents.Count > 0 && _options.Dots ? 3 : 0);
        if (!inMonth) text.Opacity = 0.4;

        var content = new Grid();
        if (isToday)
        {
            var dot = new Ellipse { Width = 24, Height = 24, Margin = new Thickness(0, 0, 0, dayEvents.Count > 0 && _options.Dots ? 3 : 0) };
            dot.SetResourceReference(Shape.FillProperty, "GaugeGradientBrush");
            content.Children.Add(dot);
            text.Foreground = Brushes.White;
        }
        else if (holiday is not null)
            text.Foreground = HolidayBrush;
        content.Children.Add(text);

        if (_options.Dots && dayEvents.Count > 0)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
            foreach (var hex in AgendaFormat.DotColors(dayEvents))
                dots.Children.Add(new Ellipse { Width = 4, Height = 4, Margin = new Thickness(1, 0, 1, 0), Fill = WidgetUi.Brush(hex, Colors.CornflowerBlue) });
            content.Children.Add(dots);
        }

        var cell = new Border
        {
            Height = CellHeight, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            DataContext = new CalendarTarget(CalendarTargetKind.Day, day), Child = content, ToolTip = DayTip(holiday, dayEvents)
        };
        AddHover(cell);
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
        var count = _options.Upcoming;
        _upcoming.Visibility = count <= 0 ? Visibility.Collapsed : Visibility.Visible;
        if (count <= 0) return;

        var now = _lastNow;
        var list = _agenda.Upcoming(now, count);
        _upcomingKey = UpcomingKey(list);
        var separator = new Border { Height = 1, Opacity = 0.15, Margin = new Thickness(0, 0, 0, 6) };
        separator.SetResourceReference(Border.BackgroundProperty, "TextBrush");
        _upcoming.Children.Add(separator);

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
            var when = WidgetUi.Text("eventTime", 10.5, sub: true);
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
