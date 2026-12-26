using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Services;

namespace Oxyn;

// Personnaliser › Contenu › « Disposition et éléments » : 5 dispositions prêtes à l'emploi par module, taille de la carte des dispositions à
// éléments, réaffichage et remise à zéro des éléments. L'ajout d'un élément (forme ET donnée), ses données et son duplicata sont dans
// l'éditeur (calques, « + Ajouter » ; Controls/Editor/WidgetEditor.cs et BlockData.cs).
public partial class SettingsWindow
{
    private DispatcherTimer? _designTimer;
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>
    /// Clic sur un widget du bureau : si une page de personnalisation est déjà affichée, elle passe à ce widget
    /// (sinon rien : on ne veut pas ouvrir les Paramètres à chaque clic).
    /// </summary>
    private void OnWidgetClicked(string id)
    {
        if (!PageCustomize.IsVisible && !PageDock.IsVisible) return;
        if (SelectedModule?.Id == id) return;
        ShowModule(id);
    }

    /// <summary>Applique la disposition modifiée (regroupe les rafales de curseurs) puis remet l'aperçu à jour.</summary>
    private void QueueDesignApply()
    {
        if (_designTimer is null)
        {
            _designTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _designTimer.Tick += (_, _) =>
            {
                _designTimer.Stop();
                CurrentAppearance?.NotifyDesignChanged();
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, RefreshPreviewElements);
            };
        }
        _designTimer.Stop();
        _designTimer.Start();
    }

    /// <summary>Carte « Disposition et éléments » de l'entrée Contenu : dispositions, taille de la carte, réaffichage et remise à zéro.</summary>
    private void BuildDesignEditor()
    {
        DesignHost.Children.Clear();
        if (SelectedModule is not { } module || CurrentAppearance is not { } appearance || module.Id == "searchbar") // pas d'éléments ajoutés sur la barre de recherche
        {
            DesignExpander.Visibility = Visibility.Collapsed;
            return;
        }
        DesignExpander.Visibility = Visibility.Visible;
        var design = appearance.Design;
        var current = design?.Layout ?? ModuleDesign.Classic;

        // Dispositions
        var presets = DesignPresets.For(module.Id);
        if (presets.Count > 1)
        {
            var gallery = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var preset in presets)
            {
                var selected = preset.Id == current;
                var text = new StackPanel { Width = 150 };
                text.Children.Add(new TextBlock { Text = preset.Name, FontWeight = FontWeights.SemiBold, FontSize = 12.5 });
                text.Children.Add(new TextBlock
                {
                    Text = preset.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0),
                    Foreground = (Brush)FindResource("Muted")
                });
                var card = new Border
                {
                    Child = text, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(selected ? 2 : 1), Cursor = System.Windows.Input.Cursors.Hand,
                    BorderBrush = selected ? (Brush)FindResource("UiAccent") : (Brush)FindResource("CardBorder"),
                    Background = (Brush)FindResource("UiHover"), ToolTip = "Appliquer cette disposition"
                };
                card.MouseLeftButtonUp += (_, _) => ApplyDesignPreset(preset);
                gallery.Children.Add(card);
            }
            DesignHost.Children.Add(new SettingRow
            {
                Label = "Disposition",
                Description = "Point de départ : chaque élément se déplace et se règle ensuite dans l'aperçu.",
                Content = gallery, Stacked = true
            });
        }

        // Taille de la carte (dispositions à éléments)
        if (design is { IsClassic: false })
        {
            DesignHost.Children.Add(new SettingRow { Label = "Largeur de la carte", Content = DesignSlider(120, 900, design.Width, v => design.Width = v, "0 px") });
            DesignHost.Children.Add(new SettingRow { Label = "Hauteur de la carte", Content = DesignSlider(60, 700, design.Height, v => design.Height = v, "0 px") });
        }

        // Remise à zéro : tout réafficher, tout réinitialiser
        var show = new Button { Content = "Tout réafficher", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Réaffiche les éléments, textes et boutons masqués" };
        show.Click += (_, _) =>
        {
            appearance.ShowAllElements();
            ShowAllParts(appearance);
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, RefreshPreviewElements);
        };
        var reset = new Button { Content = "Tout réinitialiser", ToolTip = "Remet les positions, tailles et couleurs des éléments à leur état d'origine" };
        reset.Click += (_, _) =>
        {
            _editor?.RecordUndo();
            appearance.ResetLayout();
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, RefreshPreviewElements);
        };
        DesignHost.Children.Add(new SettingRow
        {
            Label = "Éléments", Description = "Masqués, ils se réaffichent ici ou par leur case dans la liste.",
            Content = new WrapPanel { Children = { show, reset } }, Stacked = true
        });
    }

    /// <summary>Réaffiche les textes et les boutons masqués du module (les éléments déplaçables le sont par <c>ShowAllElements</c>).</summary>
    private static void ShowAllParts(ModuleAppearance appearance)
    {
        foreach (var key in appearance.HiddenElementKeys("text:").ToList()) appearance.SetElementValue("text:" + key, "element.hidden", null);
        foreach (var key in appearance.HiddenElementKeys("button:").ToList()) appearance.SetElementValue("button:" + key, "element.hidden", null);
    }

    private FrameworkElement DesignSlider(double min, double max, double value, Action<double> set, string format, double tick = 1)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), IsSnapToTickEnabled = true, TickFrequency = tick };
        var text = new TextBlock { Style = (Style)FindResource("FieldValue"), Text = slider.Value.ToString(format, Fr) };
        slider.ValueChanged += (_, e) =>
        {
            text.Text = e.NewValue.ToString(format, Fr);
            set(e.NewValue);
            QueueDesignApply();
        };
        var dock = new DockPanel { Width = 260 };
        DockPanel.SetDock(text, Dock.Right);
        dock.Children.Add(text);
        dock.Children.Add(slider);
        return dock;
    }

    private void ApplyDesignPreset(DesignPreset preset)
    {
        if (CurrentAppearance is not { } appearance) return;
        if (appearance.Design is { Blocks.Count: > 0 } && System.Windows.MessageBox.Show(this,
                $"Passer à la disposition « {preset.Name} » ? Les éléments actuels seront remplacés.",
                "OXYN", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _editor?.RecordUndo();
        // Les anciens placements des éléments n'ont plus de sens.
        foreach (var key in appearance.Elements.Keys.Concat(appearance.ElementStyles.Keys).Where(k => k.StartsWith("block:")).Distinct().ToList())
        {
            appearance.Elements.Remove(key);
            appearance.ClearElement(key);
        }
        var fresh = preset.Create();
        appearance.Design = fresh.IsEmpty ? null : fresh;
        appearance.NotifyElementsChanged();
        _editor?.SelectFromPreview(Controls.Editor.LayersPanel.CardKey);
        BuildDesignEditor();
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _editor?.SetElements(ElementKeysOf(SelectedModule?.Id ?? ""));
            RefreshPreviewElements();
        });
    }
}
