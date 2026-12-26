using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn;

// Page Personnaliser (ouverte depuis la page Modules) : un seul éditeur de widget (WidgetEditor : Liste | Aperçu | Inspecteur).
// L'aperçu interactif (SettingsWindow.PreviewPlace.cs) en est l'aperçu ; les cartes de données propres au module
// (ville, ping, courbes, recherche, prix…) forment l'entrée « Contenu » ; tout le reste de l'apparence passe par l'inspecteur.
public partial class SettingsWindow
{
    // ---------- Personnaliser ----------

    private ModuleRow? SelectedModule => ModuleSelector.SelectedItem as ModuleRow;
    private WidgetEditor? _editor;
    private InspectorSources? _sources;
    private string? _lastBackgroundImage;
    private IReadOnlyList<string> _lastElementKeys = Array.Empty<string>();
    private readonly Dictionary<string, double> _baseTextSizes = new();
    private bool _previewRefreshQueued;

    /// <summary>Crée l'éditeur unique et lui confie l'aperçu et les cartes de données, déclarés dans le XAML de la page.</summary>
    private void InitializeCustomizeGroups()
    {
        var editor = _editor = new WidgetEditor { FillPreview = true, DialogOwner = this };
        editor.SourceProvider = () => _widgetManager.DesignValues().Values
            .Select(r => new SourceOption(r.Id, $"{r.Group} · {r.Name} ({r.Unit})", r.Group)).ToList();
        MoveFromParent(CustomizePreviewArea);
        editor.Preview = CustomizePreviewArea;
        MoveFromParent(ContentScroller);
        editor.ContentView = ContentScroller;
        ContentCards.Children.Insert(ContentCards.Children.IndexOf(WeatherCard) + 1, editor.OptionsInspector); // après la ville : sans elle, rien à afficher
        editor.SelectionChanged += _ => RefreshPreviewElements();
        editor.Changed += OnEditorChanged;
        editor.Inspector.CanChoose = key => key is "card.image" or "button.glyph";
        editor.Inspector.ChooseValue = ChooseInspectorValue;
        EditorHost.Content = editor;
    }

    private static void MoveToHost(FrameworkElement element, ContentControl host)
    {
        MoveFromParent(element);
        host.Content = element;
    }

    private static void MoveFromParent(FrameworkElement element)
    {
        if (element.Parent is Panel parent) parent.Children.Remove(element);
        else if (element.Parent is ContentControl contentParent) contentParent.Content = null;
        else if (element.Parent is Decorator decoratorParent) decoratorParent.Child = null;
    }

    /// <summary>Apparence modifiée par la page : celle du bureau ou celle de la Switch, selon la cible choisie.</summary>
    private ModuleAppearance? CurrentAppearance
        => SelectedModule is not { } module ? null
            : _customizeIsland ? IslandLookOf(module.Id).Appearance
            : _customizeSwitch ? SwitchAppearance(module.Id)
            : module.Appearance;

    /// <summary>Carte affichée du module choisi (bureau ou Switch), ou null s'il n'est pas affiché.</summary>
    private ModuleCard? CurrentCard()
        => SelectedModule is not { } module ? null
            : _customizeIsland ? _widgetManager.IslandPreviewCard(module.Id)
            : _customizeSwitch ? _widgetManager.Deck.Screen.CardOf(module.Id)
            : _widgetManager.GetModuleCard(module.Id);

    private IReadOnlyList<string> ElementKeysOf(string id)
        => _customizeIsland ? _widgetManager.IslandPreviewCard(id)?.MovableKeys ?? Array.Empty<string>()
            : _customizeSwitch ? Deck.GetElementKeys(id) : _widgetManager.GetElementKeys(id);

    /// <summary>Clé d'une partie de l'aperçu dans l'éditeur : élément déplaçable, « text:… » ou « button:… ».</summary>
    private static string EditorKeyOf(ModulePreviewPart part) => part.Section switch
    {
        "texts" => StyleAdapters.TextKey(part.Key),
        "buttons" => StyleAdapters.ButtonKey(part.Key),
        _ => part.Key
    };

    private string? SelectedEditorKey => _editor?.SelectedKey;

    private InspectorSources MakeSources(ModuleRow module)
    {
        var config = _widgetManager.Config;
        var onSwitch = _customizeSwitch;
        InspectorSources? self = null;
        self = new InspectorSources
        {
            Theme = _widgetManager.Style,
            Module = CurrentAppearance,
            Desktop = onSwitch || _customizeIsland ? module.Appearance : null,
            ModuleId = module.Id,
            Extra = EditedExtras,
            SensorBars = EditedBars,
            Search = config.SearchBar,
            Config = config,
            BaseTextSize = key => BaseTextSizeOf(key, self!),
            TextLook = key => key.StartsWith("text:", StringComparison.Ordinal) ? TextSizeProbe.LookOf(CurrentCard(), key[5..]) : default,
            LiveCard = CurrentCard
        };
        return self;
    }

