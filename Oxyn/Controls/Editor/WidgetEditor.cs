using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Oxyn.Services;
using Oxyn.Services.Styling;

// ====================================================================================================================
// ÉDITEUR UNIQUE D'UN WIDGET : Liste | Aperçu | Inspecteur
//
// La liste de gauche dit OÙ se règle chaque chose, et un réglage n'est qu'à un seul endroit (SettingPlaces.cs) :
//   - « Contenu » : ce que le widget affiche (OptionsInspector, puis les cartes de données de l'hôte) ;
//   - « Carte » : le fond, le contour, l'ombre et la taille du widget ;
//   - « Tous les éléments » : le style commun à tout le widget ;
//   - chaque élément, ses textes et boutons en retrait sous lui ; un élément qui n'est qu'un texte est réglé avec lui, sur une seule ligne.
//
// Intégration, dans l'ordre :
//
//   1. Construire les sources, une fois par widget édité (bureau ou Switch) :
//        var sources = new InspectorSources
//        {
//            Theme = config.Style,                       // StyleValues du thème global
//            Module = appearance,                        // ModuleAppearance du widget édité
//            Desktop = desktopAppearance,                // pour un module de la Switch seulement (sinon null)
//            ModuleId = "cpu",
//            Extra = config.Extra, SensorBars = config.SensorBars, Search = config.Search,   // réglages propres, si le module en a
//            BaseTextSize = key => taille d'origine du texte « text:xxx » (lue dans le XAML), ou null
//        };
//
//   2. Créer l'éditeur et lui donner l'aperçu (n'importe quel UIElement : l'hôte garde PreviewPlace) :
//        var editor = new WidgetEditor();
//        editor.Bind(sources, movableKeys);              // movableKeys = clés Movable de la carte (ModuleCard.MovableElements)
//        editor.Preview = previewHost;
//        editor.ContentView = cartesDeDonnees;           // facultatif : affiché quand « Contenu » est choisi
//
//   3. Brancher les événements :
//        editor.SelectionChanged += key => ...           // clé de l'élément choisi (ou LayersPanel.CardKey / ContentKey, ou null) :
//                                                        // l'hôte surligne le cadre correspondant dans l'aperçu
//        editor.Changed += key => ...                    // une valeur a changé (inspecteur, case des calques, annulation, bloc ajouté) :
//                                                        // l'hôte rafraîchit l'aperçu. Le rendu des cartes suit déjà par les
//                                                        // notifications de ModuleAppearance ; cet événement sert aux aperçus qui ne les suivent pas.
//
//   4. Dans l'aperçu :
//        - un clic sur un élément appelle   editor.SelectFromPreview(key);
//        - avant un glisser ou une molette  editor.RecordUndo("drag:" + key);   (regroupé : un seul pas d'annulation par geste)
//        - après la modification de X, Y     editor.NotifyExternalChange();      (relit les champs, les cases des calques)
//        - quand les éléments de la carte changent (disque branché…)   editor.SetElements(movableKeys);
//
//   5. Annulation : Ctrl+Z / Ctrl+Y (ou Ctrl+Maj+Z) sont gérés par l'éditeur tant que le focus n'est pas dans un champ de saisie ;
//      editor.Undo() / editor.Redo() / editor.CanUndo / editor.CanRedo pour des boutons. L'état annulable est un instantané JSON de
//      ModuleAppearance plus les réglages propres du module (EditorSnapshot) ; la même instance de ModuleAppearance est restaurée.
//
//   6. Thème global (page « Thème ») : un Inspector seul suffit, sans WidgetEditor :
//        inspector.Model = InspectorModel.ForGlobal(new InspectorSources { Theme = config.Style });
//
//   7. Ajouter / supprimer un bloc : editor.AddBlock(type, source) / editor.RemoveBlock(key) (annulables), ou via « + Ajouter » et Suppr.
//
// Intégration dans les Paramètres (Windows/SettingsWindow.Customize.cs) :
//   - editor.FillPreview = true : l'aperçu (un Viewbox) remplit la colonne du milieu ; editor.ShowPreview = false la masque (page Switch,
//     où le widget est déjà montré en grand) ;
//   - editor.SourceProvider fournit les données (capteurs, réseau, disques, FPS) : « + Ajouter » ouvre une boîte « forme ET donnée »
//     (AddBlockPanel), et un bloc choisi montre sous l'inspecteur sa forme, ses données (BlockData.Editor), « Dupliquer » et « Supprimer » ;
//   - editor.Inspector.CanChoose / ChooseValue : sélecteurs de l'hôte (image de fond, icône d'un bouton) ;
//   - Switch : SwitchLook.SetOwn règle « Apparence propre à la Switch » (inverse de FollowDesktop) ; décochée, InspectorSources.Desktop fait
//     écrire les styles dans le module du bureau ;
//   - taille de texte : l'inspecteur affiche des POINTS (× 0,75 de la valeur en DIP enregistrée) ; TextSizeProbe lit la taille d'origine
//     (BaseTextSize) sur l'élément TextPart de l'aperçu.
//
// Limites connues : la largeur et la hauteur ne sont modifiables que pour les blocs ajoutés (un élément d'origine se règle par sa
// position X, Y et sa « Taille de l'élément ») ; un élément d'origine n'a pas de largeur propre. Le glisser pour réordonner les
// calques n'est pas fait. Les réglages de texte, de bouton et de position sont lus par le rendu actuel ; les autres propriétés d'un
// élément (style de jauge, halo…) sont écrites dans ElementStyles et seront suivies par le rendu au fil des étapes suivantes.
// ====================================================================================================================

