using Oxyn.Infrastructure;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Oxyn.Services;

namespace Oxyn;

public partial class SettingsWindow : Window
{
    private readonly WidgetManager _widgetManager;

    // Les réglages s'appliquent en direct ; l'écriture sur disque est regroupée (curseurs = rafales de changements).

    private readonly List<(ModuleAppearance Appearance, PropertyChangedEventHandler Handler)> _moduleSubscriptions = new();
    private bool _confirmReset;
    private bool _confirmPowerReset;

    private static readonly Dictionary<string, string> Glyphs = new()
    {
        ["cpu"] = "",
        ["gpu"] = "",
        ["ram"] = "",
        ["network"] = "",
        ["disk"] = "",
        ["media"] = "",
        ["volumemixer"] = "",
        ["mouse"] = "",
        ["audio"] = "",
        ["shortcuts"] = "",
        ["power"] = "",
        ["claude"] = "",
        ["visualizer"] = "\uE9D9",
        ["clock"] = "\uE916",
        ["calendar"] = "\uE787",
        ["weather"] = "\uE753", // nuage
        ["temperatures"] = "\uE9D2",
        ["airquality"] = "\uE8BE", // feuille
        ["sensorbars"] = "\uE9D9",
        ["moon"] = "\uE708",
        ["sun"] = "\uE706",
        ["searchbar"] = "\uE721",
    };

    private sealed record WidgetRow(string Id, string Label, string Glyph, bool IsVisible, bool CanCustomize, string Category, string Note = "");

    /// <summary>Catégories de la page Widgets, dans l'ordre d'affichage (les deux barres ont leur propre catégorie).</summary>
    private static readonly (string Name, string[] Ids)[] ModuleCategories =
    {
        ("Matériel", new[] { "cpu", "gpu", "ram", "disk", "network", "temperatures", "sensorbars", "power" }),
        ("Audio et médias", new[] { "audio", "volumemixer", "media", "visualizer" }),
        ("Heure et météo", new[] { "clock", "calendar", "weather", "sun", "moon", "airquality" }),
        ("Barres", new[] { "shortcuts", "searchbar" }),
        ("Outils", new[] { "mouse", "claude" }),
    };