    /// <summary>Taille d'origine d'un texte, lue sur l'aperçu une fois par module affiché (avant que sa taille propre ne la modifie).</summary>
    private double? BaseTextSizeOf(string elementKey, InspectorSources sources)
    {
        if (_baseTextSizes.TryGetValue(elementKey, out var known)) return known;
        var size = elementKey.StartsWith("text:", StringComparison.Ordinal) ? TextSizeProbe.Find(CurrentCard(), elementKey[5..], sources) : null;
        if (size is { } found) _baseTextSizes[elementKey] = found;
        return size;
    }

    /// <summary>Relie l'éditeur au module choisi : sources de réglages, éléments déplaçables de la carte ; « Carte » est choisie, l'historique repart.</summary>
    private void BindEditor()
    {
        if (_editor is null || SelectedModule is not { } module) return;
        _baseTextSizes.Clear();
        _sources = MakeSources(module);
        _lastBackgroundImage = _sources.Module?.BackgroundImage;
        _lastElementKeys = ElementKeysOf(module.Id).ToList();
        _editor.Bind(_sources, _lastElementKeys);
    }

    private void ModuleSelector_SelectionChanged(object sender, SelectionChangedEventArgs? e)
    {
        if (_editor is null) return;
        var id = SelectedModule?.Id;
        PrepareIslandTarget();
        ContentCards.DataContext = CurrentAppearance;

        // Cartes de données propres au module (entrée « Contenu » de l'éditeur).
        WeatherCard.Visibility = id is "weather" or "airquality" or "sun" or "moon" ? Visibility.Visible : Visibility.Collapsed;
        SensorBarsCard.Visibility = id == "sensorbars" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "sensorbars") BuildSensorBarsEditor();
        NetworkCard.Visibility = id == "network" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "network") BuildNetworkEditor();
        TemperatureCard.Visibility = id == "temperatures" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "temperatures") BuildTemperatureEditor();
        CalendarCard.Visibility = id == "calendar" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "calendar") BuildCalendarEditor();
        SearchBarCard.Visibility = id == "searchbar" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "searchbar") BuildSearchBarEditor();
        PageEnergy.Visibility = id == "power" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "power") UpdateLifetimeDetails();
        SyncShownChecks();
        BuildDesignEditor();
        BuildAudioDeviceRows();
        BuildAppIconRows();
        BreadcrumbModuleText.Text = SelectedModule?.Label ?? "";
        UpdateSwitchLookControls();

        BindEditor();
        var hasContent = _editor.HasOptions || ContentCards.Children.OfType<UIElement>().Any(c => c is not TextBlock && c != _editor.OptionsInspector && c.Visibility == Visibility.Visible);
        ContentEmptyText.Visibility = hasContent ? Visibility.Collapsed : Visibility.Visible;
        _editor.ContentView = hasContent ? ContentScroller : null;
        // Météo, Lune, Soleil, qualité de l'air : sans ville réglée, l'éditeur s'ouvre directement sur « Contenu », où se trouve le champ de la ville.
        if (hasContent && id is "weather" or "airquality" or "sun" or "moon" && string.IsNullOrWhiteSpace(_widgetManager.Config.Weather.City))
            _editor.SelectedKey = Controls.Editor.LayersPanel.ContentKey;
        RefreshPreviewElements();
    }

    /// <summary>Case « Apparence propre à la Switch » (cible Switch) et boutons qui en dépendent.</summary>
    private void UpdateSwitchLookControls()
    {
        var onSwitch = _customizeSwitch && SelectedModule is not null;
        SwitchOwnLookPanel.Visibility = onSwitch ? Visibility.Visible : Visibility.Collapsed;
        SwitchElementsCard.Visibility = _customizeSwitch && !_editorBorrowed ? Visibility.Visible : Visibility.Collapsed;
        var own = onSwitch && !SwitchAppearance(SelectedModule!.Id).FollowDesktop;
        SwitchOwnLookCheck.IsChecked = own;
        CopyFromDesktopButton.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// « Apparence propre à la Switch » : décochée, les styles viennent du bureau (le module suit le bureau) ; cochée, le module a les siens,
    /// copiés du bureau la première fois. Ses positions et tailles restent toujours propres à la Switch.
    /// </summary>
    private void SwitchOwnLook_Click(object sender, RoutedEventArgs e)
    {
        if (!_customizeSwitch || SelectedModule is not { } module) return;
        SwitchLook.SetOwn(SwitchAppearance(module.Id), module.Appearance, SwitchOwnLookCheck.IsChecked == true);
        ModuleSelector_SelectionChanged(ModuleSelector, null); // les styles s'écrivent désormais ailleurs : l'éditeur est relié de nouveau
        _widgetManager.ApplyDeckAppearance(module.Id);
        ScheduleSave();
    }

    // ---------- Évènements de l'éditeur ----------

    private void OnEditorChanged(string key)
    {
        if (key is "card.image" or "*") CleanBackgroundImage();
        ShowIslandFrameFor(key);
        QueuePreviewRefresh();
        if (_customizeSwitch) SchedulePreviewRefresh();
    }

    /// <summary>Image de fond remplacée ou retirée par l'inspecteur : l'ancienne copie est supprimée (une fois la configuration enregistrée) si plus rien ne l'utilise.</summary>
    private void CleanBackgroundImage()
    {
        var current = _sources?.Module?.BackgroundImage;
        if (string.Equals(current, _lastBackgroundImage, StringComparison.Ordinal)) return;
        var previous = _lastBackgroundImage;
        _lastBackgroundImage = current;
        SaveThenDelete(previous);
    }

    private void QueuePreviewRefresh()
    {
        if (_previewRefreshQueued) return;
        _previewRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _previewRefreshQueued = false;
            RefreshPreviewElements();
            _editor?.RefreshValues(); // couleur et police réelles des textes, une fois la carte redessinée
        });
    }

    /// <summary>Sélecteurs de l'inspecteur : fichier image du fond de carte, icône d'un bouton.</summary>
    private string? ChooseInspectorValue(InspectorProperty property)
    {
        switch (property.Key)
        {
            case "card.image":
            {
                var dialog = new OpenFileDialog
                {
                    Title = "Choisir une image de fond",
                    Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp"
                };
                if (dialog.ShowDialog(this) != true) return null;
                try
                {
                    return BackgroundImageStore.SaveCopy(dialog.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Impossible d'utiliser cette image :\n{ex.Message}", "OXYN");
                    return null;
                }
            }
            case "button.glyph":
            {
                if (_editor?.SelectedKey is not { } key || _sources?.StyleOwner is not { } owner) return null;
                var label = _editor.Layers.Layers.FirstOrDefault(l => l.Key == key)?.Label ?? "Bouton";
                var previous = property.Value as string;
                var pick = IconPicker.Choose(this, label, string.IsNullOrEmpty(previous) ? null : previous, owner.ElementValue(key, "button.textColor") as string);
                if (pick is null) return null;
                if (pick.Color is not null) owner.SetElementValue(key, "button.textColor", pick.Color); // la couleur du symbole est celle du texte du bouton
                if (!string.IsNullOrEmpty(previous) && !IconUsedTwice(previous)) IconPicker.Release(previous, pick.Value);
                return pick.Value;
            }
        }
        return null;
    }

    /// <summary>Icône reprise dans une autre apparence (Switch ou île copiée du bureau) : son fichier doit rester.</summary>
    private bool IconUsedTwice(string path)
    {
        var config = _widgetManager.Config;
        var name = System.IO.Path.GetFileName(path);
        var uses = config.Modules.Values.Concat(config.Deck.Modules.Values).Concat(config.DynamicIsland.Appearances)
            .Count(a => a is not null && System.Text.Json.JsonSerializer.Serialize(a).Contains(name, StringComparison.OrdinalIgnoreCase));
        // Copie de l'île pas encore enregistrée : elle s'ajoute à celle du bureau.
        return uses > (_customizeIsland && SelectedModule is { } module && !_widgetManager.HasIslandLook(module.Id) ? 0 : 1);
    }

    // ---------- Aperçu ----------

    /// <summary>Un clic sur le fond de l'aperçu : l'inspecteur montre la carte du widget.</summary>
    private void PreviewSettings_Click(object sender, RoutedEventArgs e) => _editor?.SelectFromPreview(LayersPanel.CardKey);

    private ModuleCard? _previewWatchedCard;

    /// <summary>Partie de la carte montrée dans l'aperçu (repère de la carte) ; les cadres et la grille sont dans le repère de cette région.</summary>
    private Rect _previewRegion;

    private void OnPreviewDesignRebuilt()
        => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _lastElementKeys = SelectedModule is { } module ? ElementKeysOf(module.Id).ToList() : Array.Empty<string>();
            _editor?.SetElements(_lastElementKeys);
            RefreshPreviewElements();
        });

    private void RefreshPreviewElements()
    {
        PreviewWidgetParts.Children.Clear();
        PreviewWidgetGrid.Children.Clear();
        PreviewWidgetGuides.Children.Clear();
        if (SelectedModule is not { } module)
        {
            PreviewWidgetViewbox.Visibility = Visibility.Collapsed;
            PreviewWidgetEmptyText.Visibility = Visibility.Visible;
            return;
        }

        var card = CurrentCard();
        if (card is not { IsLoaded: true, ActualWidth: > 0, ActualHeight: > 0 })
        {
            PreviewWidgetViewbox.Visibility = Visibility.Collapsed;
            PreviewWidgetEmptyText.Visibility = Visibility.Visible;
            return;
        }

        // Éléments reconstruits après un changement de disposition : l'aperçu se redessine à ce moment-là.
        if (!ReferenceEquals(_previewWatchedCard, card))
        {
            if (_previewWatchedCard is not null) _previewWatchedCard.DesignRebuilt -= OnPreviewDesignRebuilt;
            _previewWatchedCard = card;
            card.DesignRebuilt += OnPreviewDesignRebuilt;
        }

        // Éléments déplaçables apparus ou disparus (disque branché, bloc ajouté) : la liste des calques suit.
        var keys = ElementKeysOf(module.Id);
        if (!keys.SequenceEqual(_lastElementKeys))
        {
            _lastElementKeys = keys.ToList();
            _editor?.SetElements(_lastElementKeys);
        }

        PreviewWidgetEmptyText.Visibility = Visibility.Collapsed;
        PreviewWidgetViewbox.Visibility = Visibility.Visible;
        // Région montrée : la carte entière.
        var region = _previewRegion = new Rect(0, 0, card.ActualWidth, card.ActualHeight);
        PreviewWidgetSurface.Width = region.Width;
        PreviewWidgetSurface.Height = region.Height;
        PreviewWidgetSurface.Background = _customizeIsland ? new System.Windows.Media.SolidColorBrush(ThemeService.Parse(IslandConfig.Background, System.Windows.Media.Colors.Black)) : null;
        // Switch : l'écran est dessiné hors fenêtre, un pinceau sur la carte seule reste vide ; on découpe donc l'écran
        // entier (même pinceau que l'aperçu de la page Switch) à l'emplacement de la carte : rendu identique à la Switch.
        var screen = _widgetManager.Deck.Screen;
        PreviewWidgetSnapshot.Background = _customizeSwitch && card.IsDescendantOf(screen)
            ? PreviewSnapshot.Create(screen, card.TransformToAncestor(screen).TransformBounds(region))
            : PreviewSnapshot.Create(card, region);

        var background = new Button { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Tag = "background" };
        background.Click += PreviewSettings_Click;
        PreviewWidgetParts.Children.Add(background);
        Canvas.SetLeft(background, 0);
        Canvas.SetTop(background, 0);
        background.Width = region.Width;
        background.Height = region.Height;

        // Placement direct : grille, éléments glissables (un clic simple les sélectionne).
        var parts = card.GetPreviewParts().Select(p => p with { Bounds = new Rect(p.Bounds.X - region.X, p.Bounds.Y - region.Y, p.Bounds.Width, p.Bounds.Height) }).ToList();
        if (PlacingElements)
        {
            BuildPlaceHotspots(card, parts);
            return;
        }

        foreach (var part in parts)
        {
            var bounds = part.Bounds;
            bounds.Intersect(new Rect(0, 0, region.Width, region.Height));
            if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2) continue;

            var selected = _editor?.Canonical(EditorKeyOf(part)) == SelectedEditorKey;
            var hotspot = new Button
            {
                Style = (Style)FindResource("PreviewHotspot"),
                Tag = part,
                ToolTip = $"Modifier : {part.Label}",
                BorderBrush = selected ? (Brush)FindResource("UiAccent") : Brushes.Transparent,
                BorderThickness = selected ? new Thickness(2) : new Thickness(1)
            };
            hotspot.Click += PreviewPart_Click;
            PreviewWidgetParts.Children.Add(hotspot);
            Canvas.SetLeft(hotspot, bounds.X);
            Canvas.SetTop(hotspot, bounds.Y);
            hotspot.Width = bounds.Width;
            hotspot.Height = bounds.Height;
        }
    }

    private void PreviewPart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ModulePreviewPart part }) _editor?.SelectFromPreview(EditorKeyOf(part));
    }

    /// <summary>Choisit un élément du widget dans l'éditeur (clic dans l'aperçu de la page Switch, menu).</summary>
    private void SelectEditorElement(string key) => _editor?.SelectFromPreview(key);
}