namespace Oxyn.Controls.Editor;

/// <summary>L'ensemble Calques | Aperçu (fourni par l'hôte) | Inspecteur, avec sélection, annuler et rétablir. Mode d'emploi en tête de ce fichier.</summary>
public sealed class WidgetEditor : UserControl
{
    private readonly LayersPanel _layers = new();
    private readonly Inspector _inspector = new();
    private readonly Inspector _options = new() { Embedded = true };

    /// <summary>Textes réglés sur la ligne de leur élément : « text:title » → « title ».</summary>
    private readonly Dictionary<string, string> _merged = new(StringComparer.Ordinal);
    private readonly ContentPresenter _preview = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
    private readonly Border _contentHost = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _noContent = new() { Text = "Ce widget n'a pas de réglage de données.", Foreground = EditorResources.Muted, FontSize = 12.5, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
    private readonly Grid _inspectorColumn = new();
    private readonly ScrollViewer _previewScroll;
    private readonly ColumnDefinition _previewColumn = new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = MinPreviewWidth };
    private readonly ColumnDefinition _inspectorWidth = new() { Width = new GridLength(InspectorWidth), MinWidth = MinInspectorWidth };
    private readonly Border _extras = new() { Visibility = Visibility.Collapsed, BorderBrush = EditorResources.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 10, 10, 12) };
    private readonly EditorHistory _history;
    private readonly List<string> _movableKeys = new();
    private readonly ColumnDefinition _layersColumn = new() { Width = new GridLength(236), MinWidth = 170 };

    private InspectorSources? _sources;
    private InspectorModel? _model;
    private UIElement? _contentView;
    private string? _selected;
    private bool _writing;

    /// <summary>Largeur de la colonne de droite pour un élément, et pour « Contenu » (des lignes de données plus larges).</summary>
    public const double InspectorWidth = 340, ContentWidth = 470, WideInspectorMax = 900;

    public WidgetEditor()
    {
        EditorResources.Ensure(this);
        SizeChanged += (_, e) => { if (e.WidthChanged) ApplyInspectorWidth(); };
        _history = new EditorHistory(() => EditorSnapshot.Capture(_sources!), snapshot =>
        {
            snapshot.Restore(_sources!);
            AfterRestore();
        });

        var layersHost = new Border { Child = _layers, Background = EditorResources.Panel, BorderBrush = EditorResources.Line, BorderThickness = new Thickness(0, 0, 1, 0) };
        var previewScroll = _previewScroll = new ScrollViewer
        {
            Content = _preview, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = EditorResources.Window
        };
        _inspectorColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _inspectorColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _inspectorColumn.Children.Add(_inspector);
        _contentHost.Child = _noContent;
        _inspectorColumn.Children.Add(_contentHost);
        Grid.SetRow(_extras, 1);
        _inspectorColumn.Children.Add(_extras);
        var inspectorHost = new Border { Child = _inspectorColumn, Background = EditorResources.Panel, BorderBrush = EditorResources.Line, BorderThickness = new Thickness(1, 0, 0, 0) };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(_layersColumn);
        grid.ColumnDefinitions.Add(_previewColumn);
        grid.ColumnDefinitions.Add(_inspectorWidth);
        Grid.SetColumn(previewScroll, 1);
        Grid.SetColumn(inspectorHost, 2);
        grid.Children.Add(layersHost);
        grid.Children.Add(previewScroll);
        grid.Children.Add(inspectorHost);
        Content = grid;

        _layers.SelectionChanged += OnLayerSelected;
        _layers.VisibilityChanged += OnLayerVisibility;
        _layers.AddRequested += type => AddBlock(type);
        _layers.AddClicked += ShowAddDialog;
        _layers.RemoveRequested += RemoveBlock;
        PreviewKeyDown += OnPreviewKeyDown;
        Unloaded += (_, _) => Unhook();
        Loaded += (_, _) => Hook();
    }

    // ---------- API ----------

    public LayersPanel Layers => _layers;
    public Inspector Inspector => _inspector;

    /// <summary>Options du widget (ce qu'il affiche), à placer par l'hôte en tête de sa vue « Contenu ».</summary>
    public Inspector OptionsInspector => _options;

    /// <summary>Le widget choisi a des options à montrer dans « Contenu ».</summary>
    public bool HasOptions => _sources is not null && ModelFor(LayersPanel.ContentKey).Properties.Count > 0;

    /// <summary>Ligne de la liste qui règle cette clé : celle de l'élément pour un texte réglé avec lui.</summary>
    public string? Canonical(string? key) => key is not null && _merged.TryGetValue(key, out var holder) ? holder : key;

    /// <summary>Aperçu du widget, fourni par l'hôte (n'importe quel UIElement).</summary>
    public UIElement? Preview
    {
        get => _preview.Content as UIElement;
        set => _preview.Content = value;
    }

    /// <summary>Contenu de la colonne de droite quand « Contenu » est choisi (cartes de données du module) ; null = aucun réglage de données.</summary>
    public UIElement? ContentView
    {
        get => _contentView;
        set
        {
            _contentView = value;
            _contentHost.Child = value ?? _noContent;
            _layers.ShowContent = value is not null;
        }
    }

    /// <summary>
    /// Vrai : l'aperçu remplit la colonne du milieu (il doit alors se dimensionner tout seul, comme un Viewbox) au lieu d'y défiler
    /// à sa taille naturelle.
    /// </summary>
    public bool FillPreview
    {
        get => _previewScroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled;
        set
        {
            var bars = value ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            _previewScroll.HorizontalScrollBarVisibility = _previewScroll.VerticalScrollBarVisibility = bars;
            _preview.HorizontalAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
            _preview.VerticalAlignment = value ? VerticalAlignment.Stretch : VerticalAlignment.Center;
            _preview.Margin = value ? new Thickness(14, 10, 14, 10) : new Thickness(24);
        }
    }

    /// <summary>Faux : la colonne de l'aperçu est masquée (calques et inspecteur seuls), quand l'hôte montre déjà le widget ailleurs, comme la page Switch.</summary>
    public bool ShowPreview
    {
        get => _previewScroll.Visibility == Visibility.Visible;
        set
        {
            _previewScroll.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _previewColumn.MinWidth = value ? MinPreviewWidth : 0;
            _previewColumn.Width = value ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            ApplyInspectorWidth();
        }
    }

    /// <summary>
    /// Sans aperçu, l'inspecteur prend toute la largeur laissée par les calques (dans la limite de <see cref="WideInspectorMax"/>) au lieu
    /// de garder sa largeur fixe : l'hôte a alors une grande zone sous son propre aperçu, comme la page Switch.
    /// </summary>
    private void ApplyInspectorWidth()
    {
        var content = _selected == LayersPanel.ContentKey;
        var fixedWidth = content ? ContentWidth : InspectorWidth;
        if (ShowPreview)
        {
            // Largeur voulue, mais jamais plus que la place laissée par les calques et un aperçu minimal : sur une fenêtre étroite, la colonne se resserre
            // au lieu de déborder à droite (la partie qui dépassait était coupée : listes, boutons et bords de cartes disparaissaient).
            var room = ActualWidth - _layersColumn.Width.Value - MinPreviewWidth;
            _inspectorWidth.MaxWidth = double.PositiveInfinity;
            _inspectorWidth.Width = new GridLength(ActualWidth > 0 ? Math.Clamp(fixedWidth, MinInspectorWidth, Math.Max(MinInspectorWidth, room)) : fixedWidth);
        }
        else
        {
            // Toute la largeur laissée par les calques : les rubriques se répartissent en colonnes quand elle le permet ; les
            // réglages de données (« Contenu ») gardent une largeur raisonnable, alignés à gauche.
            _inspectorWidth.MinWidth = fixedWidth;
            _inspectorWidth.MaxWidth = double.PositiveInfinity;
            _inspectorWidth.Width = new GridLength(1, GridUnitType.Star);
        }
        _inspector.MaxColumns = ShowPreview ? 1 : 3;
        _contentHost.MaxWidth = ShowPreview ? double.PositiveInfinity : WideInspectorMax;
        _contentHost.HorizontalAlignment = ShowPreview ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        if (ShowPreview) _inspectorWidth.MinWidth = MinInspectorWidth;
    }

    /// <summary>Largeur minimale de l'inspecteur et de l'aperçu : au-dessous, la fenêtre cesse de les resserrer.</summary>
    public const double MinInspectorWidth = 280, MinPreviewWidth = 160;

    /// <summary>
    /// Données proposées à un bloc (capteurs lus, réseau, disques, FPS…), fournies par l'hôte ; sert au choix de la donnée à la création
    /// d'un bloc (« + Ajouter ») et à son éditeur de données. Sans elle, la liste de données est vide.
    /// </summary>
    public Func<IReadOnlyList<SourceOption>>? SourceProvider { get; set; }

    /// <summary>Fenêtre propriétaire de la boîte « Ajouter un bloc » ; par défaut, la fenêtre qui contient l'éditeur.</summary>
    public Window? DialogOwner { get; set; }

    /// <summary>Élément choisi : clé d'un calque, <see cref="LayersPanel.CardKey"/>, <see cref="LayersPanel.ContentKey"/> ou null.</summary>
    public string? SelectedKey
    {
        get => _selected;
        set => _layers.SelectedKey = Canonical(value);
    }

    /// <summary>La sélection a changé (par les calques, l'aperçu ou le code).</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>Une valeur a changé : clé de la propriété, « * » (tout réinitialisé), « visibility », « design » ou « undo ».</summary>
    public event Action<string>? Changed;

    /// <summary>
    /// Lie l'éditeur à un widget : sources, éléments déplaçables de la carte. Choisit « Carte ». L'historique est vidé.
    /// </summary>
    public void Bind(InspectorSources sources, IEnumerable<string>? movableKeys = null)
    {
        if (sources.Module is null) throw new ArgumentException("Un module est requis.", nameof(sources));
        Unhook();
        _sources = sources;
        _history.Clear();
        _movableKeys.Clear();
        if (movableKeys is not null) _movableKeys.AddRange(movableKeys.Distinct());
        RebuildLayers();
        if (IsLoaded) Hook();
        _selected = null;
        _layers.SelectedKey = null;
        _layers.SelectedKey = LayersPanel.CardKey;
    }

    /// <summary>Les éléments déplaçables de la carte ont changé : la liste des calques est refaite.</summary>
    public void SetElements(IEnumerable<string> movableKeys)
    {
        _movableKeys.Clear();
        _movableKeys.AddRange(movableKeys.Distinct());
        RebuildLayers();
    }

    /// <summary>Choix fait dans l'aperçu (clic sur un élément) : même effet qu'un clic dans les calques.</summary>
    public void SelectFromPreview(string? key) => _layers.SelectedKey = Canonical(key);

    /// <summary>
    /// Choisit la ligne qui porte ce réglage et renvoie sa ligne dans l'inspecteur (à faire défiler) ; null si le réglage est la case d'un élément
    /// ou si le widget ne l'a pas (<paramref name="found"/> le dit).
    /// </summary>
    public FrameworkElement? Reveal(StyleProperty property, out bool found)
    {
        found = false;
        if (_sources is null) return null;
        var place = SettingPlaces.ElementOf(property.Key) is { } element && property.Module is not null && _layers.Layers.Any(l => l.Key == element) ? element : null;
        if (place is null)
        {
            var fixedKeys = new[] { LayersPanel.CardKey, LayersPanel.ContentKey, LayersPanel.ElementsKey };
            place = fixedKeys.Concat(_layers.Layers.Select(l => l.Key)).FirstOrDefault(key => ModelFor(key).Properties.Any(p => p.Key == property.Key));
        }
        if (place is null) return null;
        found = true;
        _layers.SelectedKey = place;
        return (place == LayersPanel.ContentKey ? _options : _inspector).RevealRow(property.Key);
    }

    /// <summary>Relit les valeurs affichées (l'aperçu vient d'être redessiné : couleur et police réelles des textes).</summary>
    public void RefreshValues() => _model?.Refresh();

    /// <summary>L'hôte a modifié le widget (X, Y glissés dans l'aperçu…) : les champs et les cases des calques sont relus.</summary>
    public void NotifyExternalChange()
    {
        _model?.Refresh();
        _inspector.Refresh();
        _options.Refresh();
        RefreshLayerVisibility();
    }

    /// <summary>À appeler juste avant une modification faite par l'hôte pour qu'elle soit annulable ; une clé regroupe les appels d'un même geste.</summary>
    public void RecordUndo(string? coalesceKey = null)
    {
        if (_sources is not null) _history.Record(coalesceKey);
    }

    public bool Undo() => _sources is not null && _history.Undo();

    public bool Redo() => _sources is not null && _history.Redo();

    // ---------- Blocs ajoutés ----------

    /// <summary>Crée un bloc (annulable) ; la disposition d'origine ne change pas, le bloc se pose par-dessus. Renvoie le bloc, choisi dans les calques.</summary>
    public BuilderBlock AddBlock(string type, string? source = null)
    {
        var module = _sources?.Module ?? throw new InvalidOperationException("Éditeur non lié à un widget.");
        _history.Record();
        var design = module.Design ?? new ModuleDesign();
        var (w, h) = BuilderBlock.DefaultSize(type);
        var block = new BuilderBlock
        {
            Type = type, Width = w, Height = h, X = 8, Y = 8,
            Source = type == "Header" ? null : source,
            Label = type == "Header" ? "Titre" : null,
            Text = type == "Text" ? "{valeur}" : null,
            FontSize = type == "Big" ? 16 : 13
        };
        if (!design.IsClassic)
        {
            block.Y = design.Blocks.Count == 0 ? 8 : design.Blocks.Max(b => b.Y + b.Height) + 8;
            if (block.Y + h > design.Height) design.Height = Math.Min(700, block.Y + h + 10);
        }
        design.Blocks.Add(block);
        module.Design = design;
        module.NotifyDesignChanged();
        RebuildLayers();
        _layers.SelectedKey = "block:" + block.Id;
        Changed?.Invoke("design");
        return block;
    }

    /// <summary>
    /// Duplique un bloc ajouté (annulable) : même forme, mêmes données, mêmes réglages de style, décalé de 12 px. La copie est choisie.
    /// Renvoie null si <paramref name="key"/> n'est pas un bloc.
    /// </summary>
    public BuilderBlock? DuplicateBlock(string key)
    {
        var module = _sources?.Module;
        if (module?.Design is not { } design || ElementKinds.BlockOf(module, key) is not { } block) return null;
        _history.Record();
        var copy = block.Copy();
        copy.Id = Guid.NewGuid().ToString("N")[..8];
        copy.X += 12;
        copy.Y += 12;
        design.Blocks.Add(copy);
        var newKey = "block:" + copy.Id;
        var owner = _sources!.StyleOwner ?? module;
        if (owner.ElementStyles.TryGetValue(key, out var styles) && styles is not null)
        {
            owner.ElementStyles[newKey] = styles.Clone();
            owner.NotifyElementStylesChanged();
        }
        module.NotifyDesignChanged();
        RebuildLayers();
        _layers.SelectedKey = newKey;
        Changed?.Invoke("design");
        return copy;
    }

    /// <summary>Ouvre la boîte « Ajouter un bloc » : choix de la forme ET de la donnée, puis <see cref="AddBlock"/>.</summary>
    public void ShowAddDialog()
    {
        if (_sources?.Module is null) return;
        var panel = new AddBlockPanel(SourceProvider?.Invoke() ?? Array.Empty<SourceOption>(), _sources.ModuleId);
        var window = new Window
        {
            Title = "Ajouter un bloc", Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = EditorResources.Panel,
            Owner = DialogOwner ?? Window.GetWindow(this)
        };
        panel.Confirmed += (type, source) =>
        {
            window.DialogResult = true;
            AddBlock(type, source);
        };
        panel.Cancelled += () => window.DialogResult = false;
        window.ShowDialog();
    }

    /// <summary>Supprime un bloc ajouté (« block:Id », annulable) ; « Carte » est alors choisie.</summary>
    public void RemoveBlock(string key)
    {
        var module = _sources?.Module;
        if (module?.Design is not { } design || ElementKinds.BlockOf(module, key) is not { } block) return;
        _history.Record();
        design.Blocks.Remove(block);
        module.Elements.Remove(key);
        module.ClearElement(key);
        if (design.IsEmpty) module.Design = null;
        module.NotifyDesignChanged();
        module.NotifyElementsChanged();
        RebuildLayers();
        _layers.SelectedKey = LayersPanel.CardKey;
        Changed?.Invoke("design");
    }

    // ---------- Sélection et inspecteur ----------

    private void OnLayerSelected(string? key)
    {
        _selected = key;
        ShowSelection();
        SelectionChanged?.Invoke(key);
    }

    private void ShowSelection()
    {
        if (_model is not null)
        {
            _model.Changing -= OnChanging;
            _model.Changed -= OnChanged;
        }
        _model = null;

        var content = _selected == LayersPanel.ContentKey;
        _contentHost.Visibility = content ? Visibility.Visible : Visibility.Collapsed;
        ApplyInspectorWidth();
        _inspector.Visibility = content ? Visibility.Collapsed : Visibility.Visible;
        if (_sources is null || _selected is null)
        {
            _inspector.Model = _options.Model = null;
            UpdateExtras();
            return;
        }

        _model = ModelFor(_selected);
        _model.Changing += OnChanging;
        _model.Changed += OnChanged;
        _inspector.Model = content ? null : _model;
        _options.Model = content && _model.Properties.Count > 0 ? _model : null;
        _options.Visibility = _options.Model is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateExtras();
    }

    /// <summary>Réglages d'une ligne de la liste (entrée fixe ou élément).</summary>
    private InspectorModel ModelFor(string key)
    {
        var sources = _sources!;
        if (LayersPanel.IsFixed(key))
        {
            var (scope, title) = key switch
            {
                LayersPanel.ContentKey => (ModuleScope.Content, "Contenu"),
                LayersPanel.ElementsKey => (ModuleScope.Elements, "Tous les éléments"),
                _ => (ModuleScope.Card, "Carte")
            };
            var model = InspectorModel.ForModule(sources, scope, _layers.Layers.Select(l => l.Key).ToHashSet(StringComparer.Ordinal));
            model.Title = title;
            return model;
        }
        var layer = _layers.Layers.FirstOrDefault(l => l.Key == key);
        var element = InspectorModel.ForElement(sources, key, layer?.TextKey, layer?.HasTexts == true);
        element.Title = layer?.Label ?? key;
        element.Subtitle = layer switch
        {
            { Group: LayerGroup.Shared } => "Réglé partout où il apparaît dans le widget",
            { Parent: { } parent } => $"{layer.KindLabel} de « {_layers.Layers.FirstOrDefault(l => l.Key == parent)?.Label} »",
            _ => layer?.KindLabel
        };
        return element;
    }

    // ---------- Réglages propres à un bloc (sous l'inspecteur) : forme, données, libellé, duplication ----------

    private void UpdateExtras()
    {
        _extras.Child = null;
        _extras.Visibility = Visibility.Collapsed;
        if (_sources?.Module is not { } module || _selected is null || ElementKinds.BlockOf(module, _selected) is not { } block) return;

        var key = _selected;
        void Before(string what) => _history.Record(what + "|" + key);
        void Touched()
        {
            module.NotifyDesignChanged();
            Changed?.Invoke("design");
        }

        var stack = new StackPanel();
        TextBlock Title(string text) => new() { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = EditorResources.Text, Margin = new Thickness(0, 8, 0, 4) };

        // Forme
        stack.Children.Add(Title("Forme"));
        var shapes = BuilderBlock.DataShapes;
        var form = new ComboBox { ItemsSource = shapes.Select(t => BuilderBlock.TypeLabels[t]).ToList(), Height = 28, SelectedIndex = shapes.ToList().IndexOf(block.Type) };
        form.SelectionChanged += (_, _) =>
        {
            var type = shapes.ElementAtOrDefault(form.SelectedIndex);
            if (type is null || type == block.Type) return;
            Before("block-type");
            block.Type = type;
            (block.Width, block.Height) = BuilderBlock.DefaultSize(type);
            RebuildLayers();
            ShowSelection();
            Touched();
        };
        stack.Children.Add(form);

        // Données
        if (block.Type != "Header")
        {
            stack.Children.Add(Title("Données"));
            stack.Children.Add(BlockData.Editor(block, _sources.ModuleId, () => SourceProvider?.Invoke() ?? Array.Empty<SourceOption>(),
                () => Before("block-data"), Touched, UpdateExtras));
        }

        // Sous-titre d'un titre
        if (block.Type == "Header")
        {
            stack.Children.Add(Title("Sous-titre"));
            var sub = new TextBox { Text = block.Text ?? "", Height = 28, Padding = new Thickness(8, 0, 8, 0), ToolTip = "À droite du titre (ex. nom du matériel)" };
            sub.LostFocus += (_, _) =>
            {
                if ((block.Text ?? "") == sub.Text) return;
                Before("block-subtitle");
                block.Text = sub.Text;
                Touched();
            };
            stack.Children.Add(sub);
        }

        // Libellé affiché
        if (block.Type is "Ring" or "Bar" or "Graph" or "Big")
        {
            var show = new CheckBox { IsChecked = block.ShowLabel, Content = "Afficher le libellé", Margin = new Thickness(0, 10, 0, 0), Foreground = EditorResources.Text };
            show.Click += (_, _) =>
            {
                Before("block-label");
                block.ShowLabel = show.IsChecked == true;
                Touched();
            };
            stack.Children.Add(show);
        }

        // Actions
        var duplicate = new Button { Content = "Dupliquer", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Copie ce bloc, avec ses données et ses réglages" };
        duplicate.Click += (_, _) => DuplicateBlock(key);
        var remove = new Button { Content = "Supprimer", Padding = new Thickness(12, 5, 12, 5), ToolTip = "Supprime ce bloc (touche Suppr dans la liste)" };
        remove.Click += (_, _) => RemoveBlock(key);
        stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { duplicate, remove } });

        _extras.Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300 };
        _extras.Visibility = Visibility.Visible;
    }

    private void OnChanging(string key)
    {
        _writing = true;
        // Une série de modifications de la même propriété (curseur glissé) ne forme qu'un pas d'annulation.
        _history.Record(_selected + "|" + key);
    }

    private void OnChanged(string key)
    {
        _writing = false;
        if (key == "*") RefreshLayerVisibility();
        Changed?.Invoke(key);
        // Un réglage qui change les éléments du widget (style de l'horloge, disposition du lecteur…) change aussi les paramètres qui
        // ont un sens : l'inspecteur est refait une fois la modification terminée.
        if (_model is not null && StructuralKeys.Contains(key))
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (_model is null || _sources is null) return;
                RebuildLayers();
                ShowSelection();
            }));
    }

    /// <summary>Réglages propres d'un module qui ajoutent ou retirent des éléments (donc des familles) dans le widget.</summary>
    private static readonly HashSet<string> StructuralKeys = new(StringComparer.Ordinal)
    {
        "clock.style", "media.layout", "media.progress", "disk.style", "volume.style", "visualizer.style", "air.shape", "air.curve",
        "weather.hourly", "weather.rain", "weather.days", "calendar.upcoming", "calendar.layout", "calendar.weekNumbers", "card.autoSize", "*"
    };

    // ---------- Calques ----------

    private void RebuildLayers()
    {
        _merged.Clear();
        if (_sources?.Module is not { } module)
        {
            _layers.SetLayers(Array.Empty<LayerItem>());
            return;
        }
        var id = _sources.ModuleId;
        var families = _sources.ResolveFamilies();
        // Un élément qu'une option éteint reste dans la liste : c'est là qu'on le rallume.
        var elements = _movableKeys.Where(k => !k.StartsWith("block:", StringComparison.Ordinal)).Union(SettingPlaces.FlaggedElements(id)).ToList();

        // Textes et boutons : rangés sous l'élément qui les contient, ou à part s'ils se répètent dans plusieurs (une ligne par disque).
        var children = new Dictionary<string, List<LayerItem>>(StringComparer.Ordinal);
        var apart = new List<LayerItem>();
        var withTexts = new HashSet<string>(StringComparer.Ordinal);
        void Place(string key, string label, StyleTarget kind, string kindLabel)
        {
            var holders = families?.HoldersOf(key).Where(elements.Contains).ToList() ?? new List<string>();
            if (holders.Count == 0 && SettingPlaces.HolderOf(id, key) is { } usual && elements.Contains(usual)) holders.Add(usual);
            if (holders.Count == 0 && families is not null && SettingPlaces.HasTextsPerStyle(id)) return;
            if (kind == StyleTarget.Texte) withTexts.UnionWith(holders);
            var item = new LayerItem(key, label, kind, LayerGroup.Elements, true, KindLabel: kindLabel);
            if (holders.Count == 1 && !holders[0].StartsWith("drive:", StringComparison.Ordinal))
            {
                if (!children.TryGetValue(holders[0], out var list)) children[holders[0]] = list = new List<LayerItem>();
                list.Add(item with { Parent = holders[0] });
            }
            else apart.Add(holders.Count > 0 ? item with { Group = LayerGroup.Shared } : item);
        }
        if (id is not null && TextPart.ByModule.TryGetValue(id, out var texts))
            foreach (var info in texts) Place(StyleAdapters.TextKey(info.Key), info.Label, StyleTarget.Texte, "Texte");
        if (id is not null && ButtonPart.ByModule.TryGetValue(id, out var buttons))
            foreach (var info in buttons) Place(StyleAdapters.ButtonKey(info.Key), info.Label, StyleTarget.Bouton, "Bouton");

        var items = new List<LayerItem>();
        foreach (var key in elements)
        {
            var own = families is not null && families.Knows(key) ? families.OfElement(key) : ElementFamily.None;
            var kind = ElementKinds.Of(id, key, module);
            var item = new LayerItem(key, Movable.LabelFor(key, id), kind, LayerGroup.Elements, true, HasTexts: withTexts.Contains(key), KindLabel: KindLabelOf(own, kind));
            var inside = children.GetValueOrDefault(key);
            if (inside is [{ Kind: StyleTarget.Texte } text] && (own & ~(ElementFamily.Text | ElementFamily.Accent | ElementFamily.Zone)) == 0)
            {
                // L'élément n'est que ce texte : une seule ligne pour sa place et son écriture.
                _merged[text.Key] = key;
                items.Add(item with { TextKey = text.Key, HasTexts = false, KindLabel = "Texte" });
                continue;
            }
            items.Add(item);
            if (inside is not null) items.AddRange(inside);
        }
        items.AddRange(apart);
        if (module.Design?.Blocks is { } blocks)
            foreach (var block in blocks)
                items.Add(new LayerItem("block:" + block.Id, BlockTitle(block), ElementKinds.OfBlock(block.Type), LayerGroup.Blocks, true));

        var selected = _selected;
        _layers.SetLayers(items.Select(i => i with { Visible = LayerVisible(i) }));
        _layers.ShowElements = ModelFor(LayersPanel.ElementsKey).Properties.Count > 0;
        // Un texte peut rejoindre la ligne de son élément (ou l'inverse) quand le widget change : la sélection le suit.
        if (selected is not null && _layers.SelectedKey is null && Canonical(selected) is { } moved && items.Any(i => i.Key == moved)) _layers.SelectedKey = moved;
    }

    /// <summary>Type affiché à droite du nom, d'après ce que l'élément contient vraiment.</summary>
    private static string KindLabelOf(ElementFamily family, StyleTarget kind)
    {
        bool Has(ElementFamily wanted) => (family & wanted) != 0;
        return Has(ElementFamily.Gauge) ? "Jauge"
            : kind is StyleTarget.Liste or StyleTarget.Image ? ElementKinds.LabelOf(kind)
            : Has(ElementFamily.Bar | ElementFamily.TimeBar) ? "Barre"
            : Has(ElementFamily.Curve) ? "Courbe"
            : family == ElementFamily.None ? ElementKinds.LabelOf(kind)
            : (family & ~(ElementFamily.Text | ElementFamily.Accent | ElementFamily.Zone)) == 0 ? "Texte"
            : kind == StyleTarget.Texte ? "Élément" : ElementKinds.LabelOf(kind);
    }

    private void RefreshLayerVisibility()
    {
        if (_sources is null) return;
        var updated = _layers.Layers.Select(l => l with { Visible = LayerVisible(l) }).ToList();
        if (updated.Zip(_layers.Layers).Any(pair => pair.First.Visible != pair.Second.Visible)) _layers.SetLayers(updated);
    }

    /// <summary>Affiché : ni masqué (lui ou son texte), ni éteint par l'option du widget qui le commande.</summary>
    private bool LayerVisible(LayerItem layer)
        => _sources is { Module: { } module } s
           && !new[] { layer.Key, layer.TextKey }.OfType<string>().Any(k => s.Resolver.Get<bool>("element.hidden", module, k, s.Desktop))
           && FlagValue(layer.Key) != false;

    /// <summary>Option « afficher » du widget qui commande cet élément (« Midi solaire ») ; null s'il n'en a pas.</summary>
    private bool? FlagValue(string key)
        => SettingPlaces.FlagOf(_sources?.ModuleId, key) is { } flag && SpecificAccessors.ForModule(flag, _sources!) is { } accessor
            ? accessor.Read(_sources!, null) as bool? ?? StyleCatalog.Get(flag).Default as bool?
            : null;

    private string BlockTitle(BuilderBlock block)
    {
        var form = BuilderBlock.TypeLabels.GetValueOrDefault(block.Type, block.Type);
        var title = string.IsNullOrWhiteSpace(block.Label) ? form : $"{form} · {block.Label}";
        return title;
    }

    private void OnLayerVisibility(string key, bool visible)
    {
        if (_sources?.StyleOwner is not { } owner) return;
        _history.Record("visibility|" + key);
        _writing = true;
        // Les options d'un widget sont communes au bureau et à la Switch : y masquer un élément ne doit pas l'éteindre aussi sur le bureau.
        var shared = _sources.Desktop is not null && _sources.Extra is not null && ReferenceEquals(_sources.Extra, _sources.Config?.WidgetExtras);
        var flag = FlagValue(key);
        if (flag is not null && (visible ? flag == false : !shared))
            SpecificAccessors.ForModule(SettingPlaces.FlagOf(_sources.ModuleId, key)!, _sources)!.Write(_sources, null, visible);
        var hide = !visible && (flag is null || shared);
        owner.SetElementValue(key, "element.hidden", hide ? true : null);
        if (visible && _layers.Layers.FirstOrDefault(l => l.Key == key)?.TextKey is { } text) owner.SetElementValue(text, "element.hidden", null);
        _writing = false;
        _model?.Refresh();
        RefreshLayerVisibility();
        Changed?.Invoke("visibility");
    }

    // ---------- Annuler / rétablir et suivi des changements ----------

    private void AfterRestore()
    {
        RebuildLayers();
        if (_selected is null || _selected is { } key && !LayersPanel.IsFixed(key) && _layers.Layers.All(l => l.Key != key))
            _layers.SelectedKey = LayersPanel.CardKey;
        else ShowSelection(); // les blocs ont pu être remplacés : le modèle est refait
        Changed?.Invoke("undo");
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || Keyboard.FocusedElement is TextBox) return;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Z && !shift) Undo();
        else if (e.Key == Key.Y || e.Key == Key.Z && shift) Redo();
        else return;
        e.Handled = true;
    }

    private void Hook()
    {
        if (_sources?.Module is { } module) module.PropertyChanged += OnAppearanceChanged;
        if (_sources?.Desktop is { } desktop) desktop.PropertyChanged += OnAppearanceChanged;
    }

    private void Unhook()
    {
        if (_sources?.Module is { } module) module.PropertyChanged -= OnAppearanceChanged;
        if (_sources?.Desktop is { } desktop) desktop.PropertyChanged -= OnAppearanceChanged;
    }

    /// <summary>Le widget a changé ailleurs (Paramètres, bureau, profil) : l'inspecteur et les calques se remettent à jour.</summary>
    private void OnAppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_writing) return;
        NotifyExternalChange();
    }
}
