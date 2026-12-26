using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Affiche un <see cref="InspectorModel"/> : toujours les mêmes rubriques (Position et taille, Couleurs, Texte, Forme, Effets, Animation), dans
/// cet ordre, masquées quand elles sont vides et repliables. Chaque ligne a son libellé, un contrôle choisi selon le type du catalogue
/// (couleur, curseur et champ avec unité, puces ou liste, interrupteur, police, texte), un badge « thème » (grisé) ou « modifié » et un
/// bouton ↺. Aucune logique de réglage ici : tout passe par <see cref="InspectorProperty"/>.
/// </summary>
public sealed class Inspector : UserControl
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private const double LabelFont = 12.5;

    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = EditorResources.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { FontSize = 11.5, Foreground = EditorResources.Muted, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ColumnFlowPanel _body = new() { Margin = new Thickness(0, 0, 8, 0), MaxColumns = 1 };
    private readonly Button _resetAll;
    private readonly Dictionary<StyleSection, bool> _expanded = new();
    private readonly List<Action> _cleanup = new();
    private readonly List<Expander> _expanders = new();
    private readonly Dictionary<string, (FrameworkElement Row, Expander Section)> _rows = new(StringComparer.Ordinal);
    private readonly List<(Expander Expander, System.Windows.Documents.Run Count, InspectorSection Section)> _counts = new();
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _header;
    private readonly StackPanel _scrolled;
    private readonly Grid _root;
    private bool _embedded;
    private InspectorModel? _model;

    public Inspector()
    {
        EditorResources.Ensure(this);
        _resetAll = new Button { Margin = new Thickness(0, 12, 8, 4), Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, Foreground = EditorResources.Text };
        _resetAll.Click += (_, _) => _model?.ResetAll();

        var header = _header = new StackPanel { Margin = new Thickness(0, 0, 8, 10), Children = { _title, _subtitle } };
        _scrolled = new StackPanel { Children = { _body, _resetAll } };
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _scrolled };

        _root = new Grid { Margin = new Thickness(12, 12, 4, 8) };
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_scroll, 1);
        _root.Children.Add(header);
        _root.Children.Add(_scroll);
        Content = _root;
        MinWidth = 260;
        Rebuild();
    }

    /// <summary>
    /// Intégré dans une page qui défile déjà (page « Thème ») : l'inspecteur prend la hauteur de son contenu au lieu d'avoir son propre
    /// défilement, pour que la molette serve à la page.
    /// </summary>
    public bool Embedded
    {
        get => _embedded;
        set
        {
            if (_embedded == value) return;
            _embedded = value;
            if (value)
            {
                _scroll.Content = null;
                _root.Children.Remove(_scroll);
                Grid.SetRow(_scrolled, 1);
                _root.Children.Add(_scrolled);
                _root.Margin = new Thickness(0);
                _header.Visibility = Visibility.Collapsed; // la page a déjà son titre
                MinWidth = 0;
            }
            else
            {
                _root.Children.Remove(_scrolled);
                _scroll.Content = _scrolled;
                _root.Children.Add(_scroll);
                _root.Margin = new Thickness(12, 12, 4, 8);
                _header.Visibility = Visibility.Visible;
                MinWidth = 260;
            }
        }
    }

    /// <summary>
    /// Réglages choisis dans une fenêtre fournie par l'hôte (image de fond, icône d'un bouton) : vrai pour la clé qui a ce sélecteur ;
    /// la ligne reçoit un bouton « Choisir… » qui appelle <see cref="ChooseValue"/>.
    /// </summary>
    public Func<string, bool>? CanChoose
    {
        get => _canChoose;
        set
        {
            _canChoose = value;
            if (_model is not null) Rebuild();
        }
    }

    /// <summary>Ouvre le sélecteur de l'hôte pour la propriété et renvoie la nouvelle valeur, ou null si l'utilisateur annule.</summary>
    public Func<InspectorProperty, string?>? ChooseValue { get; set; }

    private Func<string, bool>? _canChoose;

    /// <summary>Nombre maximal de colonnes de rubriques quand l'inspecteur est large (1 = toujours une seule colonne).</summary>
    public int MaxColumns
    {
        get => _body.MaxColumns;
        set => _body.MaxColumns = Math.Max(1, value);
    }

    /// <summary>Modèle affiché ; en changer reconstruit les lignes (les rubriques repliées le restent).</summary>
    public InspectorModel? Model
    {
        get => _model;
        set
        {
            if (ReferenceEquals(_model, value)) return;
            if (_model is not null) _model.Changed -= OnModelChanged;
            _model = value;
            if (_model is not null) _model.Changed += OnModelChanged;
            Rebuild();
        }
    }

    /// <summary>Relit toutes les valeurs du modèle (après une annulation ou un déplacement dans l'aperçu).</summary>
    public void Refresh()
    {
        _model?.Refresh();
        UpdateFooter();
    }

    /// <summary>
    /// Ouvre la rubrique qui contient la propriété et renvoie sa ligne (pour la faire défiler et la mettre en évidence) ; null si
    /// la sélection actuelle n'a pas cette propriété.
    /// </summary>
    public FrameworkElement? RevealRow(string key)
    {
        // Réglage caché tant que celui dont il dépend est éteint (« Taille de l'ombre ») : on montre ce dernier.
        while (_model?.IsRelevant(key) == false && SettingPlaces.ParentOf(key) is { } parent) key = parent;
        if (!_rows.TryGetValue(key, out var found)) return null;
        found.Section.IsExpanded = true;
        found.Section.UpdateLayout();
        return found.Row;
    }

    public bool IsSectionExpanded(StyleSection section) => _expanded.GetValueOrDefault(section, true);

    private void OnModelChanged(string key) => UpdateFooter();

    /// <summary>Cache les réglages qui n'ont pas d'effet pour l'instant, et les rubriques qui n'ont plus rien à montrer.</summary>
    private void UpdateRelevance()
    {
        foreach (var (expander, count, section) in _counts)
        {
            var shown = 0;
            foreach (var property in section.Properties)
            {
                var relevant = property.IsRelevant;
                if (relevant) shown++;
                _rows[property.Key].Row.Visibility = relevant ? Visibility.Visible : Visibility.Collapsed;
            }
            count.Text = "  " + shown;
            expander.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // ---------- Construction ----------

    private void Rebuild()
    {
        foreach (var undo in _cleanup) undo();
        _cleanup.Clear();
        _expanders.Clear();
        _counts.Clear();
        _rows.Clear();
        _body.Children.Clear();

        if (_model is null)
        {
            _title.Text = "Inspecteur";
            _subtitle.Text = "Choisis un élément dans la liste.";
            _resetAll.Visibility = Visibility.Collapsed;
            return;
        }

        _title.Text = _model.Title;
        _subtitle.Text = _model.Level switch
        {
            InspectorLevel.Global => "Valeurs communes à tous les widgets",
            InspectorLevel.Module => _model.Scope switch
            {
                ModuleScope.Elements => "Le style commun à tout le widget. Un élément réglé à part garde ses réglages.",
                _ => "Le fond, le contour, l'ombre et la taille du widget"
            },
            _ => _model.Subtitle ?? ElementKinds.LabelOf(_model.Kind)
        };
        _resetAll.Content = _model.Level == InspectorLevel.Global ? "↺  Valeurs par défaut" : "↺  Revenir au thème";
        _resetAll.ToolTip = _model.Level == InspectorLevel.Global
            ? "Rétablit les valeurs par défaut d'OXYN pour tout le thème"
            : "Efface tous les réglages de cette sélection : elle reprend les valeurs du thème";

        foreach (var section in _model.Sections) _body.Children.Add(BuildSection(section));
        if (_model.Sections.Count == 0)
            _body.Children.Add(new TextBlock { Text = "Rien à régler pour cet élément.", Foreground = EditorResources.Muted, FontSize = LabelFont, Margin = new Thickness(0, 8, 0, 0) });
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        UpdateRelevance();
        _resetAll.Visibility = _model is not null && _model.Properties.Any(p => p.CanReset) ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement BuildSection(InspectorSection section)
    {
        var rows = new StackPanel { Margin = new Thickness(24, 2, 0, 6) };
        var built = new List<(string Key, FrameworkElement Row)>();
        foreach (var property in section.Properties)
        {
            var row = BuildRow(property);
            rows.Children.Add(row);
            built.Add((property.Key, row));
        }

        var header = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = EditorResources.Text };
        header.Inlines.Add(section.Title);
        var count = new System.Windows.Documents.Run { FontWeight = FontWeights.Normal, Foreground = EditorResources.Faint, FontSize = 11.5 };
        header.Inlines.Add(count);

        var expander = new Expander { Header = header, Content = rows, IsExpanded = IsSectionExpanded(section.Section), Margin = new Thickness(0, 0, 0, 2) };
        if (EditorResources.StyleOf(this, "SectionExpander") is { } style) expander.Style = style;
        expander.Expanded += (_, _) => _expanded[section.Section] = true;
        expander.Collapsed += (_, _) => _expanded[section.Section] = false;
        _expanders.Add(expander);
        foreach (var (key, row) in built) _rows[key] = (row, expander);
        _counts.Add((expander, count, section));
        return expander;
    }

    private FrameworkElement BuildRow(InspectorProperty property)
    {
        var inline = property.Type is StyleType.Boolean or StyleType.Color;
        var label = new TextBlock
        {
            Text = property.Label, FontSize = LabelFont, Foreground = EditorResources.Text, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = property.Label
        };
        var badge = BuildBadge(property);
        var reset = BuildReset(property);

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var control = BuildControl(property);
        Grid.SetColumn(label, 0);
        Grid.SetColumn(badge, 2);
        Grid.SetColumn(reset, 3);
        grid.Children.Add(label);
        grid.Children.Add(badge);
        grid.Children.Add(reset);
        if (inline)
        {
            control.Margin = new Thickness(8, 0, 4, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
        }
        else
        {
            control.Margin = new Thickness(0, 4, 0, 0);
            Grid.SetRow(control, 1);
            Grid.SetColumnSpan(control, 4);
        }
        grid.Children.Add(control);
        return grid;
    }

    private FrameworkElement BuildBadge(InspectorProperty property)
    {
        var text = new TextBlock { FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(6, 0, 0, 0), Child = text, VerticalAlignment = VerticalAlignment.Center };

        void Sync()
        {
            var badge = property.Badge;
            pill.Visibility = badge.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            text.Text = badge;
            var modified = property.IsModified;
            text.Foreground = modified ? EditorResources.Accent : EditorResources.Faint;
            pill.Background = modified ? EditorResources.AccentSoft : EditorResources.Soft;
        }
        Sync();
        Watch(property, e => { if (e is nameof(InspectorProperty.Badge) or nameof(InspectorProperty.IsModified)) Sync(); });
        return pill;
    }

    private Button BuildReset(InspectorProperty property)
    {
        var button = new Button { Content = "", ToolTip = "Revenir à la valeur du thème", VerticalAlignment = VerticalAlignment.Center, Foreground = EditorResources.Muted };
        if (EditorResources.StyleOf(this, "RowIconButton") is { } style) button.Style = style;
        if (_model?.Level == InspectorLevel.Global) button.ToolTip = "Valeur par défaut";
        void Sync() => button.Visibility = property.CanReset ? Visibility.Visible : Visibility.Hidden;
        Sync();
        button.Click += (_, _) => property.Reset();
        Watch(property, e => { if (e is nameof(InspectorProperty.CanReset) or nameof(InspectorProperty.IsModified)) Sync(); });
        return button;
    }

    /// <summary>Abonne une mise à jour à la propriété, retirée à la prochaine reconstruction.</summary>
    private void Watch(InspectorProperty property, Action<string?> onChanged)
    {
        PropertyChangedEventHandler handler = (_, e) => onChanged(e.PropertyName);
        property.PropertyChanged += handler;
        _cleanup.Add(() => property.PropertyChanged -= handler);
    }

    private FrameworkElement BuildControl(InspectorProperty property) => property.Type switch
    {
        StyleType.Color => BuildColor(property),
        StyleType.Number => BuildNumber(property),
        StyleType.Boolean => BuildToggle(property),
        StyleType.Choice => BuildChoice(property),
        StyleType.Font => BuildFont(property),
        _ => BuildText(property)
    };

    // ---------- Contrôles par type ----------

    private FrameworkElement BuildColor(InspectorProperty property)
    {
        var swatch = new ColorSwatch { Hex = property.Value as string ?? "#FFFFFFFF" };
        swatch.ToolTip = swatch.Hex;
        if (EditorResources.StyleOf(this, "ColorDot") is { } style) swatch.Style = style;
        var syncing = false;

        var descriptor = DependencyPropertyDescriptor.FromProperty(ColorSwatch.HexProperty, typeof(ColorSwatch));
        EventHandler onUser = (_, _) =>
        {
            swatch.ToolTip = swatch.Hex;
            if (!syncing && swatch.Hex is { } value && !string.Equals(value, property.Value as string, StringComparison.OrdinalIgnoreCase)) property.Set(value);
        };
        descriptor.AddValueChanged(swatch, onUser);
        _cleanup.Add(() => descriptor.RemoveValueChanged(swatch, onUser));

        Watch(property, e =>
        {
            if (e != nameof(InspectorProperty.Value) || property.Value is not string value) return;
            syncing = true;
            swatch.Hex = value;
            syncing = false;
        });
        return swatch;
    }

    private FrameworkElement BuildNumber(InspectorProperty property)
    {
        // Opacité : enregistrée de 0 à 1, affichée et saisie en % (88 %).
        var percent = property.IsPercent;
        var factor = percent ? 100.0 : 1.0;
        var step = (property.Step > 0 ? property.Step : 1) * factor;
        var low = property.Min * factor;
        var high = property.Max * factor;
        var steps = (high - low) / step;
        var syncing = false;
        var value = property.Value is double d ? d * factor : 0;

        var box = new TextBox
        {
            Width = 64, Height = 28, Padding = new Thickness(6, 0, 6, 0), HorizontalContentAlignment = HorizontalAlignment.Right,
            Text = FormatNumber(property, value, percent), VerticalAlignment = VerticalAlignment.Center
        };
        var span = property.Key == "graph.seconds"; // période d'une courbe : « 45 s », « 1 min 30 », saisie « 1m30 », « 1:30 », « 90s »
        if (span) box.Width = 76;
        var unit = new TextBlock
        {
            Text = property.Unit, FontSize = 11.5, Foreground = EditorResources.Muted, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0), MinWidth = 18, Visibility = property.Unit.Length == 0 ? Visibility.Collapsed : Visibility.Visible
        };
        void Unit(double v) { if (span) unit.Text = v > 60 ? "" : "s"; }
        Unit(value);

        Slider? slider = null;
        if (steps is > 0 and <= 500)
        {
            slider = new Slider
            {
                Minimum = low, Maximum = high, SmallChange = step, LargeChange = step * 5,
                Value = Math.Clamp(value, low, high), VerticalAlignment = VerticalAlignment.Center
            };
            slider.ValueChanged += (_, e) =>
            {
                if (syncing) return;
                var snapped = Math.Round(e.NewValue / step) * step;
                box.Text = FormatNumber(property, snapped, percent);
                Unit(snapped);
                property.Set(snapped / factor);
            };
        }

        void Commit()
        {
            if (syncing) return;
            if (span ? InspectorProperty.TryParseSpan(box.Text, out var typed) : TryParse(box.Text, out typed)) property.Set(typed / factor);
            box.Text = FormatNumber(property, property.Value is double now ? now * factor : typed, percent);
            Unit(property.Value is double shown ? shown : typed);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down && (span ? InspectorProperty.TryParseSpan(box.Text, out var current) : TryParse(box.Text, out current)))
            {
                property.Set((current + (e.Key == Key.Up ? step : -step)) / factor);
                box.Text = FormatNumber(property, property.Value is double now ? now * factor : current, percent);
                box.CaretIndex = box.Text.Length;
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => Commit();

        Watch(property, e =>
        {
            if (e != nameof(InspectorProperty.Value) || property.Value is not double now) return;
            syncing = true;
            if (slider is not null) slider.Value = Math.Clamp(now * factor, low, high);
            if (!box.IsKeyboardFocused) box.Text = FormatNumber(property, now * factor, percent);
            Unit(now);
            syncing = false;
        });

        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(unit, Dock.Right);
        DockPanel.SetDock(box, Dock.Right);
        line.Children.Add(unit);
        line.Children.Add(box);
        if (slider is not null)
        {
            slider.Margin = new Thickness(0, 0, 10, 0);
            line.Children.Add(slider);
        }
        else line.HorizontalAlignment = HorizontalAlignment.Right;
        return line;
    }

    private static string FormatNumber(InspectorProperty property, double value, bool percent = false)
    {
        if (property.Key == "graph.seconds") return value > 60 ? InspectorProperty.FormatSpan(value) : Math.Round(value).ToString("0", Fr);
        if (percent) return Math.Round(value, 1).ToString("0.#", Fr);
        var decimals = property.Step is > 0 and < 1 ? Math.Min(3, (int)Math.Ceiling(-Math.Log10(property.Step) - 1e-9)) : 0;
        return Math.Round(value, decimals).ToString("0." + new string('#', decimals), Fr);
    }

    private static bool TryParse(string text, out double value)
    {
        text = text.Trim().Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    private FrameworkElement BuildToggle(InspectorProperty property)
    {
        var toggle = new CheckBox { IsChecked = property.Value is true, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        if (EditorResources.StyleOf(this, "ToggleSwitch") is { } style) toggle.Style = style;
        toggle.Margin = new Thickness(0);
        var syncing = false;
        toggle.Click += (_, _) =>
        {
            if (!syncing) property.Set(toggle.IsChecked == true);
        };
        Watch(property, e =>
        {
            if (e != nameof(InspectorProperty.Value)) return;
            syncing = true;
            toggle.IsChecked = property.Value is true;
            syncing = false;
        });
        return toggle;
    }

    private const double ChipGap = 6;

    private FrameworkElement BuildChoice(InspectorProperty property)
    {
        var syncing = false;
        var choices = property.Choices;
        var compact = choices.Count <= 4 && choices.Sum(c => c.Label.Length) <= 34;

        if (compact)
        {
            var group = "insp-" + Guid.NewGuid().ToString("N");
            var panel = new WrapPanel { Margin = new Thickness(0, 0, 0, -ChipGap) }; // le dernier espacement vertical ne s'ajoute pas à la ligne
            var chips = new List<(RadioButton Chip, string Value)>();
            foreach (var choice in choices)
            {
                var chip = new RadioButton { Content = choice.Label, GroupName = group, IsChecked = choice.Value == property.Value as string };
                if (EditorResources.StyleOf(this, "Chip") is { } style) chip.Style = style;
                chip.Margin = new Thickness(0, 0, ChipGap, ChipGap); // espacement régulier, aussi quand les choix passent à la ligne
                var value = choice.Value;
                chip.Checked += (_, _) =>
                {
                    if (!syncing) property.Set(value);
                };
                chips.Add((chip, value));
                panel.Children.Add(chip);
            }
            Watch(property, e =>
            {
                if (e != nameof(InspectorProperty.Value)) return;
                syncing = true;
                foreach (var (chip, value) in chips) chip.IsChecked = value == property.Value as string;
                syncing = false;
            });
            return panel;
        }

        // Libellés en clair (le gabarit des Paramètres affiche l'élément choisi tel quel) ; la valeur se retrouve par l'indice.
        var combo = new ComboBox { ItemsSource = choices.Select(c => c.Label).ToList(), Height = 28 };
        int IndexOf(object value) => choices.ToList().FindIndex(c => c.Value == value as string);
        combo.SelectedIndex = IndexOf(property.Value);
        combo.SelectionChanged += (_, _) =>
        {
            if (!syncing && combo.SelectedIndex is >= 0 and var index && choices[index].Value != property.Value as string) property.Set(choices[index].Value);
        };
        Watch(property, e =>
        {
            if (e != nameof(InspectorProperty.Value)) return;
            syncing = true;
            combo.SelectedIndex = IndexOf(property.Value);
            syncing = false;
        });
        return combo;
    }

    private FrameworkElement BuildFont(InspectorProperty property)
    {
        var picker = new FontPicker { FontKey = property.Value as string ?? "Segoe UI", ShowImport = false };
        var syncing = false;
        var descriptor = DependencyPropertyDescriptor.FromProperty(FontPicker.FontKeyProperty, typeof(FontPicker));
        EventHandler onUser = (_, _) =>
        {
            if (!syncing && !string.IsNullOrEmpty(picker.FontKey) && picker.FontKey != property.Value as string) property.Set(picker.FontKey);
        };
        descriptor.AddValueChanged(picker, onUser);
        _cleanup.Add(() => descriptor.RemoveValueChanged(picker, onUser));
        Watch(property, e =>
        {
            if (e != nameof(InspectorProperty.Value) || property.Value is not string value) return;
            syncing = true;
            picker.FontKey = value;
            syncing = false;
        });
        return picker;
    }

    private FrameworkElement BuildText(InspectorProperty property)
    {
        var box = new TextBox { Text = property.Value as string ?? "", Height = 28, Padding = new Thickness(8, 0, 8, 0) };
        var syncing = false;
        void Commit()
        {
            if (syncing || box.Text == (property.Value as string ?? "")) return;
            property.Set(box.Text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Commit();
        Watch(property, e =>
        {
            if (e != nameof(InspectorProperty.Value) || box.IsKeyboardFocused) return;
            syncing = true;
            box.Text = property.Value as string ?? "";
            syncing = false;
        });
        if (CanChoose?.Invoke(property.Key) != true) return box;

        var choose = new Button { Content = "Choisir…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 0, 10, 0), Height = 28 };
        choose.Click += (_, _) =>
        {
            if (ChooseValue?.Invoke(property) is { } picked) property.Set(picked);
        };
        DockPanel.SetDock(choose, Dock.Right);
        return new DockPanel { LastChildFill = true, Children = { choose, box } };
    }
}
