using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ComboBox = System.Windows.Controls.ComboBox;
using System.Windows;
using System.Windows.Controls;
using Oxyn.Services;

namespace Oxyn.Controls.Editor;

/// <summary>Une donnée proposée à un bloc : identifiant du capteur, libellé complet (« Groupe · Nom (unité) ») et groupe.</summary>
public sealed record SourceOption(string Id, string Label, string Group);

/// <summary>
/// Choix de la donnée d'un bloc (éditeur de sources porté de l'ancienne page Personnaliser) : la donnée principale, d'autres données
/// (« + Ajouter une autre donnée ») et, dès qu'il y en a deux, le calcul (moyenne, maximum, minimum, somme ou chacune).
/// </summary>
public static class BlockData
{
    /// <summary>Liste des données : celles du module en premier, puis toutes les autres, par groupe et par nom.</summary>
    public static ComboBox SourceCombo(IReadOnlyList<SourceOption> options, string? selected, string? moduleId, double width = 330)
    {
        var combo = new ComboBox { Width = width, IsTextSearchEnabled = true, Height = 28 };
        var group = moduleId is null ? null : BuilderSources.GroupOf(moduleId);
        foreach (var option in options.OrderBy(o => o.Group == group ? 0 : 1).ThenBy(o => o.Group, StringComparer.CurrentCulture)
                     .ThenBy(o => o.Label, StringComparer.CurrentCulture))
            combo.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Id });
        if (selected is { Length: > 0 } && options.All(o => o.Id != selected))
            combo.Items.Insert(0, new ComboBoxItem { Content = $"{selected} (pas encore lue)", Tag = selected });
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == selected)
            ?? (combo.Items.Count > 0 ? combo.Items[0] : null);
        return combo;
    }

    /// <summary>Identifiant de la donnée choisie dans une liste de <see cref="SourceCombo"/>.</summary>
    public static string? SelectedId(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag as string;

    /// <summary>
    /// Éditeur des données d'un bloc. <paramref name="before"/> est appelé juste avant chaque modification (annulation) ; <paramref name="changed"/>
    /// après (le rendu suit) ; <paramref name="rebuild"/> quand la liste des données change de longueur (l'éditeur est refait).
    /// </summary>
    public static FrameworkElement Editor(BuilderBlock block, string? moduleId, Func<IReadOnlyList<SourceOption>> options, Action before, Action changed, Action rebuild)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var list = options();

        var first = SourceCombo(list, block.Source, moduleId);
        first.SelectionChanged += (_, _) =>
        {
            if (SelectedId(first) is { } id && id != block.Source)
            {
                before();
                block.Source = id;
                changed();
            }
        };
        panel.Children.Add(first);

        block.MoreSources ??= new List<string>();
        for (var i = 0; i < block.MoreSources.Count; i++)
        {
            var index = i;
            var combo = SourceCombo(list, block.MoreSources[i], moduleId, 260);
            combo.SelectionChanged += (_, _) =>
            {
                if (SelectedId(combo) is { } id && index < block.MoreSources.Count && id != block.MoreSources[index])
                {
                    before();
                    block.MoreSources[index] = id;
                    changed();
                }
            };
            var remove = new Button { Content = "Retirer", Margin = new Thickness(8, 0, 0, 0) };
            if (Application.Current?.TryFindResource("LinkButton") as Style is { } link) remove.Style = link;
            remove.Click += (_, _) =>
            {
                before();
                block.MoreSources.RemoveAt(index);
                changed();
                rebuild();
            };
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { combo, remove } });
        }

        var add = new Button { Content = "+ Ajouter une autre donnée", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        if (Application.Current?.TryFindResource("LinkButton") as Style is { } addLink) add.Style = addLink;
        add.Click += (_, _) =>
        {
            before();
            block.MoreSources.Add(block.Source ?? "");
            changed();
            rebuild();
        };
        panel.Children.Add(add);

        if (block.MoreSources.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = "Calcul", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4), Foreground = EditorResources.Text });
            var chips = new WrapPanel();
            var group = "combine-" + Guid.NewGuid().ToString("N")[..6];
            foreach (var (key, label) in BuilderBlock.CombineLabels)
            {
                var chip = new RadioButton { Content = label, GroupName = group, IsChecked = key == block.Combine, Margin = new Thickness(0, 0, 6, 4) };
                if (EditorResources.StyleOf(panel, "Chip") is { } style) chip.Style = style;
                var value = key;
                chip.Checked += (_, _) =>
                {
                    if (block.Combine == value) return;
                    before();
                    block.Combine = value;
                    changed();
                };
                chips.Children.Add(chip);
            }
            panel.Children.Add(chips);
            panel.Children.Add(new TextBlock
            {
                Text = "« Chacune » affiche les valeurs côte à côte (lignes, chiffres) ; les jauges et courbes prennent la moyenne.",
                FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Margin = new Thickness(0, 4, 0, 0), Foreground = EditorResources.Muted
            });
        }
        return panel;
    }
}

