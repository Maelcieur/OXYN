using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Cursors = System.Windows.Input.Cursors;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>Groupe d'une ligne de la liste : élément du widget, texte ou bouton répété sur plusieurs lignes, élément ajouté.</summary>
public enum LayerGroup { Elements, Shared, Blocks }

/// <summary>
/// Une ligne de la liste : un élément du widget (déplaçable, texte, bouton ou bloc ajouté). <paramref name="Parent"/> : l'élément qui la contient
/// (elle est rangée sous lui). <paramref name="TextKey"/> : le seul texte de l'élément, réglé avec lui.
/// </summary>
public sealed record LayerItem(string Key, string Label, StyleTarget Kind, LayerGroup Group, bool Visible, string? Parent = null, string? TextKey = null,
    bool HasTexts = false, string? KindLabel = null);

/// <summary>
/// Liste de ce qui se règle dans un widget : en haut le widget (« Contenu » : ce qu'il affiche ; « Carte » : son fond et sa taille), puis
/// « Tous les éléments » (style commun) et chaque élément, ses textes rangés sous lui. Une case affiche ou masque chaque élément ;
/// « + Ajouter » crée un bloc. L'hôte fournit la liste
/// (<see cref="SetLayers"/>) et reçoit les événements ; la liste elle-même ne modifie aucun réglage.
/// </summary>
public sealed class LayersPanel : UserControl
{
    /// <summary>Clé de l'entrée fixe « Carte » (réglages du module).</summary>
    public const string CardKey = "@card";

    /// <summary>Clé de l'entrée fixe « Contenu » (réglages de données du module).</summary>
    public const string ContentKey = "@content";

    /// <summary>Clé de l'entrée fixe « Tous les éléments » (style commun à tout le widget).</summary>
    public const string ElementsKey = "@elements";

    /// <summary>Entrée fixe (« Contenu », « Carte » ou « Tous les éléments »), pas un élément.</summary>
    public static bool IsFixed(string? key) => key is CardKey or ContentKey or ElementsKey;

    private static readonly (string Title, LayerGroup Group)[] Groups =
    {
        ("Éléments", LayerGroup.Elements), ("Dans chaque ligne", LayerGroup.Shared), ("Éléments ajoutés", LayerGroup.Blocks)
    };

    private readonly StackPanel _list = new();
    private readonly StackPanel _fixed = new();
    private readonly Dictionary<string, Border> _rows = new(StringComparer.Ordinal);
    private IReadOnlyList<LayerItem> _layers = Array.Empty<LayerItem>();
    private string? _selected;
    private bool _showContent = true;
    private readonly Button _add;

    public LayersPanel()
    {
        EditorResources.Ensure(this);
        Focusable = true;

        var title = new TextBlock { Text = "Widget", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = EditorResources.Text, Margin = new Thickness(4, 0, 0, 8) };
        _add = new Button { Content = "+  Ajouter", Margin = new Thickness(0, 8, 0, 8), Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = EditorResources.Text };
        _add.Click += (_, _) => OpenAddMenu();

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _list };

        var root = new Grid { Margin = new Thickness(12, 12, 8, 8) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(scroll, 1);
        Grid.SetRow(_add, 2);
        root.Children.Add(new StackPanel { Children = { title, _fixed } });
        root.Children.Add(scroll);
        root.Children.Add(_add);
        Content = root;
        MinWidth = 190;
        KeyDown += OnKeyDown;
        Rebuild();
    }

