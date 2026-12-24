using System.Windows;
using System.Windows.Controls;

namespace Oxyn;

// Sections repliables des pages de réglages : chaque titre de section (style SectionHeader) devient un bouton qui
// replie ou déplie les éléments qui le suivent, jusqu'au titre suivant. Rien n'est déplacé dans l'arbre (la recherche
// s'appuie sur le titre placé juste avant chaque carte) : une section repliée a seulement une hauteur nulle, ce qui
// laisse intacte la Visibility que le code règle par ailleurs. Les sections ouvertes sont mémorisées (configuration) ;
// par défaut, seule la première section de chaque page (ou de chaque sous-section) est ouverte, sauf pour les pages courtes
// listées « toutes ouvertes ».
public partial class SettingsWindow
{
    private readonly Dictionary<ContentControl, (string Key, List<FrameworkElement> Items)> _sections = new();
    private readonly Dictionary<FrameworkElement, ContentControl> _sectionOf = new();
    private readonly Dictionary<FrameworkElement, (double MaxHeight, Thickness Margin)> _sectionSaved = new();
    private HashSet<string> _openSections = new();

    /// <summary>
    /// Repère du menu à 9 entrées dans la liste enregistrée : une liste écrite avec l'ancien menu (sections de pages qui ont changé de
    /// nom ou de place) est ignorée une fois, pour que les nouvelles pages s'ouvrent sur leur première section.
    /// </summary>
    private const string SectionsLayoutMarker = "menu:9";
    private const string AgendasSectionMarker = "ajout:agendas";
    private const string IslandSectionMarker = "ajout:ile";
    private const string ScreenCornersSectionMarker = "ajout:coins-ecran";

    private void InitCollapsibleSections()
    {
        var headerStyle = (Style)FindResource("SectionHeader");
        var saved = _widgetManager.Config.SettingsOpenSections;
        if (saved is not null && !saved.Contains(SectionsLayoutMarker)) saved = null;
        _openSections = saved is null ? new HashSet<string>() : new HashSet<string>(saved);
        _openSections.Add(SectionsLayoutMarker);
        // Section ajoutée après coup (Comptes › Agendas) : ouverte une fois chez ceux qui ont déjà enregistré leurs choix, pour qu'elle se remarque.
        if (!_openSections.Contains(AgendasSectionMarker))
        {
            _openSections.Add(AgendasSectionMarker);
            _openSections.Add("comptes:Agendas");
        }
        // Coins de l'écran ajoutés après coup : section ouverte, une fois.
        if (_openSections.Add(ScreenCornersSectionMarker)) _openSections.Add("theme:Coins de l'écran");
        // Page Île ajoutée après coup : ses deux premières sections ouvertes, une fois.
        if (_openSections.Add(IslandSectionMarker))
        {
            _openSections.Add("ile:Général");
            _openSections.Add("ile:Pages");
        }

        foreach (var (page, pageKey, openAll) in new (FrameworkElement, string, bool)[]
        {
            (PageThemeRoot, "theme", true), (PageIsland, "ile", true), (PageNotifications, "notifications", true), (SwitchSettingsPanel, "switch", false),
            (SwitchDeviceView, "appareil", true), (ConsolePaneAppearance, "console-apparence", true), (ConsolePaneGames, "console-jeux", true),
            (ConsolePaneEmulators, "console-emulateurs", true), (ConsolePaneCheats, "console-triches", true),
            (ConsolePaneTv, "console-tv", true), (ConsolePaneLaunch, "console-lancement", true),
            (PageAccounts, "comptes", true), (PageSystem, "systeme", true), (PageDock, "dock", false),
        })
        {
            var first = true;
            foreach (var panel in SectionPanels(page))
            {
                ContentControl? current = null;
                foreach (var child in panel.Children.OfType<FrameworkElement>().ToList())
                {
                    if (child is ContentControl header && ReferenceEquals(header.Style, headerStyle) && header.Content is string title)
                    {
                        var key = $"{pageKey}:{title}";
                        _sections[header] = (key, new List<FrameworkElement>());
                        header.Cursor = System.Windows.Input.Cursors.Hand;
                        header.MouseLeftButtonUp += (_, e) => { ToggleSection(header); e.Handled = true; };
                        // Par défaut (aucun choix enregistré) : la première section de la page est ouverte.
                        if (saved is null && (first || openAll)) _openSections.Add(key);
                        first = false;
                        current = header;
                    }
                    else if (current is not null)
                    {
                        _sections[current].Items.Add(child);
                        _sectionOf[child] = current;
                    }
                }
            }
        }
        foreach (var header in _sections.Keys) ApplySection(header, _openSections.Contains(_sections[header].Key));
    }

    /// <summary>Panneaux d'une page qui contiennent des titres de section (sans descendre dans les listes).</summary>
    private static IEnumerable<Panel> SectionPanels(DependencyObject root)
    {
        if (root is Panel panel) yield return panel;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is ItemsControl) continue;
            foreach (var inner in SectionPanels(child)) yield return inner;
        }
    }

    private void ToggleSection(ContentControl header)
    {
        var (key, _) = _sections[header];
        var open = !_openSections.Contains(key);
        if (open) _openSections.Add(key); else _openSections.Remove(key);
        ApplySection(header, open);
        _widgetManager.Config.SettingsOpenSections = _openSections.OrderBy(k => k, StringComparer.Ordinal).ToList();
        ScheduleSave();
    }

    private void ApplySection(ContentControl header, bool open)
    {
        header.Tag = open ? "open" : "closed";
        foreach (var item in _sections[header].Items)
        {
            if (open)
            {
                if (_sectionSaved.Remove(item, out var s))
                {
                    item.MaxHeight = s.MaxHeight;
                    item.Margin = s.Margin;
                }
            }
            else if (!_sectionSaved.ContainsKey(item))
            {
                _sectionSaved[item] = (item.MaxHeight, item.Margin);
                item.MaxHeight = 0;
                item.Margin = new Thickness(0);
            }
        }
    }

    /// <summary>
    /// Ouvre tout ce qui cache <paramref name="target"/> : sections repliées et listes déroulantes (Expander) qui le
    /// contiennent. Utilisé par la recherche et par les liens qui mènent à un réglage précis.
    /// </summary>
    private void RevealSectionsOf(FrameworkElement target)
    {
        for (DependencyObject? node = target; node is not null; node = LogicalTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement element && _sectionOf.TryGetValue(element, out var header)
                && !_openSections.Contains(_sections[header].Key))
                ToggleSection(header);
            if (node is Expander { IsExpanded: false } expander) expander.IsExpanded = true;
        }
    }
}
