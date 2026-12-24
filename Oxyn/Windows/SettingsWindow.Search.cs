using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Services.Styling;

namespace Oxyn;

// Recherche dans les Paramètres : index construit à l'exécution en parcourant l'arbre logique des pages.
// Ajouter un réglage à l'index : rien à faire si sa carte (Border au style Card) a un CardTitle ; sinon poser
// SettingsSearch.Title, et SettingsSearch.Keywords (synonymes) / SettingsSearch.Module (carte propre à un module).
public partial class SettingsWindow
{
    /// <summary>
    /// Où un résultat doit mener : page, et pour l'éditeur de widget (sous « Widgets ») l'entrée de l'éditeur (« Carte » ou « Contenu »,
    /// <paramref name="TabLabel"/>) et le module qui l'affiche (<paramref name="ModuleFilter"/>).
    /// </summary>
    private sealed record SearchContext(
        RadioButton Nav, string Prefix, bool Customize = false, string? TabLabel = null,
        Func<string, bool>? ModuleFilter = null, Action? After = null, RadioButton? GlobalTab = null);

    private sealed class SearchEntry
    {
        public SearchEntry(string title, string path, string text, string keywords, SearchContext context, string? module,
            FrameworkElement? target)
        {
            Title = title;
            Path = path;
            Context = context;
            Module = module;
            Target = target;
            TitleNorm = SettingsSearch.Tokenize(title);
            KeywordsNorm = TitleNorm + SettingsSearch.Tokenize(keywords);
            FullNorm = KeywordsNorm + SettingsSearch.Tokenize(text);
        }

        public string Title { get; }
        public string Path { get; }
        public SearchContext Context { get; }
        public string? Module { get; }
        /// <summary>Élément à faire défiler et à mettre en évidence (null : on ouvre seulement la page).</summary>
        public FrameworkElement? Target { get; }
        public string TitleNorm { get; }
        public string KeywordsNorm { get; }
        public string FullNorm { get; }
    }

    private List<SearchEntry>? _searchIndex;

    private static string ModuleLabel(string id)
        => WidgetManager.AllWidgets.FirstOrDefault(w => w.Id == id)?.Label ?? id;

