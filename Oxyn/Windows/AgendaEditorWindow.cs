using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Infrastructure;
using Oxyn.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

/// <summary>
/// Petite fenêtre de l'agenda pour un jour : les événements du jour en liste, puis le formulaire (titre, journée entière ou heure de début
/// et de fin facultative, couleur, rappel facultatif) pour ajouter, modifier ou supprimer. Sobre, aux couleurs des menus d'OXYN (accent #5B8DEF).
/// Une seule fenêtre à la fois (<see cref="Open"/>). Esc ferme, Entrée enregistre.
/// </summary>
public sealed class AgendaEditorWindow : Window
{
    // Propre au fil d'interface (une seule en pratique) : une fenêtre ne peut être fermée que depuis son propre fil.
    [ThreadStatic] private static AgendaEditorWindow? _open;

    private readonly AgendaService _agenda;
    private readonly TextBlock _dayText = new() { FontSize = 16, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _holidayText = new() { FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBox _title = new() { MaxLength = 200 };
    private readonly CheckBox _allDay = new() { Content = "Journée entière", Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBox _start = new() { Width = 96 };
    private readonly TextBox _end = new() { Width = 96, ToolTip = "Facultative. Laisse vide si l'événement n'a pas d'heure de fin." };
    private readonly StackPanel _times = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
    private readonly WrapPanel _colors = new() { Margin = new Thickness(0, 0, 0, 0) };
    private readonly ComboBox _reminder = new();
    private readonly TextBlock _error = new() { FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Button _save = new() { Content = "Enregistrer", MinWidth = 96 };
    private readonly Button _delete = new() { Content = "Supprimer" };
    private readonly TextBlock _note = new() { FontSize = 11.5, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, Border> _swatches = new();
    private DateTime _day;
    private AgendaEvent? _editing;
    private string _color = AgendaColors.Default;

    private AgendaEditorWindow(AgendaService agenda, DateTime day, string? eventId)
    {
        _agenda = agenda;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Width = 420 + 24; // + marge de l'ombre
        Title = "OXYN - Agenda";
        FontFamily = new FontFamily("Segoe UI");
        WindowStartupLocation = WindowStartupLocation.Manual;
        EditorResources.Ensure(this);

        Content = Build();
        KeyDown += OnKeyDown;
        Loaded += (_, _) => PlaceNearMouse();
        Closed += (_, _) =>
        {
            if (ReferenceEquals(_open, this)) _open = null;
        };
        ShowDay(day, eventId);
    }

    /// <summary>Ouvre la fenêtre sur un jour (ou la ramène au premier plan si elle est déjà ouverte) ; <paramref name="eventId"/> choisit l'événement à modifier.</summary>
    public static AgendaEditorWindow? Open(AgendaService agenda, DateTime day, string? eventId = null)
    {
        try
        {
            if (_open is { } existing && ReferenceEquals(existing._agenda, agenda))
            {
                existing.ShowDay(day, eventId);
                existing.Activate();
                return existing;
            }
            _open?.Close();
            var window = new AgendaEditorWindow(agenda, day, eventId);
            _open = window;
            window.Show();
            window.Activate();
            window._title.Focus();
            return window;
        }
        catch (Exception ex)
        {
            Log.Warn("Fenêtre de l'agenda impossible à ouvrir", ex);
            return null;
        }
    }

    // ---------- Accès pour les tests ----------

    internal static AgendaEditorWindow? Current => _open;
    internal DateTime Day => _day;
    internal string? EditingId => _editing?.Id;
    internal string TitleText { get => _title.Text; set => _title.Text = value; }
    internal bool AllDayChecked { get => _allDay.IsChecked == true; set => _allDay.IsChecked = value; }
    internal string StartText { get => _start.Text; set => _start.Text = value; }
    internal string EndText { get => _end.Text; set => _end.Text = value; }
    internal string ErrorMessage => _error.Visibility == Visibility.Visible ? _error.Text : "";
    internal int ReminderIndex { get => _reminder.SelectedIndex; set => _reminder.SelectedIndex = value; }
    internal string ColorHex { get => _color; set => SelectColor(value); }
    internal bool DeleteVisible => _delete.Visibility == Visibility.Visible;
    internal bool SaveVisible => _save.Visibility == Visibility.Visible;
    internal bool FormEnabled => _title.IsEnabled;
    internal string NoteText => _note.Visibility == Visibility.Visible ? _note.Text : "";
    internal int ListedEvents => _list.Children.OfType<Border>().Count(b => b.Tag is AgendaEvent);

    // ---------- Construction ----------

    private UIElement Build()
    {
        var close = new Button { Content = new TextBlock { Text = "", FontFamily = new FontFamily(ShortcutIcons.SymbolFont), FontSize = 11 }, Width = 30, MinHeight = 26, Padding = new Thickness(0), ToolTip = "Fermer", VerticalAlignment = VerticalAlignment.Top };
        close.Background = Brushes.Transparent;
        close.BorderBrush = Brushes.Transparent;
        close.Click += (_, _) => Close();
        _dayText.Foreground = EditorResources.Text;
        _holidayText.Foreground = EditorResources.Muted;
        var heading = new DockPanel { Background = Brushes.Transparent };
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        heading.Children.Add(new StackPanel { Children = { _dayText, _holidayText } });
        heading.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
        };

        StyleField(_title);
        StyleField(_start);
        StyleField(_end);
        _allDay.Style = EditorResources.StyleOf(this, "ToggleSwitch");
        _allDay.Margin = new Thickness(0, 12, 0, 0);
        _allDay.Checked += (_, _) => UpdateTimesVisibility();
        _allDay.Unchecked += (_, _) => UpdateTimesVisibility();

        _times.Children.Add(Labeled("Début", _start, new Thickness(0, 0, 14, 0)));
        _times.Children.Add(Labeled("Fin (facultative)", _end, new Thickness(0)));

        foreach (var (hex, name) in AgendaColors.Palette)
        {
            var swatch = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = name,
                Background = new SolidColorBrush(ThemeService.Parse(hex, Colors.CornflowerBlue)), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent
            };
            var h = hex;
            swatch.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                SelectColor(h);
            };
            _swatches[hex] = swatch;
            _colors.Children.Add(swatch);
        }

        _reminder.ItemsSource = AgendaFormat.ReminderOptions.Select(o => o.Label).ToList(); // même ordre que ReminderOptions
        _reminder.SelectedIndex = 0;

        _delete.Style = EditorResources.StyleOf(this, "DangerButton");
        _delete.Click += (_, _) => DeleteCurrent();
        _save.Style = AccentButtonStyle();
        _save.Click += (_, _) => SaveCurrent();
        var cancel = new Button { Content = "Fermer", Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => Close();

        var buttons = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(_delete, Dock.Left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _save } };
        buttons.Children.Add(_delete);
        buttons.Children.Add(right);

        _error.Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0x70, 0x6B));
        _note.Foreground = EditorResources.Muted;
        var line = new Border { Height = 1, Background = EditorResources.Line, Margin = new Thickness(0, 12, 0, 0) };

        var body = new StackPanel
        {
            Margin = new Thickness(18, 14, 18, 16),
            Children =
            {
                heading, _list, line,
                Label("Titre", new Thickness(0, 12, 0, 6)), _title,
                _allDay, _times,
                Label("Couleur", new Thickness(0, 12, 0, 6)), _colors,
                Label("Rappel", new Thickness(0, 12, 0, 6)), _reminder,
                _note, _error, buttons
            }
        };
        return new Border
        {
            Margin = new Thickness(12), CornerRadius = new CornerRadius(10), Background = EditorResources.Window,
            BorderBrush = EditorResources.Line, BorderThickness = new Thickness(1), Child = body,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.5, Color = Colors.Black }
        };
    }

    private static TextBlock Label(string text, Thickness margin)
        => new() { Text = text, FontSize = 12, Foreground = EditorResources.Muted, Margin = margin };

    private static StackPanel Labeled(string label, FrameworkElement field, Thickness margin)
        => new() { Margin = margin, Children = { Label(label, new Thickness(0, 0, 0, 6)), field } };

    private void StyleField(TextBox box)
    {
        box.Foreground = EditorResources.Text;
        box.CaretBrush = EditorResources.Text;
        box.PreviewKeyDown += OnFieldKey;
    }

    private Style AccentButtonStyle()
    {
        // Bouton principal à l'accent des menus (#5B8DEF) : même gabarit plat que les autres boutons principaux.
        var style = new Style(typeof(Button), EditorResources.StyleOf(this, "PrimaryButton"));
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.BackgroundProperty, EditorResources.Accent);
        border.SetValue(Border.PaddingProperty, new Thickness(16, 0, 16, 0));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "Bd"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35, "Bd"));
        template.Triggers.Add(disabled);
        style.Setters.Add(new Setter(System.Windows.Controls.Control.TemplateProperty, template));
        style.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty, Brushes.White));
        return style;
    }

    // ---------- Contenu ----------

    /// <summary>Affiche un jour ; avec un identifiant, le formulaire s'ouvre sur cet événement, sinon sur un nouvel événement.</summary>
    internal void ShowDay(DateTime day, string? eventId = null)
    {
        _day = day.Date;
        var text = _day.ToString("dddd d MMMM yyyy", AgendaFormat.Fr);
        _dayText.Text = char.ToUpper(text[0], AgendaFormat.Fr) + text[1..];
        var holiday = AgendaFormat.HolidayName(_day);
        _holidayText.Text = holiday ?? "";
        _holidayText.Visibility = holiday is null ? Visibility.Collapsed : Visibility.Visible;
        var existing = _agenda.Find(eventId);
        Edit(existing is not null && existing.CoversDay(_day) ? existing : null);
    }

    private void Edit(AgendaEvent? e)
    {
        _editing = e;
        _error.Visibility = Visibility.Collapsed;
        if (e is null)
        {
            _title.Text = "";
            _allDay.IsChecked = false;
            _start.Text = DefaultStart().ToString(@"hh\:mm");
            _end.Text = "";
            SelectColor(AgendaColors.Default);
            _reminder.SelectedIndex = 0;
        }
        else
        {
            _title.Text = e.Title;
            _allDay.IsChecked = e.AllDay;
            _start.Text = e.AllDay ? "" : e.Start.ToString("HH:mm", AgendaFormat.Fr);
            _end.Text = e.End is { } end && !e.AllDay && end.Date == e.Start.Date ? end.ToString("HH:mm", AgendaFormat.Fr) : "";
            SelectColor(e.Color);
            var index = AgendaFormat.ReminderOptions.ToList().FindIndex(o => o.Minutes == e.ReminderMinutes);
            _reminder.SelectedIndex = Math.Max(0, index);
        }
        UpdateTimesVisibility();
        // Événement d'un agenda en ligne : lecture seule (OXYN le remplace à chaque actualisation).
        var readOnly = e?.IsReadOnly == true;
        foreach (UIElement field in new UIElement[] { _title, _allDay, _times, _colors, _reminder }) field.IsEnabled = !readOnly;
        _save.Visibility = readOnly ? Visibility.Collapsed : Visibility.Visible;
        _note.Visibility = e?.SourceName is { Length: > 0 } && (readOnly || AgendaSources.IsFile(e.Source)) ? Visibility.Visible : Visibility.Collapsed;
        if (_note.Visibility == Visibility.Visible)
            _note.Text = readOnly
                ? $"Agenda en ligne « {e!.SourceName} » : lecture seule. L'événement se modifie dans l'agenda d'origine ; OXYN le met à jour à chaque actualisation."
                : $"Importé du fichier {e!.SourceName}. Une nouvelle importation du même fichier met à jour le titre et les heures.";
        _delete.Visibility = e is null || readOnly ? Visibility.Collapsed : Visibility.Visible;
        _save.Content = e is null ? "Ajouter" : "Enregistrer";
        RebuildList();
        _title.Focus();
        _title.SelectAll();
    }

    /// <summary>Heure proposée à un nouvel événement : la prochaine heure pleine aujourd'hui, 9 h un autre jour.</summary>
    private TimeSpan DefaultStart()
    {
        var now = DateTime.Now;
        return _day == now.Date ? TimeSpan.FromHours(Math.Min(23, now.Hour + 1)) : TimeSpan.FromHours(9);
    }

    private void UpdateTimesVisibility() => _times.Visibility = _allDay.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;

    private void SelectColor(string? hex)
    {
        _color = AgendaColors.Normalize(hex);
        foreach (var (key, swatch) in _swatches)
            swatch.BorderBrush = string.Equals(key, _color, StringComparison.OrdinalIgnoreCase) ? EditorResources.Text : Brushes.Transparent;
    }

    private void RebuildList()
    {
        _list.Children.Clear();
        foreach (var e in _agenda.On(_day))
        {
            var selected = _editing?.Id == e.Id;
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 10, 0), Background = new SolidColorBrush(ThemeService.Parse(e.Color, Colors.CornflowerBlue)) };
            var time = new TextBlock { Text = AgendaFormat.TimeText(e), FontSize = 11.5, Foreground = EditorResources.Muted, Width = 104, VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = string.IsNullOrWhiteSpace(e.Title) ? "Sans titre" : e.Title, FontSize = 13, Foreground = EditorResources.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { Children = { bar, time } };
            DockPanel.SetDock(bar, Dock.Left);
            DockPanel.SetDock(time, Dock.Left);
            if (e.IsReadOnly && e.SourceName is { Length: > 0 } agendaName)
            {
                // Nom de l'agenda en ligne à droite : on voit d'où vient l'événement et qu'il est en lecture seule.
                var origin = new TextBlock
                {
                    Text = agendaName, FontSize = 11, Foreground = EditorResources.Muted, MaxWidth = 110, Margin = new Thickness(8, 0, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Agenda en ligne (lecture seule) : " + agendaName
                };
                DockPanel.SetDock(origin, Dock.Right);
                row.Children.Add(origin);
            }
            row.Children.Add(name);
            var item = new Border
            {
                Tag = e, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 3), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand,
                Background = selected ? EditorResources.AccentSoft : Brushes.Transparent, Child = row
            };
            var id = e.Id;
            item.MouseEnter += (_, _) => { if (_editing?.Id != id) item.Background = EditorResources.Hover; };
            item.MouseLeave += (_, _) => item.Background = _editing?.Id == id ? EditorResources.AccentSoft : Brushes.Transparent;
            item.MouseLeftButtonDown += (_, _) => Edit(_agenda.Find(id));
            _list.Children.Add(item);
        }

        // Ligne « nouvel événement », toujours en bas de la liste (sélectionnée quand le formulaire est vide).
        var plus = new Border
        {
            Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand,
            Background = _editing is null ? EditorResources.AccentSoft : Brushes.Transparent,
            Child = new TextBlock { Text = "+  Nouvel événement", FontSize = 13, Foreground = EditorResources.Accent }
        };
        plus.MouseLeftButtonDown += (_, _) => Edit(null);
        _list.Children.Add(plus);
    }

    // ---------- Actions ----------

    /// <summary>Enregistre le formulaire (ajout ou modification). Faux, avec un message sous le formulaire, si la saisie est refusée.</summary>
    internal bool SaveCurrent()
    {
        if (_editing?.IsReadOnly == true) return false;
        var reminder = AgendaFormat.ReminderOptions[Math.Clamp(_reminder.SelectedIndex, 0, AgendaFormat.ReminderOptions.Count - 1)].Minutes;
        if (!AgendaFormat.TryBuild(_day, _title.Text, _allDay.IsChecked == true, _start.Text, _end.Text, _color, reminder, _editing, out var built, out var error))
        {
            _error.Text = error;
            _error.Visibility = Visibility.Visible;
            return false;
        }
        _error.Visibility = Visibility.Collapsed;
        if (_editing is null) _agenda.Add(built);
        else if (!_agenda.Update(built)) _agenda.Add(built); // supprimé entre-temps (autre fenêtre) : recréé plutôt que perdu
        Edit(null);
        return true;
    }

    internal bool DeleteCurrent()
    {
        if (_editing is null || _editing.IsReadOnly) return false;
        var removed = _agenda.Remove(_editing.Id);
        Edit(null);
        return removed;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnFieldKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SaveCurrent();
    }

    /// <summary>Près du pointeur (là où le clic a eu lieu), sans sortir de la zone de travail de l'écran.</summary>
    private void PlaceNearMouse()
    {
        try
        {
            var pixel = System.Windows.Forms.Cursor.Position;
            var screen = System.Windows.Forms.Screen.FromPoint(pixel).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            var left = pixel.X / dpi.DpiScaleX - Width / 2;
            var top = pixel.Y / dpi.DpiScaleY - 40;
            var area = new Rect(screen.Left / dpi.DpiScaleX, screen.Top / dpi.DpiScaleY, screen.Width / dpi.DpiScaleX, screen.Height / dpi.DpiScaleY);
            Left = Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - Width));
            Top = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
        }
        catch (Exception ex)
        {
            Log.WarnOnce("agenda-place", "Position de la fenêtre de l'agenda impossible", ex);
        }
    }
}
