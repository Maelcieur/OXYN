using System.Windows.Controls;

namespace Oxyn;

// Bureau : menu clic droit de chaque module (le reste se règle dans Personnaliser) et sauvegarde différée.
public sealed partial class WidgetManager
{
    /// <summary>Clic simple sur un module du bureau (les Paramètres ouvrent alors sa personnalisation s'ils y sont déjà).</summary>
    public event Action<string>? WidgetClicked;

    // Rafale de changements (nom tapé lettre par lettre…) : une seule écriture de config.json, regroupée par ConfigStore.
    private void SaveConfigSoon() => _configStore.RequestSave();

    /// <summary>« Éditer ce widget… » choisi sur le bureau : la fenêtre Paramètres s'ouvre sur ce module.</summary>
    public event Action<string>? CustomizeRequested;

    /// <summary>Module masqué ou verrouillage changé depuis le bureau : la fenêtre Paramètres se remet à jour.</summary>
    public event Action? DesktopStateChanged;

    /// <summary>Menu du module sur le bureau, reconstruit à chaque ouverture pour refléter l'état courant.</summary>
    private ContextMenu BuildWidgetMenu(string id)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => FillWidgetMenu(menu, id);
        return menu;
    }

    private void FillWidgetMenu(ContextMenu menu, string id)
    {
        menu.Items.Clear();

        MenuItem Item(string header, Action action, bool isChecked = false)
        {
            var item = new MenuItem { Header = header, IsCheckable = isChecked, IsChecked = isChecked };
            item.Click += (_, _) => action();
            return item;
        }

        var hasCard = id != "shortcuts"; // la barre de raccourcis a sa propre page de réglages et sa propre taille
        if (hasCard)
        {
            // Le module se modifie dans l'application (Personnaliser) ; sur le bureau, on le déplace seulement.
            menu.Items.Add(Item("Éditer ce widget…", () => CustomizeRequested?.Invoke(id)));
            menu.Items.Add(Item("Taille d'origine", () => { if (_windows.TryGetValue(id, out var window)) window.RestoreSize(); }));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(Item("Verrouiller la position des modules", () =>
        {
            SetWidgetsLocked(!_config.WidgetsLocked);
            DesktopStateChanged?.Invoke();
        }, _config.WidgetsLocked));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Masquer ce module", () =>
        {
            ToggleWidget(id, false);
            DesktopStateChanged?.Invoke();
        }));
    }

}
