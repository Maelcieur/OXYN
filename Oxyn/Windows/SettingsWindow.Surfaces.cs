using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn;

// Alertes, barre de raccourcis, tuiles de la Switch et couleurs du mode console : le même inspecteur que les widgets,
// au niveau « Carte » de chaque écran. Chaque réglage affiche « thème » tant qu'il n'est pas modifié (REFONTE-PARAMETRES.md §6).
public partial class SettingsWindow
{
    private Inspector? _alertInspector, _dockInspector, _deckLookInspector, _consoleInspector;

    /// <summary>Sources de l'inspecteur d'un écran : son style propre (<paramref name="look"/>) sur le thème global.</summary>
    private InspectorSources SurfaceSources(string moduleId, ModuleAppearance look)
    {
        var config = _widgetManager.Config;
        return new InspectorSources
        {
            Theme = _widgetManager.Style,
            Module = look,
            ModuleId = moduleId,
            Config = config,
            Deck = Deck.Settings,
            Console = config.Console,
            DeckChanged = OnDeckLookChanged
        };
    }

    private Inspector CreateSurfaceInspector(ContentControl host, string moduleId, ModuleAppearance look, string title, Action changed)
    {
        var model = InspectorModel.ForModule(SurfaceSources(moduleId, look));
        model.Title = title;
        model.Changed += _ => changed();
        var inspector = new Inspector { Embedded = true, Model = model };
        host.Content = inspector;
        return inspector;
    }

    private void InitSurfaceInspectors()
    {
        var config = _widgetManager.Config;
        _alertInspector = CreateSurfaceInspector(AlertInspectorHost, SurfaceStyles.Alerts, config.Alerts.Look, "Alertes", ScheduleSave);
        _dockInspector = CreateSurfaceInspector(DockInspectorHost, SurfaceStyles.Dock, config.DockLook, "Barre de raccourcis", _widgetManager.OnDockSettingsChanged);
        _deckLookInspector = CreateSurfaceInspector(DeckLookInspectorHost, SurfaceStyles.Deck, Deck.Settings.Look, "Switch", OnDeckLookChanged);
        _consoleInspector = CreateSurfaceInspector(ConsoleColorsInspectorHost, SurfaceStyles.Console, new ModuleAppearance(), "Mode console", OnConsoleColorsChanged);
        // Une modification du thème (galerie, page Thème, profil) change ce que les écrans suivent.
        _widgetManager.Style.PropertyChanged += OnStyleForSurfaces;
        Closed += (_, _) => _widgetManager.Style.PropertyChanged -= OnStyleForSurfaces;
    }

    private void OnStyleForSurfaces(object? sender, PropertyChangedEventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Background, RefreshSurfaceInspectors);

    /// <summary>Relit les valeurs affichées (profil appliqué, thème modifié, thème console changé).</summary>
    private void RefreshSurfaceInspectors()
    {
        _alertInspector?.Refresh();
        _dockInspector?.Refresh();
        _deckLookInspector?.Refresh();
        _consoleInspector?.Refresh();
    }

    /// <summary>Tuiles, fond ou clavier de la Switch modifiés : l'écran est redessiné et la configuration enregistrée.</summary>
    private void OnDeckLookChanged()
    {
        if (!_deckPageReady) return;
        Deck.ApplyBackground();
        Deck.ApplyAppsOpacity();
        Deck.Screen.ApplyAppsBackground();
        ScheduleTilesRefresh(refreshList: true);
        DeckEditor.RefreshGrid();
        ScheduleSave();
    }

    private void OnConsoleColorsChanged() => ScheduleSave();
}