    // ---------- Index ----------

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            if (child is ItemsControl) continue; // contenu généré
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }

    /// <summary>Titre de section (SectionHeader) placé juste avant la carte dans son conteneur, s'il y en a un.</summary>
    private static string? HeaderBefore(FrameworkElement card, Style headerStyle)
    {
        if (LogicalTreeHelper.GetParent(card) is not Panel panel) return null;
        var index = panel.Children.IndexOf(card);
        return index > 0 && panel.Children[index - 1] is ContentControl header
            && ReferenceEquals(header.Style, headerStyle) && header.Content is string title ? title : null;
    }

    private List<SearchEntry> BuildSearchIndex()
    {
        var list = new List<SearchEntry>();
        var cardStyle = (Style)FindResource("Card");
        var titleStyle = (Style)FindResource("CardTitle");
        var headerStyle = (Style)FindResource("SectionHeader");
        var navLabels = new Dictionary<RadioButton, (string Group, string Label, string Keywords)>
        {
            [NavTheme] = ("Apparence", "Thème", "thèmes thème prêts préréglages style palette couleurs polices carte jauges effets animations halo galerie mes thèmes"),
            [NavWidgets] = ("Apparence", "Widgets", "modules liste afficher masquer éditer personnaliser catégories barre de raccourcis barre de recherche"),
            [NavIsland] = ("Apparence", "Île", "dynamic island encoche notch barre haut écran wifi bluetooth luminosité veille recherche applications minuteur"),
            [NavSwitch] = ("Appareils", "Switch", "écran câble usb pages tuiles manettes joy-con appareil luminosité"),
            [NavConsole] = ("Appareils", "Mode console", "mode console tv télévision manette jeux émulateurs jaquettes triches raccourci de secours"),
            [NavNotifications] = ("Services", "Notifications", "alertes seuils température batterie quota son durée position quand prévenir"),
            [NavAccounts] = ("Services", "Comptes", "connexions applications connectées obs studio websocket twitch voicemod steamgriddb cheatslips google tv clé jeton"),
            [NavPlugins] = ("Services", "Plugins", "plugins catalogue github stream deck elgato installer installés extensions"),
            [NavProfiles] = ("Application", "Profils", "profil enregistrer appliquer importer exporter partager configuration sauvegarde"),
            [NavSystem] = ("Application", "Système", "avancé démarrer avec windows fps éléments masqués réinitialiser mises à jour raccourcis clavier verrouillage confidentialité"),
        };

        // Pages elles-mêmes, puis widgets (affichage et édition).
        foreach (var (nav, (group, label, keywords)) in navLabels)
            list.Add(new SearchEntry(label, group, "", keywords, new SearchContext(nav, label), null, null));
        list.Add(new SearchEntry("Manettes (Joy-Con)", "Switch › Manettes", "", "joy-con joycon manette touches sticks actions",
            new SearchContext(NavSwitch, "Switch › Manettes", After: () => SwitchViewJoyCon.IsChecked = true), null, null));
        list.Add(new SearchEntry("Appareil de la Switch", "Switch › Appareil", "", "luminosité fps images seconde veille horloge pc éteint utiliser la switch",
            new SearchContext(NavSwitch, "Switch › Appareil", After: () => SwitchViewDevice.IsChecked = true), null, null));
        list.Add(new SearchEntry("Recalibrer les sticks", "Switch › Manettes", "", "joy-con joycon stick joystick centre calibrage dérive manette",
            new SearchContext(NavSwitch, "Switch › Manettes", After: () => SwitchViewJoyCon.IsChecked = true), null, JoyConRecalibrateButton));
        list.Add(new SearchEntry("Barre de raccourcis", "Widgets › Barres", "", "dock lancement rapide raccourcis barre",
            new SearchContext(NavWidgets, "Widgets", After: () => ShowModule("shortcuts")), null, null));
        list.Add(new SearchEntry("Énergie", "Widgets › Consommation électrique › Contenu", "", "électricité prix consommation puissance kwh heures creuses",
            new SearchContext(NavWidgets, "Widgets", true, "Contenu", id => id == "power", ShowContentEntry), "power", null));
        foreach (var widget in WidgetManager.AllWidgets)
        {
            list.Add(new SearchEntry(widget.Label, "Widgets", "", "afficher masquer widget module",
                new SearchContext(NavWidgets, "Widgets"), null, null));
            if (widget.Id == "shortcuts") continue;
            list.Add(new SearchEntry(widget.Label, $"Widgets › {widget.Label} › Carte", "", "éditer personnaliser apparence widget module éditeur",
                new SearchContext(NavWidgets, "Widgets", true, "Carte", After: ShowCardEntry), widget.Id, null));
        }

        // Une carte est une Border au style Card, ou fondée sur lui (RowCard).
        bool IsCard(Border border) => border.Style is { } style && (ReferenceEquals(style, cardStyle) || ReferenceEquals(style.BasedOn, cardStyle));

        void AddCard(FrameworkElement card, SearchContext ctx, string title, string text, string keywords, string? module,
            FrameworkElement? target = null)
        {
            var path = ctx.Customize
                ? string.Join(" › ", new[] { "Widgets", module is null ? "Éditeur" : ModuleLabel(module), ctx.TabLabel })
                : ctx.Prefix;
            // Le libellé du module fait partie des mots cherchés : « électricité » mène à la carte du prix.
            var moduleWords = module is null ? "" : ModuleLabel(module);
            list.Add(new SearchEntry(title, path, text, $"{keywords} {moduleWords}", ctx, module, target ?? card));
        }

        void AddBorderCard(Border card, SearchContext ctx)
        {
            var module = SettingsSearch.GetModule(card);
            var keywords = SettingsSearch.GetKeywords(card) ?? "";
            var forcedTitle = SettingsSearch.GetTitle(card);
            var titles = Descendants(card).OfType<ContentControl>()
                .Where(c => ReferenceEquals(c.Style, titleStyle) && c.Content is string).ToList();
    
            var text = new System.Text.StringBuilder();
            if (forcedTitle is not null || titles.Count <= 1)
            {
                SettingsSearch.CollectText(card, text);
                var title = forcedTitle ?? titles.FirstOrDefault()?.Content as string ?? HeaderBefore(card, headerStyle);
                if (title is not null) AddCard(card, ctx, title, text.ToString(), keywords, module);
            }
            else
            {
                // Carte à plusieurs titres (ex. Consommation électrique) : une entrée par titre, avec le texte
                // qui le suit jusqu'au titre suivant, pour ne pas faire sortir la carte entière à chaque mot.
                for (var i = 0; i < titles.Count; i++)
                {
                    text.Clear();
                    if (LogicalTreeHelper.GetParent(titles[i]) is Panel panel)
                    {
                        for (var j = panel.Children.IndexOf(titles[i]) + 1; j < panel.Children.Count; j++)
                        {
                            if (panel.Children[j] is ContentControl next && titles.Contains(next)) break;
                            SettingsSearch.CollectText(panel.Children[j], text);
                        }
                    }
                    // Le premier titre représente la carte ; les suivants font défiler jusqu'à leur titre.
                    AddCard(card, ctx, (string)titles[i].Content, text.ToString(), i == 0 ? keywords : "", module,
                        i == 0 ? card : titles[i]);
                }
            }
        }

        // « tabOf » : page à sous-sections (onglets) ; chaque carte reçoit le contexte de l'onglet qui la contient.
        void Walk(DependencyObject node, SearchContext ctx, Func<DependencyObject, SearchContext?>? tabOf = null)
        {
            if (tabOf?.Invoke(node) is { } own) ctx = own;
            switch (node)
            {
                case Border border when IsCard(border):
                    AddBorderCard(border, ctx);
                    return;
                case ItemsControl:
                    return;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                Walk(child, ctx, tabOf);
        }

        Walk(PageThemeRoot, new SearchContext(NavTheme, "Thème"));
        Walk(PageWidgets, new SearchContext(NavWidgets, "Widgets"));
        Walk(PageIsland, new SearchContext(NavIsland, "Île"));
        Walk(PageDock, new SearchContext(NavWidgets, "Widgets › Barre de raccourcis", After: () => ShowModule("shortcuts")));
        Walk(SwitchSettingsPanel, new SearchContext(NavSwitch, "Switch › Écran (pages et tuiles)", GlobalTab: SwitchTabSettings));
        Walk(SwitchDeviceView, new SearchContext(NavSwitch, "Switch › Appareil", After: () => SwitchViewDevice.IsChecked = true));
        Walk(PageConsole, new SearchContext(NavConsole, "Mode console"), ConsoleTabOf);
        Walk(PageNotifications, new SearchContext(NavNotifications, "Notifications"));
        Walk(PageAccounts, new SearchContext(NavAccounts, "Comptes"));
        Walk(PageProfiles, new SearchContext(NavProfiles, "Profils"));
        Walk(PageSystem, new SearchContext(NavSystem, "Système"));

        // Éditeur de widget › Contenu : les cartes de données propres aux widgets (ville, ping, courbes, recherche, prix, disposition…).
        Walk(ContentCards, new SearchContext(NavWidgets, "Widgets", true, "Contenu", After: ShowContentEntry));

        // Catalogue des propriétés de style : « halo », « arrondi », « graduations »… mènent à la page Thème ou à l'éditeur, sur la bonne ligne.
        foreach (var entry in SettingsSearch.CatalogEntries(ModuleLabel))
        {
            var property = entry.Property;
            var context = entry.Global
                ? new SearchContext(NavTheme, entry.Path, After: () => RevealGlobalProperty(property))
                : new SearchContext(NavWidgets, "Widgets", true, entry.Path.Split(" › ").LastOrDefault(), ModuleFilter: ModuleFilterOf(property),
                    After: () => RevealEditorProperty(property));
            list.Add(new SearchEntry(entry.Title, entry.Path, "", entry.Keywords, context, property.Module, null));
        }

        return list;
    }

    // ---------- Entrées de l'éditeur et lignes de l'inspecteur ----------

    private void ShowCardEntry() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _editor?.SelectFromPreview(Controls.Editor.LayersPanel.CardKey));

    private void ShowContentEntry() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _editor?.SelectFromPreview(Controls.Editor.LayersPanel.ContentKey));

    /// <summary>Modules qui peuvent afficher une propriété du catalogue : le sien pour un réglage propre à un module, sinon tous.</summary>
    private static Func<string, bool>? ModuleFilterOf(StyleProperty property)
        => property.Module is { } module ? id => id == module : null;

    private void RevealGlobalProperty(StyleProperty property)
        => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_globalInspector?.RevealRow(property.Key) is { } row) RevealAndFlash(row);
        });

    /// <summary>Choisit le calque qui porte la propriété (la carte, ou le premier élément du bon type), puis fait défiler jusqu'à sa ligne.</summary>
    private void RevealEditorProperty(StyleProperty property)
    {
        if (_editor is null) return;
        var layers = _editor.Layers.Layers;
        var wanted = property.Targets & ~StyleTarget.Specifique;
        string key = Controls.Editor.LayersPanel.CardKey;
        if (property.Module is null && (wanted & StyleTarget.Carte) == 0)
        {
            // Propriété d'un élément : le premier élément du module qui en a le type ; sinon un module qui en a.
            var layer = layers.FirstOrDefault(l => (wanted & l.Kind) != 0 || (wanted & StyleTarget.Tous) == StyleTarget.Tous && l.Kind != StyleTarget.Specifique);
            if (layer is null && ModuleSelector.Items.Cast<ModuleRow>().FirstOrDefault(m => m.Id == (wanted == StyleTarget.Bouton ? "media" : "cpu")) is { } fallback)
            {
                ModuleSelector.SelectedItem = fallback;
                layers = _editor.Layers.Layers;
                layer = layers.FirstOrDefault(l => (wanted & l.Kind) != 0);
            }
            if (layer is not null) key = layer.Key;
        }
        _editor.SelectFromPreview(key);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_editor.Inspector.RevealRow(property.Key) is { } row) RevealAndFlash(row);
        });
    }

    // ---------- Recherche ----------

    private List<SearchEntry> RunSearch(string query)
    {
        _searchIndex ??= BuildSearchIndex();
        var terms = SettingsSearch.Tokenize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(term => " " + term).ToArray(); // début de mot
        if (terms.Length == 0) return new();

        // Titre d'abord, puis mots-clés, puis texte de la carte ; à rang égal, l'ordre des pages.
        return _searchIndex
            .Select((entry, order) => (entry, order, rank: terms.All(entry.TitleNorm.Contains) ? 0
                : terms.All(entry.KeywordsNorm.Contains) ? 1
                : terms.All(entry.FullNorm.Contains) ? 2 : -1))
            .Where(x => x.rank >= 0)
            .OrderBy(x => x.rank).ThenBy(x => x.order)
            .Take(40)
            .Select(x => x.entry)
            .ToList();
    }

    private void SearchInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized || SearchResultsScroll is null) return;

        var query = SearchInput.Text.Trim();
        var active = query.Length > 0;
        SearchClearButton.Visibility = SearchInput.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NavScroller.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        SearchResultsScroll.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active) return;

        var results = RunSearch(query);
        SearchResultsList.ItemsSource = results;
        SearchEmptyText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchResultsScroll.ScrollToTop();
    }

    private void ClearSearch() => SearchInput.Text = "";

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        ClearSearch();
        SearchInput.Focus();
    }

    private void SearchInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClearSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SearchResultsList.ItemsSource is List<SearchEntry> { Count: > 0 } results)
        {
            OpenSearchEntry(results[0]);
            e.Handled = true;
        }
    }

    /// <summary>Ctrl+F place le curseur dans la recherche ; Échap l'efface depuis n'importe où.</summary>
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is HotkeyBox) return; // saisie d'un raccourci : on ne la perturbe pas

        if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SetNavCollapsed(!_navCollapsed, save: true);
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_navCollapsed) SetNavCollapsed(false, save: true); // la recherche est dans le menu
            SearchInput.Focus();
            SearchInput.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchInput.Text.Length > 0)
        {
            ClearSearch();
            e.Handled = true;
        }
    }

    private void SearchResult_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SearchEntry entry }) OpenSearchEntry(entry);
    }

    // ---------- Ouverture d'un résultat ----------

    private void OpenSearchEntry(SearchEntry entry)
    {
        ClearSearch(); // le menu revient et montre la page ouverte
        var ctx = entry.Context;

        NavigateTo(ctx.Nav, ctx.Customize);
        if (ctx.GlobalTab is not null) ctx.GlobalTab.IsChecked = true;

        if (ctx.Customize)
        {
            // Carte propre à un module : on sélectionne ce module. Entrée sans objet pour le module courant : on bascule sur le premier qui en a.
            var rows = ModuleSelector.Items.Cast<ModuleRow>().ToList();
            var wanted = entry.Module is not null ? rows.FirstOrDefault(m => m.Id == entry.Module)
                : ctx.ModuleFilter is { } filter && SelectedModule is { } current && !filter(current.Id)
                    ? rows.FirstOrDefault(m => filter(m.Id))
                    : null;
            if (wanted is not null && !ReferenceEquals(wanted, SelectedModule)) ModuleSelector.SelectedItem = wanted;
        }

        ctx.After?.Invoke();

        if (entry.Target is { } target)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RevealAndFlash(target));
    }

    /// <summary>Fait défiler jusqu'à l'élément puis le met brièvement en évidence.</summary>
    private void RevealAndFlash(FrameworkElement target)
    {
        RevealSectionsOf(target); // section repliée ou liste déroulante fermée
        UpdateLayout();

        // Carte réservée à l'autre cible (bureau / Switch) : on bascule sur la cible où elle existe.
        if (!target.IsVisible && PageCustomize.IsVisible)
        {
            (_customizeSwitch ? TargetDesktop : TargetSwitch).IsChecked = true;
            UpdateLayout();
        }
        if (!target.IsVisible) return;

        DependencyObject? parent = target;
        while (parent is not null and not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        if (parent is ScrollViewer { Content: Visual content } scroller)
        {
            var top = target.TransformToAncestor(content).Transform(new Point(0, 0)).Y;
            scroller.ScrollToVerticalOffset(Math.Max(0, top - 14));
            scroller.UpdateLayout();
        }
        FlashAdorner.Flash(target);
    }
}