    /// <summary>Liste de la page Widgets, groupée par catégorie (les modules inconnus vont dans « Autres »).</summary>
    private System.ComponentModel.ICollectionView BuildWidgetRows()
    {
        int Order(string id)
        {
            for (var c = 0; c < ModuleCategories.Length; c++)
            {
                var i = Array.IndexOf(ModuleCategories[c].Ids, id);
                if (i >= 0) return c * 100 + i;
            }
            return 10_000;
        }
        string Category(string id) => ModuleCategories.FirstOrDefault(c => c.Ids.Contains(id)).Name ?? "Autres";
        // Une ligne par module affichable (météo, Lune, Soleil et qualité de l'air ont chacune la leur).
        var rows = WidgetManager.AllWidgets
            .Select(w => new WidgetRow(w.Id, w.Label, Glyphs.GetValueOrDefault(w.Id, ""), _widgetManager.IsWidgetShown(w.Id), true, Category(w.Id)))
            .OrderBy(r => Order(r.Id))
            .ToList();
        var view = new System.Windows.Data.ListCollectionView(rows);
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(WidgetRow.Category)));
        return view;
    }

    private void RefreshWidgetRows() => WidgetsList.ItemsSource = BuildWidgetRows();

    // ToString = libellé : affiché tel quel par la liste des modules, même si la liaison sur Label échoue.
    public sealed record ModuleRow(string Id, string Label, ModuleAppearance Appearance)
    {
        public override string ToString() => Label;
    }

    private void OnHiddenItemsChanged() => Dispatcher.BeginInvoke(BuildHiddenItems);

    public SettingsWindow(WidgetManager widgetManager)
    {
        InitializeComponent();
        _widgetManager = widgetManager;
        InitializeCustomizeGroups();
        InitPreviewPlace();
        ShowVersion();
        InitUpdates();
        InitPrivacy();
        InitIslandPage();
        InitScreenCorners();
        InitCollapsibleSections();
        var config = widgetManager.Config;

        // Page Widgets
        RefreshWidgetRows();

        // Page Thème : un inspecteur au niveau du thème global
        InitGlobalInspector();
        widgetManager.Theme.PropertyChanged += OnGlobalThemeChanged;

        // Éditeur de widget (la barre de raccourcis a sa propre page)
        var modules = WidgetManager.AllWidgets
            .Where(w => w.Id != "shortcuts")
            .Select(w => new ModuleRow(w.Id, w.Label, widgetManager.GetAppearance(w.Id)))
            .ToList();
        foreach (var module in modules)
        {
            var id = module.Id;
            PropertyChangedEventHandler handler = (_, e) => OnModuleChanged(id, module.Appearance, e.PropertyName);
            module.Appearance.PropertyChanged += handler;
            _moduleSubscriptions.Add((module.Appearance, handler));
        }
        InitIslandLook();
        ModuleSelector.ItemsSource = modules;
        EnergyPanel.DataContext = config.Power;
        config.Power.PropertyChanged += OnPowerSettingsChanged;
        InitExtraWidgets();
        ModuleSelector.SelectedIndex = 0;

        InitDeckPage();
        InitProfilesPage();
        InitIntegrationsPage();
        InitPluginsPage();
        InitConsolePage();

        // Divers
        AlertsPanel.DataContext = config.Alerts;
        InitSurfaceInspectors();
        config.Alerts.PropertyChanged += OnAlertSettingsChanged;
        SyncLockChecks();
        InitSystemPage();
        SetNavCollapsed(config.SettingsNavCollapsed, save: false);
        widgetManager.DesktopStateChanged += OnDesktopStateChanged;
        widgetManager.WidgetClicked += OnWidgetClicked;
        widgetManager.SetSensorCatalogWanted(true);
        BuildHiddenItems();
        widgetManager.HiddenItemsChanged += OnHiddenItemsChanged;

        Closed += (_, _) =>
        {
            FlushApply(); // dernier changement encore en attente d'application
            _widgetManager.DesktopStateChanged -= OnDesktopStateChanged;
            _widgetManager.WidgetClicked -= OnWidgetClicked;
            _widgetManager.HiddenItemsChanged -= OnHiddenItemsChanged;
            _widgetManager.SetSensorCatalogWanted(false);
            _widgetManager.Deck.StatusChanged -= ShowDeckStatus;
            _widgetManager.Theme.PropertyChanged -= OnGlobalThemeChanged;
            _widgetManager.Style.PropertyChanged -= OnGlobalStyleChanged;
            _widgetManager.Config.Power.PropertyChanged -= OnPowerSettingsChanged;
            _widgetManager.Config.Alerts.PropertyChanged -= OnAlertSettingsChanged;
            _widgetManager.SuspendHotkeys(false); // fermeture en pleine saisie : les raccourcis reviennent
            _integrationsTimer.Stop();
            CloseConsolePage();
            _twitchLoginCts?.Cancel();
            _widgetManager.Obs.StateChanged -= UpdateObsStatus;
            _widgetManager.Twitch.StateChanged -= UpdateTwitchStatus;
            _widgetManager.Voicemod.StateChanged -= UpdateVoicemodStatus;
            foreach (var (appearance, handler) in _moduleSubscriptions)
                appearance.PropertyChanged -= handler;
            // Sauvegarde différée encore en attente : écrite avant de fermer.
            if (ConfigStore.Current is { HasPendingSave: true } store) store.SaveNow();
        };
    }

    /// <summary>Version affichée sous le nom (celle du projet, reprise par l'installateur).</summary>
    private void ShowVersion()
    {
        var version = typeof(App).Assembly.GetName().Version;
        VersionText.Text = version is null ? "" : $"Version {version.Major}.{version.Minor}.{version.Build}";
    }

    /// <summary>Demande l'enregistrement différé des réglages (regroupé par <see cref="ConfigStore.RequestSave"/>, ~500 ms).</summary>
    private void ScheduleSave()
    {
        if (ConfigStore.Current is { } store) store.RequestSave();
        else _widgetManager.SaveConfig();
    }

    // ---------- Navigation ----------

    /// <summary>Vrai : l'entrée « Widgets » du menu affiche l'éditeur d'un widget au lieu de la liste.</summary>
    private bool _customizing;
    /// <summary>Vrai (avec _customizing) : le widget édité est la barre de raccourcis, qui a sa propre page.</summary>
    private bool _customizingDock;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton nav) return;
        if (nav != NavWidgets) _customizing = _customizingDock = false; // quitter Widgets ferme l'éditeur
        ShowPageFor(nav);
    }

    /// <summary>Cliquer « Widgets » alors qu'on édite un widget revient à la liste.</summary>
    private void NavWidgets_Click(object sender, RoutedEventArgs e)
    {
        if (!_customizing) return;
        _customizing = _customizingDock = false;
        ShowPageFor(NavWidgets);
    }

    /// <summary>Fil d'Ariane de l'éditeur (et de la barre de raccourcis) : retour à la liste des widgets.</summary>
    private void CustomizeBack_Click(object sender, RoutedEventArgs e)
    {
        _customizing = _customizingDock = false;
        ShowPageFor(NavWidgets);
    }

    /// <summary>Va à une page du menu ; <paramref name="customize"/> ouvre l'éditeur d'un widget (sous l'entrée « Widgets »).</summary>
    private void NavigateTo(RadioButton nav, bool customize = false)
    {
        if (customize)
        {
            _customizing = true;
            nav = NavWidgets;
        }
        else
        {
            _customizing = _customizingDock = false;
        }

        if (nav.IsChecked == true) ShowPageFor(nav);
        else nav.IsChecked = true;
    }

    /// <summary>Ouvre une page du menu par son nom (liens entre pages) : theme, widgets, ile, switch, console, notifications, comptes, plugins, profils, systeme.</summary>
    public void ShowPage(string name)
    {
        if (name.StartsWith("ile:", StringComparison.Ordinal))
        {
            ShowIslandModule(name["ile:".Length..]); // widget de l'île à personnaliser
            return;
        }
        var nav = name.Trim().ToLowerInvariant() switch
        {
            "theme" or "thème" => NavTheme,
            "widgets" or "modules" => NavWidgets,
            "ile" or "île" => NavIsland,
            "switch" => NavSwitch,
            "console" or "mode console" => NavConsole,
            "notifications" or "alertes" => NavNotifications,
            "comptes" or "accounts" => NavAccounts,
            "plugins" => NavPlugins,
            "profils" => NavProfiles,
            "systeme" or "système" or "general" or "général" => NavSystem,
            _ => null
        };
        if (nav is not null) NavigateTo(nav);
    }

    private void OpenAccounts_Click(object sender, RoutedEventArgs e) => NavigateTo(NavAccounts);

    private void ShowPageFor(RadioButton nav)
    {
        if (!IsInitialized || PageWidgets is null) return;

        var pages = new Dictionary<RadioButton, FrameworkElement>
        {
            [NavTheme] = PageThemeRoot,
            [NavWidgets] = !_customizing ? PageWidgets : _customizingDock ? PageDock : PageCustomize,
            [NavIsland] = PageIsland,
            [NavSwitch] = PageSwitch,
            [NavConsole] = PageConsole,
            [NavNotifications] = PageNotifications,
            [NavAccounts] = PageAccounts,
            [NavPlugins] = PagePlugins,
            [NavProfiles] = PageProfiles,
            [NavSystem] = PageSystem,
        };
        var target = pages[nav];
        foreach (var page in pages.Values.Append(PageCustomize).Append(PageWidgets).Append(PageDock).Distinct())
            page.Visibility = page == target ? Visibility.Visible : Visibility.Collapsed;

        if (target == PageProfiles) RefreshProfilesList(); // un profil a pu être ajouté ou retiré depuis la dernière visite
        if (target == PageSystem)
        {
            UpdateFpsStatus();
            SyncLockChecks();
        }
        if (target == PagePlugins) RefreshPluginsList();
        if (target == PageDock) SyncShownChecks();
        if (target == PageConsole) RefreshConsolePage();
        if (target == PageCustomize)
        {
            ReturnModuleEditor(); // éditeur prêté à l'inspecteur de la page Switch
            RefreshPreviewElements();
        }
        SetIntegrationsTimer(target == PageAccounts);
        if (target != PageSwitch) ClosePluginPage(); // la page de réglages d'un plugin ne reste pas ouverte en arrière-plan
        else if (_inspected is not null) SafeAsync.Run(() => ShowPluginPageAsync(_inspected), "Paramètres : page du plugin");
        if (target is ScrollViewer scroller) scroller.ScrollToTop();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---------- Widgets ----------

    private void WidgetCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingShown || sender is not CheckBox { Tag: string id } checkBox)
            return;

        _widgetManager.ToggleWidget(id, checkBox.IsChecked == true);
        if (sender == DockShownCheck) RefreshWidgetRows();
        else SyncShownChecks();
    }

    private void CustomizeModule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) ShowModule(id);
    }

    /// <summary>Ouvre l'éditeur de ce widget, sous l'entrée « Widgets » (aussi depuis le menu clic droit du bureau).</summary>
    public void ShowModule(string id)
    {
        if (id == "shortcuts")
        {
            NavigateTo(NavWidgets, customize: true);
            _customizingDock = true;
            ShowPageFor(NavWidgets);
            return;
        }
        ModuleSelector.SelectedItem = ModuleSelector.Items.Cast<ModuleRow>().FirstOrDefault(m => m.Id == id);
        NavigateTo(NavWidgets, customize: true);
    }

    private bool _syncingShown;

    /// <summary>Interrupteurs « Afficher » (Personnaliser et barre de raccourcis) alignés sur l'état réel des modules.</summary>
    private void SyncShownChecks()
    {
        _syncingShown = true;
        try
        {
            DockShownCheck.IsChecked = _widgetManager.IsWidgetShown("shortcuts");
            if (SelectedModule is { } module) ModuleShownCheck.IsChecked = _widgetManager.IsWidgetShown(module.Id);
        }
        finally { _syncingShown = false; }
    }

    /// <summary>Interrupteur « Afficher » en haut de Personnaliser : affiche ou masque le module sur le bureau.</summary>
    private void ModuleShown_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingShown || SelectedModule is not { } module) return;
        _widgetManager.ToggleWidget(module.Id, ModuleShownCheck.IsChecked == true);
        RefreshWidgetRows();
    }

    /// <summary>Widget masqué ou verrouillage changé depuis le bureau : la liste de la page Widgets suit.</summary>
    private void OnDesktopStateChanged()
    {
        RefreshWidgetRows();
        SyncShownChecks();
        SyncLockChecks();
    }

    private bool _syncingLock;

    /// <summary>Les deux interrupteurs de verrouillage (bas du menu et page Système) reflètent le réglage réel.</summary>
    private void SyncLockChecks()
    {
        _syncingLock = true;
        try { LockWidgetsCheck.IsChecked = LockWidgetsPageCheck.IsChecked = _widgetManager.Config.WidgetsLocked; }
        finally { _syncingLock = false; }
    }

    private void LockWidgets_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingLock || sender is not CheckBox box) return;
        _widgetManager.SetWidgetsLocked(box.IsChecked == true);
        SyncLockChecks();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => App.Quit();
}