/// <summary>
/// « + Ajouter » : choix de la forme (anneau, barre, courbe, valeur…) puis de la donnée affichée. Réutilisable dans n'importe quelle fenêtre :
/// <see cref="Confirmed"/> se lève avec la forme et l'identifiant de donnée choisis.
/// </summary>
public sealed class AddBlockPanel : UserControl
{
    private readonly ComboBox _source;
    private readonly TextBlock _sourceLabel;
    private readonly WrapPanel _types;
    private string _type = "Graph";

    public AddBlockPanel(IReadOnlyList<SourceOption> options, string? moduleId)
    {
        EditorResources.Ensure(this);
        _types = new WrapPanel { Margin = new Thickness(0, 6, 0, 12) };
        var group = "add-" + Guid.NewGuid().ToString("N")[..6];
        foreach (var key in BuilderBlock.DataShapes)
        {
            var chip = new RadioButton { Content = BuilderBlock.TypeLabels[key], GroupName = group, IsChecked = key == _type, Margin = new Thickness(0, 0, 6, 6) };
            if (EditorResources.StyleOf(this, "Chip") is { } style) chip.Style = style;
            var value = key;
            chip.Checked += (_, _) => SelectType(value);
            _types.Children.Add(chip);
        }

        _source = BlockData.SourceCombo(options, null, moduleId, 360);
        _source.HorizontalAlignment = HorizontalAlignment.Left;
        _sourceLabel = new TextBlock { Text = "Donnée affichée", FontSize = 12.5, Foreground = EditorResources.Text };

        var cancel = new Button { Content = "Annuler", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button { Content = "Ajouter", Padding = new Thickness(14, 6, 14, 6), IsDefault = true };
        if (EditorResources.StyleOf(this, "PrimaryButton") is { } primary) ok.Style = primary;
        cancel.Click += (_, _) => Cancelled?.Invoke();
        ok.Click += (_, _) => Confirm();

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                new TextBlock { Text = "Ajouter un bloc", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = EditorResources.Text },
                new TextBlock
                {
                    Text = "Une donnée sous la forme de ton choix, par exemple la courbe animée de la température. Le bloc apparaît en haut à gauche : glisse-le à sa place.",
                    FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 4, 0, 10), Foreground = EditorResources.Muted
                },
                new TextBlock { Text = "Forme", FontSize = 12.5, Foreground = EditorResources.Text }, _types,
                _sourceLabel, new Border { Height = 4 }, _source,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { cancel, ok } }
            }
        };
    }

    /// <summary>Forme choisie (« Ring », « Bar », « Graph »…).</summary>
    public string SelectedType => _type;

    /// <summary>Donnée choisie ; null pour un titre.</summary>
    public string? SelectedSource => _type == "Header" ? null : BlockData.SelectedId(_source);

    public event Action<string, string?>? Confirmed;
    public event Action? Cancelled;

    public void SelectType(string type)
    {
        _type = BuilderBlock.DataShapes.Contains(type) ? type : "Graph";
        var needsSource = _type != "Header";
        _source.Visibility = _sourceLabel.Visibility = needsSource ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Confirm() => Confirmed?.Invoke(SelectedType, SelectedSource);
}
