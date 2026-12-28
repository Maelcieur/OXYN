using System.Windows;
using System.Windows.Controls;
using Oxyn.Controls;
using Oxyn.Interop;
using Oxyn.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

// Page « Île » : forme, indicateurs, pages, comportement et couleurs. Chaque réglage agit tout de suite sur la vraie île ; WidgetManager enregistre.
public partial class SettingsWindow
{
    private IslandSettings IslandConfig => _widgetManager.Config.DynamicIsland;

    private readonly Dictionary<string, StackPanel> _islandZones = new();
    private StackPanel _islandPagesPanel = null!;
    private CheckBox _islandPreviewCheck = null!;
    private IslandPage? _islandOpenPage;
    private ComboBox _islandPlayer = null!;
    private StackPanel _islandOutputs = null!;
    private ComboBox _islandBars = null!;

    /// <summary>Construit la page ; appelée avant InitCollapsibleSections, qui rend les titres de section repliables.</summary>
    private void InitIslandPage()
    {
        var s = IslandConfig;
        var root = IslandRoot;

        root.Children.Add(new TextBlock { Text = "Île", Style = (Style)FindResource("PageTitle") });
        root.Children.Add(new TextBlock
        {
            Text = "Une barre en haut de l'écran : repliée, elle montre l'heure et les données choisies ; dépliée, elle ouvre tes pages (musique, commandes, recherche, widgets).",
            Style = (Style)FindResource("PageSubtitle")
        });

        _islandPreviewCheck = IslandToggle(false, on => _widgetManager.SetIslandPreview(on));
        IslandSection("Général",
            IslandRow("Afficher l'île", null, IslandToggle(s.Enabled, v => s.Enabled = v)),
            IslandRow("Garder l'île ouverte pendant le réglage", "Pour voir les changements de l'île dépliée ; s'arrête en quittant cette page.", _islandPreviewCheck),
            IslandRow("Forme", "L'encoche est collée au bord, avec des coins extérieurs creux.", IslandChoice(s.Shape, v => s.Shape = v, (IslandSettings.Notch, "Encoche"), (IslandSettings.Floating, "Flottante"))),
            IslandRow("Écran", null, IslandScreens()),
            IslandRow("Décalage horizontal", null, IslandSlider(-1000, 1000, s.OffsetX, v => s.OffsetX = v, "0 px", 5)),
            IslandRow("Distance du bord", "Forme flottante seulement.", IslandSlider(0, 200, s.OffsetY, v => s.OffsetY = v, "0 px")),
            IslandRow("Toujours devant les fenêtres", "Désactivé : derrière les fenêtres, comme les widgets.", IslandToggle(s.Topmost, v => s.Topmost = v)),
            IslandRow("Cacher pendant un jeu ou une vidéo en plein écran", null, IslandToggle(s.HideInFullscreen, v => s.HideInFullscreen = v)));

        IslandSection("Île repliée",
            IslandZone("À gauche", s.Left, "left"),
            IslandZone("Au milieu", s.Center, "center"),
            IslandZone("À droite", s.Right, "right"),
            IslandRow("Taille des icônes et des valeurs", "Île repliée et dépliée.", IslandSlider(70, 160, s.IndicatorScale * 100, v => s.IndicatorScale = v / 100, "0 '%'", 5)),
            IslandRow("Pochette", "« Comme le widget » reprend le disque ou la pochette de Lecture en cours.", IslandLayouts(s.CoverStyle, v => s.CoverStyle = v)),
            IslandRow("Hauteur", null, IslandSlider(24, 64, s.Height, v => s.Height = v, "0 px")));

        _islandPagesPanel = new StackPanel();
        var addPage = new Button { Content = "Ajouter une page", HorizontalAlignment = HorizontalAlignment.Left };
        addPage.Click += (_, _) => IslandUi.PickIcon(addPage, null, icon =>
        {
            s.Pages.Add(_islandOpenPage = new IslandPage { Name = icon.Name, Glyph = icon.Glyph });
            IslandPagesEdited();
        });
        var resetPages = new Button { Content = "Pages d'origine", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Remplace toutes les pages par celles d'origine" };
        resetPages.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Remplacer toutes les pages de l'île par celles d'origine ?", "OXYN", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            s.Pages = IslandSettings.DefaultPages();
            _islandOpenPage = null;
            IslandPagesEdited();
        };
        var showStatus = IslandToggle(s.ShowStatus, v => s.ShowStatus = v);
        IslandSection("Pages",
            IslandRow("Petites icônes avec valeurs", "Rangée sous les onglets de l'île dépliée. Sa composition se choisit juste en dessous.", showStatus),
            IslandZone("Icônes et valeurs sous les onglets", s.Status, "status"),
            _islandPagesPanel,
            IslandBlock(new StackPanel { Orientation = Orientation.Horizontal, Children = { addPage, resetPages } }),
            IslandRow("Lecteur de musique", "Forme du lecteur dans l'île.", _islandPlayer = IslandLayouts(s.PlayerLayout, v => s.PlayerLayout = v)),
            IslandRow("Style des barres", "Volume général, luminosité et volume des applications dans l'île ; aussi au clic droit sur une barre de l'île. Celui du widget se choisit dans Personnaliser › Volume par application.",
                _islandBars = IslandChoice(s.BarStyle, v => s.BarStyle = v, Controls.VolumeControl.HorizontalShapes.ToArray())),
            IslandRow("Largeur dépliée", null, IslandSlider(320, 900, s.Width, v => s.Width = v, "0 px", 10)),
            IslandRow("Taille des widgets", "Rangement automatique. Pour placer et agrandir chaque élément : bouton crayon de l'île.", IslandSlider(50, 160, s.WidgetScale * 100, v => s.WidgetScale = v / 100, "0 '%'", 5)),
            IslandRow("Garder le cadre des widgets", "Fond, contour et image de fond. Réglable aussi widget par widget dans Personnaliser, cible « Île ».", IslandToggle(s.WidgetFrames, v => s.WidgetFrames = v)),
            IslandRow("Rouvrir la dernière page", "Désactivé : l'île s'ouvre toujours sur la première.", IslandToggle(s.RememberPage, v => s.RememberPage = v)));

        _islandOutputs = new StackPanel();
        IslandSection("Boutons de sortie audio",
            IslandRow("Afficher les noms", "Sous l'icône de chaque bouton.", IslandToggle(s.OutputNames, v => s.OutputNames = v)),
            new SettingRow
            {
                Label = "Sorties", Content = _islandOutputs, Stacked = true,
                Description = "Icône, nom et affichage de chaque sortie, communs avec le widget Sortie audio. Dans l'île : clic droit sur un bouton. Pour les ajouter à une page : Réglettes et outils › Sorties audio (boutons)."
            });

        IslandSection("Comportement",
            IslandRow("Ouverture", null, IslandChoice(s.OpenMode, v => s.OpenMode = v, (IslandSettings.OpenOnHover, "Au survol"), (IslandSettings.OpenOnClick, "Au clic"))),
            IslandRow("Survol avant l'ouverture", null, IslandSlider(0, 2, s.OpenDelay, v => s.OpenDelay = v, "0.00 s", 0.05)),
            IslandRow("Repli après la sortie de la souris", null, IslandSlider(0, 15, s.CloseDelay, v => s.CloseDelay = v, "0.0 s", 0.1)),
            IslandRow("Disparaître quand elle ne sert pas", "L'île s'efface dans le bord de l'écran ; elle revient en y passant la souris.", IslandToggle(s.AutoHide, v => s.AutoHide = v)),
            IslandRow("Disparition après", null, IslandSlider(1, 120, s.AutoHideDelay, v => s.AutoHideDelay = v, "0 s")),
            IslandRow("Durée de l'animation", null, IslandSlider(0, 1200, s.MorphMs, v => s.MorphMs = v, "0 ms", 20)),
            IslandRow("Rebond", null, IslandSlider(0, 100, s.Bounce * 100, v => s.Bounce = v / 100, "0 '%'", 5)),
            IslandRow("Régler le volume à la molette", "Sur l'île repliée. Le clic du milieu met la musique en pause.", IslandToggle(s.WheelVolume, v => s.WheelVolume = v)),
            IslandRow("Applications dans la recherche", "Propose et lance les applications installées ; la liste reste sur ce PC.", IslandToggle(s.SearchApps, v => s.SearchApps = v)),
            IslandHotkeyRow());

        IslandSection("S'agrandit pour montrer",
            IslandRow("Un nouveau morceau", null, IslandToggle(s.ShowTrack, v => s.ShowTrack = v)),
            IslandRow("Le volume qui change", null, IslandToggle(s.ShowVolume, v => s.ShowVolume = v)),
            IslandRow("La sortie audio qui change", null, IslandToggle(s.ShowDevice, v => s.ShowDevice = v)),
            IslandRow("Une alerte ou un rappel", "En plus de la notification habituelle.", IslandToggle(s.ShowAlerts, v => s.ShowAlerts = v)),
            IslandRow("Durée d'affichage", null, IslandSlider(1, 15, s.ActivitySeconds, v => s.ActivitySeconds = v, "0.0 s", 0.5)));

        IslandSection("Apparence",
            IslandRow("Taille générale", null, IslandSlider(70, 180, s.Scale * 100, v => s.Scale = v / 100, "0 '%'", 5)),
            IslandRow("Couleur du fond", null, IslandColor(s.Background, v => s.Background = v)),
            IslandRow("Opacité repliée", null, IslandSlider(0, 100, s.Opacity * 100, v => s.Opacity = v / 100, "0 '%'")),
            IslandRow("Opacité dépliée", null, IslandSlider(0, 100, s.OpenOpacity * 100, v => s.OpenOpacity = v / 100, "0 '%'")),
            IslandRow("Couleur du texte", null, IslandColor(s.TextColor, v => s.TextColor = v)),
            IslandRow("Arrondi du bas, repliée", null, IslandSlider(0, 32, s.Radius, v => s.Radius = v, "0 px")),
            IslandRow("Arrondi du bas, dépliée", null, IslandSlider(0, 60, s.OpenRadius, v => s.OpenRadius = v, "0 px")),
            IslandRow("Arrondi extérieur", "Coins creux qui rejoignent le bord (encoche).", IslandSlider(0, 32, s.OuterRadius, v => s.OuterRadius = v, "0 px")),
            IslandRow("Contour", null, IslandColor(s.BorderColor, v => s.BorderColor = v)),
            IslandRow("Opacité du contour", null, IslandSlider(0, 100, s.BorderOpacity * 100, v => s.BorderOpacity = v / 100, "0 '%'")),
            IslandRow("Épaisseur du contour", null, IslandSlider(0, 6, s.BorderThickness, v => s.BorderThickness = v, "0.0 px", 0.5)),
            IslandRow("Lueur", "0 : aucune.", IslandSlider(0, 40, s.GlowSize, v => s.GlowSize = v, "0 px")),
            IslandRow("Couleur de la lueur", null, IslandColor(s.GlowColor, v => s.GlowColor = v)),
            IslandRow("Opacité de la lueur", null, IslandSlider(0, 100, s.GlowOpacity * 100, v => s.GlowOpacity = v / 100, "0 '%'")),
            IslandRow("Lueur aux couleurs de la pochette", "Pendant la lecture.", IslandToggle(s.GlowFromCover, v => s.GlowFromCover = v)));

        BuildIslandPages();
        _widgetManager.IslandPageEdited += BuildIslandPages;
        void RefreshZones()
        {
            showStatus.IsChecked = s.ShowStatus;
            foreach (var (key, ids) in new[] { ("left", s.Left), ("center", s.Center), ("right", s.Right), ("status", s.Status) }) BuildIslandZone(_islandZones[key], ids);
        }
        _widgetManager.IslandIndicatorsEdited += RefreshZones;
        Closed += (_, _) => _widgetManager.IslandIndicatorsEdited -= RefreshZones;
        Closed += (_, _) => _widgetManager.IslandPageEdited -= BuildIslandPages;
        PageIsland.IsVisibleChanged += (_, _) =>
        {
            if (PageIsland.IsVisible)
            {
                BuildIslandOutputs();
                _islandBars.SelectedItem = _islandBars.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.BarStyle); // changé dans l'île elle-même
            }
            if (!PageIsland.IsVisible) _islandPreviewCheck.IsChecked = false;
            else _islandPlayer.SelectedItem = _islandPlayer.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.PlayerLayout); // Personnaliser a pu le changer
        };
        Closed += (_, _) => _widgetManager.SetIslandPreview(false);
    }

    /// <summary>Une ligne par sortie audio : icône, nom, affichée ou non. Relue à chaque ouverture de la page.</summary>
    private void BuildIslandOutputs()
    {
        _islandOutputs.Children.Clear();
        var config = _widgetManager.Config;
        foreach (var device in _widgetManager.GetAudioDevices())
        {
            var custom = config.AudioDevices.GetValueOrDefault(device.Id);
            var (icon, color) = (custom?.Icon, custom?.IconColor);
            var view = new CustomIconView { Size = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            void ShowIcon() => (view.IconColor, view.Icon) = (color, string.IsNullOrEmpty(icon) ? AudioDeviceInfo.GuessGlyph(device.Name) : icon);
            ShowIcon();
            var name = new TextBox { Text = custom?.Name ?? "", Width = 150, Height = 30, MaxLength = 40, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Nom affiché ; vide = nom de Windows" };
            System.Windows.Automation.AutomationProperties.SetName(name, "Nom de " + device.Name);
            void Save() => _widgetManager.SetAudioDeviceCustom(device.Id, device.Name, name.Text, icon, color);
            name.TextChanged += (_, _) => Save();
            var pickButton = new Button { Content = view, Width = 40, Height = 30, Padding = new Thickness(0), ToolTip = "Changer l'icône", VerticalAlignment = VerticalAlignment.Center };
            pickButton.Click += (_, _) =>
            {
                if (IconPicker.Choose(this, device.Name, icon, color) is not { } pick) return;
                (icon, color) = (pick.Value, pick.Color);
                ShowIcon();
                Save();
            };
            var shown = IslandToggle(!config.HiddenAudioDeviceIds.Contains(device.Id), on =>
            {
                if (on) _widgetManager.ShowAudioDevice(device.Id); else _widgetManager.HideAudioDevice(device.Id);
            });
            shown.Margin = new Thickness(12, 0, 0, 0);
            shown.ToolTip = "Afficher cette sortie";
            System.Windows.Automation.AutomationProperties.SetName(shown, "Afficher " + device.Name);

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(pickButton, Dock.Left);
            DockPanel.SetDock(shown, Dock.Right);
            DockPanel.SetDock(name, Dock.Right);
            row.Children.Add(pickButton);
            row.Children.Add(shown);
            row.Children.Add(name);
            row.Children.Add(new TextBlock { Text = device.Name, ToolTip = device.Name, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            _islandOutputs.Children.Add(row);
        }
        if (_islandOutputs.Children.Count == 0) _islandOutputs.Children.Add(new TextBlock { Text = "Aucune sortie audio détectée." });
    }

    // ---------- Pièces de la page ----------

    private void IslandSection(string title, params UIElement[] rows)
    {
        IslandRoot.Children.Add(new ContentControl { Content = title, Style = (Style)FindResource("SectionHeader") });
        var panel = new StackPanel { Style = (Style)FindResource("RowsPanel") };
        foreach (var row in rows) panel.Children.Add(row);
        IslandRoot.Children.Add(new Border { Style = (Style)FindResource("RowCard"), Child = panel });
    }

    private static SettingRow IslandRow(string label, string? description, UIElement control)
    {
        System.Windows.Automation.AutomationProperties.SetName(control, label); // lecteurs d'écran : le contrôle porte le nom de sa ligne
        return new SettingRow { Label = label, Description = description, Content = control };
    }

    private Border IslandBlock(UIElement child) => new() { Style = (Style)FindResource("RowBorder"), Child = child };

    private CheckBox IslandToggle(bool value, Action<bool> set)
    {
        var check = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = value, Margin = new Thickness(0) };
        check.Checked += (_, _) => set(true);
        check.Unchecked += (_, _) => set(false);
        return check;
    }

    private FrameworkElement IslandSlider(double min, double max, double value, Action<double> set, string format, double tick = 1)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), IsSnapToTickEnabled = true, TickFrequency = tick };
        var text = new TextBlock { Style = (Style)FindResource("FieldValue"), Text = slider.Value.ToString(format, Fr) };
        slider.ValueChanged += (_, e) =>
        {
            text.Text = e.NewValue.ToString(format, Fr);
            set(e.NewValue);
        };
        var dock = new DockPanel { Width = 260 };
        DockPanel.SetDock(text, Dock.Right);
        dock.Children.Add(text);
        dock.Children.Add(slider);
        return dock;
    }

    private static ComboBox IslandChoice(string value, Action<string> set, params (string Id, string Label)[] choices)
    {
        var box = new ComboBox { Width = 220 };
        foreach (var (id, label) in choices) box.Items.Add(new ComboBoxItem { Content = label, Tag = id, IsSelected = id == value });
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem { Tag: string id }) set(id); };
        return box;
    }

    private static ComboBox IslandLayouts(string value, Action<string> set) => IslandChoice(value, set,
        (IslandSettings.SameAsWidget, "Comme le widget"), ("Compact", "Disque"), ("Banner", "Pochette carrée"), ("Vinyl", "Vinyle"), ("Sleeve", "Pochette et disque"));

    private ComboBox IslandScreens()
    {
        var choices = new List<(string, string)> { ("", "Écran principal") };
        var number = 1;
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            choices.Add((screen.DeviceName, $"Écran {number++} · {screen.Bounds.Width} × {screen.Bounds.Height}{(screen.Primary ? " (principal)" : "")}"));
        if (IslandConfig.Screen.Length > 0 && choices.All(c => c.Item1 != IslandConfig.Screen)) choices.Add((IslandConfig.Screen, "Écran débranché"));
        return IslandChoice(IslandConfig.Screen, v => IslandConfig.Screen = v, choices.ToArray());
    }

    private ColorSwatch IslandColor(string value, Action<string> set)
    {
        var swatch = new ColorSwatch { Style = (Style)FindResource("ColorDot"), Hex = value };
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ColorSwatch.HexProperty, typeof(ColorSwatch)).AddValueChanged(swatch, (_, _) => set(swatch.Hex));
        return swatch;
    }

    private SettingRow IslandHotkeyRow()
    {
        var box = new HotkeyBox { Width = 200, Style = (Style)FindResource(typeof(TextBox)) };
        box.Display(HotkeyGesture.Parse(IslandConfig.SearchHotkey));
        var clear = SmallButton("\uE711", "Aucun raccourci");
        var row = IslandRow("Raccourci de la recherche", "Ouvre l'île prête à taper, depuis n'importe quelle application.",
            new StackPanel { Orientation = Orientation.Horizontal, Children = { box, clear } });
        box.CaptureStateChanged += capturing => _widgetManager.SuspendHotkeys(capturing);
        box.GestureCaptured += gesture =>
        {
            var accepted = _widgetManager.SetIslandHotkey(gesture);
            box.Display(HotkeyGesture.Parse(IslandConfig.SearchHotkey));
            row.Description = accepted ? $"Actif : {gesture} ouvre la recherche." : $"{gesture} est déjà utilisé par une autre application : choisis une autre combinaison.";
        };
        clear.Click += (_, _) =>
        {
            _widgetManager.SetIslandHotkey(null);
            box.Display(null);
            row.Description = "Aucun raccourci.";
        };
        return row;
    }

    // ---------- Listes (indicateurs et éléments) ----------

    /// <summary>Lignes d'une liste ordonnée : nom, monter, descendre, retirer.</summary>
    private static void IslandListRows(Panel host, List<string> ids, Func<string, string> label, Action edited, Action<int>? remove = null, Action<string>? customize = null)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            var index = i;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            void Button(string glyph, string tip, bool enabled, Action click)
            {
                var button = SmallButton(glyph, tip);
                button.IsEnabled = enabled;
                button.Click += (_, _) => { click(); edited(); };
                buttons.Children.Add(button);
            }
            if (customize is not null && ids[index].StartsWith("widget:", StringComparison.Ordinal))
            {
                var style = SmallButton("\uE790", "Personnaliser ce widget dans l'île");
                style.Click += (_, _) => customize(ids[index]["widget:".Length..]);
                buttons.Children.Add(style);
            }
            Button("\uE74A", "Monter", index > 0, () => (ids[index - 1], ids[index]) = (ids[index], ids[index - 1]));
            Button("\uE74B", "Descendre", index < ids.Count - 1, () => (ids[index + 1], ids[index]) = (ids[index], ids[index + 1]));
            Button("\uE74D", "Retirer", true, () => { if (remove is null) ids.RemoveAt(index); else remove(index); });
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(new TextBlock { Text = label(ids[index]), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            host.Children.Add(row);
        }
    }

    /// <summary>Bouton « Ajouter » qui ouvre un menu rangé par catégorie.</summary>
    private static Button IslandAddButton(string text, Func<IEnumerable<(string Category, IEnumerable<(string Id, string Label)> Items)>> choices, Action<string> add)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var (category, items) in choices())
            {
                var group = new MenuItem { Header = category };
                foreach (var (id, label) in items)
                {
                    var entry = new MenuItem { Header = label };
                    entry.Click += (_, _) => add(id);
                    group.Items.Add(entry);
                }
                if (group.Items.Count > 0) menu.Items.Add(group);
            }
            menu.IsOpen = true;
        };
        return button;
    }

    private SettingRow IslandZone(string label, List<string> ids, string key)
    {
        var host = _islandZones[key] = new StackPanel();
        BuildIslandZone(host, ids);
        return new SettingRow { Label = label, Content = host, Stacked = true };
    }

    private void BuildIslandZone(StackPanel host, List<string> ids)
    {
        void Edited()
        {
            IslandConfig.IndicatorsChanged();
            BuildIslandZone(host, ids);
        }
        host.Children.Clear();
        IslandListRows(host, ids, IndicatorLabel, Edited);
        host.Children.Add(IslandAddButton("Ajouter…", IndicatorChoices, id => { ids.Add(id); Edited(); }));
    }

    private string IndicatorLabel(string id)
    {
        if (IslandCatalog.Indicators.FirstOrDefault(i => i.Id == id) is { } known) return known.Label;
        var sensor = IslandCatalog.SensorOf(id);
        return sensor is not null && _widgetManager.DesignValues().TryGetValue(sensor, out var reading) ? reading.Label : $"Capteur ({sensor})";
    }

    private IEnumerable<(string, IEnumerable<(string, string)>)> IndicatorChoices()
    {
        yield return ("Indicateurs", IslandCatalog.Indicators.Select(i => (i.Id, i.Label)));
        // Tous les capteurs du PC, par composant (les FPS dépendent du widget Carte graphique : non proposés).
        foreach (var group in _widgetManager.DesignValues().Values.Where(r => r.Id != BuilderSources.GpuFps).GroupBy(r => r.Group).OrderBy(g => g.Key))
            yield return ($"Capteurs · {group.Key}", group.OrderBy(r => r.Name).Select(r => (IslandCatalog.SensorPrefix + r.Id, $"{r.Name} ({r.Unit})")));
    }

    // ---------- Pages ----------

    private void IslandPagesEdited()
    {
        IslandConfig.PagesChanged();
        BuildIslandPages();
    }

    private void BuildIslandPages()
    {
        var pages = IslandConfig.Pages;
        _islandPagesPanel.Children.Clear();
        foreach (var page in pages.ToList())
        {
            var open = page == _islandOpenPage;
            var index = pages.IndexOf(page);
            var body = new StackPanel();
            var header = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Right);
            header.Children.Add(buttons);
            var glyph = new TextBlock
            {
                Text = page.Glyph, FontFamily = new System.Windows.Media.FontFamily(ShortcutIcons.SymbolFont), FontSize = 16, Width = 24,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
            };
            header.Children.Add(glyph);

            var edit = new Button { Content = open ? "Fermer" : "Modifier", VerticalAlignment = VerticalAlignment.Center };
            edit.Click += (_, _) => { _islandOpenPage = open ? null : page; BuildIslandPages(); };
            buttons.Children.Add(edit);
            void Button(string symbol, string tip, bool enabled, Action click)
            {
                var button = SmallButton(symbol, tip);
                button.IsEnabled = enabled;
                button.Click += (_, _) => { click(); IslandPagesEdited(); };
                buttons.Children.Add(button);
            }
            Button("\uE74A", "Monter", index > 0, () => (pages[index - 1], pages[index]) = (pages[index], pages[index - 1]));
            Button("\uE74B", "Descendre", index < pages.Count - 1, () => (pages[index + 1], pages[index]) = (pages[index], pages[index + 1]));
            Button("\uE74D", "Supprimer la page", pages.Count > 1, () => pages.RemoveAt(index));

            if (open)
            {
                var name = new TextBox { Text = page.Name, Width = 170, Height = 30, MaxLength = 24, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Nom de la page" };
                name.TextChanged += (_, _) => { page.Name = name.Text; IslandConfig.PagesChanged(); };
                var icons = new Button { Content = "Changer l'icône", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                icons.Click += (_, _) => IslandUi.PickIcon(icons, page.Glyph, icon =>
                {
                    glyph.Text = page.Glyph = icon.Glyph;
                    IslandConfig.PagesChanged();
                });
                header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { name, icons } });
            }
            else
            {
                var count = page.Items.Count;
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = page.Name } } };
                var summary = new TextBlock
                {
                    Text = count == 0 ? "Vide" : string.Join(", ", page.Items.Select(ElementLabel)), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 12, 0)
                };
                summary.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                texts.Children.Add(summary);
                header.Children.Add(texts);
            }
            body.Children.Add(header);

            if (open)
            {
                var list = new StackPanel { Margin = new Thickness(36, 12, 0, 0) };
                IslandListRows(list, page.Items, ElementLabel, IslandPagesEdited, page.RemoveAt, ShowIslandModule);
                var add = IslandAddButton("Ajouter un élément…", ElementChoices, id => { page.Items.Add(id); IslandPagesEdited(); });
                var place = new Button { Content = "Placer à la souris", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Ouvre l'île : glisse chaque élément où tu veux, son coin change sa taille", IsEnabled = IslandConfig.Enabled };
                place.Click += (_, _) => _widgetManager.EditIslandPage(pages.IndexOf(page));
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { add, place } };
                if (page.Places is not null)
                {
                    var tidy = new Button { Content = "Rangement automatique", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Oublie les places choisies à la souris" };
                    tidy.Click += (_, _) => { page.Places = null; IslandPagesEdited(); };
                    actions.Children.Add(tidy);
                }
                list.Children.Add(actions);
                body.Children.Add(list);
            }
            _islandPagesPanel.Children.Add(IslandBlock(body));
        }
    }

    private static string ElementLabel(string id) => IslandCatalog.Element(id) is not { } item ? id : id.StartsWith("tile:", StringComparison.Ordinal) ? $"Bouton {item.Label}" : item.Label;

    private static IEnumerable<(string, IEnumerable<(string, string)>)> ElementChoices()
    {
        yield return ("Boutons", IslandCatalog.Tiles.Select(i => (i.Id, i.Label)));
        yield return ("Réglettes et outils", IslandCatalog.Tools.Select(i => (i.Id, i.Label)));
        yield return ("Widgets", IslandCatalog.Widgets.Select(i => (i.Id, i.Label)));
    }
}