    /// <summary>Élément choisi (clé d'un calque, <see cref="CardKey"/> ou <see cref="ContentKey"/>) ; null = rien.</summary>
    public string? SelectedKey
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            UpdateSelection();
            SelectionChanged?.Invoke(value);
        }
    }

    /// <summary>Affiche l'entrée « Contenu » (faux : le module n'a pas de réglage de données).</summary>
    public bool ShowContent
    {
        get => _showContent;
        set
        {
            if (_showContent == value) return;
            _showContent = value;
            RebuildFixed();
        }
    }

    private bool _showElements = true;

    /// <summary>Affiche « Tous les éléments » (faux : le widget n'a pas de style commun, comme la barre de recherche).</summary>
    public bool ShowElements
    {
        get => _showElements;
        set
        {
            if (_showElements == value) return;
            _showElements = value;
            Rebuild();
        }
    }

    /// <summary>Calques affichés.</summary>
    public IReadOnlyList<LayerItem> Layers => _layers;

    public event Action<string?>? SelectionChanged;

    /// <summary>Case cochée ou décochée : clé du calque, visible.</summary>
    public event Action<string, bool>? VisibilityChanged;

    /// <summary>« + Ajouter » : forme du bloc à créer (« Ring », « Bar », « Graph », « Value », « Big », « Header » ou « Text »).</summary>
    public event Action<string>? AddRequested;

    /// <summary>Touche Suppr sur un bloc ajouté : clé du calque.</summary>
    public event Action<string>? RemoveRequested;

    /// <summary>Remplace la liste des calques (la sélection est conservée si le calque existe encore).</summary>
    public void SetLayers(IEnumerable<LayerItem> layers)
    {
        _layers = layers.ToList();
        Rebuild();
        if (_selected is { } key && !IsFixed(key) && _layers.All(l => l.Key != key))
        {
            _selected = null;
            SelectionChanged?.Invoke(null);
        }
    }

    // ---------- Construction ----------

    private void Rebuild()
    {
        _list.Children.Clear();
        _rows.Clear();
        foreach (var (title, group) in Groups)
        {
            var items = _layers.Where(l => l.Group == group).ToList();
            var all = group == LayerGroup.Elements && _showElements;
            if (items.Count == 0 && !all) continue;
            _list.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = EditorResources.Faint, Margin = new Thickness(6, 8, 0, 4) });
            if (all) _list.Children.Add(BuildFixedRow(ElementsKey, "Tous les éléments", "\uE8B3", "Le style commun à tout le widget : couleurs, polices, jauges, animations"));
            foreach (var layer in items) _list.Children.Add(BuildRow(layer));
        }
        RebuildFixed();
    }

    private void RebuildFixed()
    {
        _fixed.Children.Clear();
        foreach (var key in new[] { CardKey, ContentKey })
            _rows.Remove(key);
        if (_showContent)
            _fixed.Children.Add(BuildFixedRow(ContentKey, "Contenu", "", "Ce que le widget affiche et d'où viennent ses données"));
        _fixed.Children.Add(BuildFixedRow(CardKey, "Carte", "", "Le fond, le contour, l'ombre et la taille du widget"));
        UpdateSelection();
    }

    private FrameworkElement BuildRow(LayerItem layer)
    {
        var check = new CheckBox { IsChecked = layer.Visible, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Afficher ou masquer" };
        check.Template = CheckTemplate();
        var label = new TextBlock
        {
            Text = layer.Label, FontSize = 12.5, Foreground = layer.Visible ? EditorResources.Text : EditorResources.Faint,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var kind = new TextBlock { Text = layer.KindLabel ?? ElementKinds.LabelOf(layer.Kind), FontSize = 10.5, Foreground = EditorResources.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(check, Dock.Left);
        DockPanel.SetDock(kind, Dock.Right);
        var line = new DockPanel { LastChildFill = true, Children = { check, kind, label } };

        var row = new Border { Child = line, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(layer.Parent is null ? 0 : 20, 0, 0, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = layer.Label };
        check.Click += (_, _) =>
        {
            var visible = check.IsChecked == true;
            label.Foreground = visible ? EditorResources.Text : EditorResources.Faint;
            VisibilityChanged?.Invoke(layer.Key, visible);
        };
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && IsInside(source, check)) return;
            Focus();
            SelectedKey = layer.Key;
        };
        row.MouseEnter += (_, _) => { if (_selected != layer.Key) row.Background = EditorResources.Hover; };
        row.MouseLeave += (_, _) => { if (_selected != layer.Key) row.Background = Brushes.Transparent; };
        _rows[layer.Key] = row;
        row.Background = _selected == layer.Key ? EditorResources.AccentSoft : Brushes.Transparent;
        return row;
    }

    private FrameworkElement BuildFixedRow(string key, string label, string glyph, string tip)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Foreground = EditorResources.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var text = new TextBlock { Text = label, FontSize = 12.5, Foreground = EditorResources.Text, VerticalAlignment = VerticalAlignment.Center };
        var row = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, text } },
            Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 2), ToolTip = tip
        };
        row.MouseLeftButtonDown += (_, _) =>
        {
            Focus();
            SelectedKey = key;
        };
        row.MouseEnter += (_, _) => { if (_selected != key) row.Background = EditorResources.Hover; };
        row.MouseLeave += (_, _) => { if (_selected != key) row.Background = Brushes.Transparent; };
        _rows[key] = row;
        return row;
    }

    private void UpdateSelection()
    {
        foreach (var (key, row) in _rows)
        {
            var selected = key == _selected;
            row.Background = selected ? EditorResources.AccentSoft : Brushes.Transparent;
            row.BorderBrush = selected ? EditorResources.Accent : null;
            row.BorderThickness = selected ? new Thickness(2, 0, 0, 0) : new Thickness(0);
        }
    }

    private static bool IsInside(DependencyObject node, DependencyObject ancestor)
    {
        for (DependencyObject? current = node; current is not null; current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    /// <summary>
    /// « + Ajouter » cliqué : si l'hôte écoute cet évènement (il propose alors lui-même le choix de la forme ET de la donnée), le menu des formes
    /// n'est pas ouvert.
    /// </summary>
    public event Action? AddClicked;

    private void OpenAddMenu()
    {
        if (AddClicked is not null)
        {
            AddClicked();
            return;
        }
        var menu = new ContextMenu { PlacementTarget = _add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (type, label) in BuilderBlock.TypeLabels.Where(p => BuilderBlock.DataShapes.Contains(p.Key)))
        {
            var item = new MenuItem { Header = label };
            var captured = type;
            item.Click += (_, _) => AddRequested?.Invoke(captured);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Delete && _selected is { } key && _layers.FirstOrDefault(l => l.Key == key) is { Group: LayerGroup.Blocks })
        {
            RemoveRequested?.Invoke(key);
            e.Handled = true;
        }
        else if (e.Key is Key.Up or Key.Down && Neighbour(e.Key == Key.Down ? 1 : -1) is { } next)
        {
            SelectedKey = next;
            e.Handled = true;
        }
    }

    /// <summary>Ligne voisine dans l'ordre d'affichage (les entrées fixes viennent d'abord).</summary>
    private string? Neighbour(int step)
    {
        var order = new List<string>();
        if (_showContent) order.Add(ContentKey);
        order.Add(CardKey);
        if (_showElements) order.Add(ElementsKey);
        order.AddRange(_layers.OrderBy(l => Array.FindIndex(Groups, g => g.Group == l.Group)).Select(l => l.Key));
        var index = _selected is null ? -1 : order.IndexOf(_selected);
        var target = index + step;
        return target >= 0 && target < order.Count ? order[target] : null;
    }

    // ---------- Case à cocher compacte ----------

    [ThreadStatic] private static ControlTemplate? _checkTemplate;

    private static ControlTemplate CheckTemplate() => _checkTemplate ??= (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
        "<Grid Width='16' Height='16' Background='Transparent'>" +
        "<Border x:Name='Box' CornerRadius='4' BorderThickness='1' BorderBrush='#4E505A' Background='#2A2B31'/>" +
        "<Path x:Name='Tick' Data='M4,8.5 L7,11.5 L12,5' Stroke='White' StrokeThickness='1.8' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>" +
        "</Grid>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsChecked' Value='True'>" +
        "<Setter TargetName='Box' Property='Background' Value='#5B8DEF'/><Setter TargetName='Box' Property='BorderBrush' Value='#5B8DEF'/>" +
        "<Setter TargetName='Tick' Property='Visibility' Value='Visible'/>" +
        "</Trigger>" +
        "</ControlTemplate.Triggers>" +
        "</ControlTemplate>");
}
