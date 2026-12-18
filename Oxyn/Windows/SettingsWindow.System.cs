using System.Windows;
using System.Windows.Controls;
using Oxyn.Controls;
using Oxyn.Interop;

namespace Oxyn;

// Page Système : liste en lecture seule des raccourcis clavier d'OXYN. Le reste de la page (démarrage avec Windows, mises à jour,
// FPS, éléments masqués, verrouillage, réinitialisation, confidentialité) vit dans SettingsWindow.Updates.cs, .Pages.cs et .Privacy.cs.
public partial class SettingsWindow
{
    /// <summary>Un raccourci clavier d'OXYN : où il agit, la combinaison et ce qu'elle fait.</summary>
    public sealed record ShortcutInfo(string Scope, string Keys, string Action);

    /// <summary>
    /// Raccourcis clavier existants d'OXYN, pour l'affichage en lecture seule : les Paramètres, les éditeurs (widget et Switch), la barre de
    /// recherche, et le raccourci de secours du mode console (<paramref name="consoleHotkey"/>, réglable dans Mode console).
    /// </summary>
    public static IReadOnlyList<ShortcutInfo> KeyboardShortcuts(string consoleHotkey) => new ShortcutInfo[]
    {
        new("Paramètres", "Ctrl + F", "Rechercher un réglage"),
        new("Paramètres", "Échap", "Effacer la recherche"),
        new("Paramètres", "Ctrl + B", "Masquer ou afficher le menu"),
        new("Éditeurs de widget et de la Switch", "Ctrl + Z", "Annuler"),
        new("Éditeurs de widget et de la Switch", "Ctrl + Y  ou  Ctrl + Maj + Z", "Rétablir"),
        new("Éditeurs de widget et de la Switch", "Alt (en glissant)", "Placer un élément sans accroche"),
        new("Éditeurs de widget et de la Switch", "Ctrl + clic", "Sélectionner plusieurs éléments"),
        new("Barre de recherche", "↑  ↓", "Choisir un résultat"),
        new("Barre de recherche", "Entrée", "Lancer le résultat choisi"),
        new("Barre de recherche", "Tab", "Compléter avec le résultat choisi"),
        new("Barre de recherche", "Échap", "Effacer le texte, remonter d'un dossier ou fermer"),
        new("Mode console", consoleHotkey, "Quitter le mode console, de n'importe où (réglable dans Mode console › Manette et lancement)"),
    };

    private void InitSystemPage()
    {
        var gesture = HotkeyGesture.Parse(_widgetManager.Config.Console.EmergencyHotkey);
        var text = (Brush)FindResource("UiText");
        var rows = ShortcutsHost.Children;
        rows.Add(new SettingRow { Description = "Liste en lecture seule des raccourcis d'OXYN. Les raccourcis des tuiles de la Switch se règlent sur chaque tuile." });
        string? scope = null;
        foreach (var shortcut in KeyboardShortcuts(gesture?.ToString() ?? "Aucun raccourci"))
        {
            if (shortcut.Scope != scope)
            {
                scope = shortcut.Scope;
                rows.Add(new TextBlock
                {
                    Text = scope, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = text, Margin = new Thickness(0, 14, 0, 2)
                });
            }
            var keys = new Border
            {
                Background = (Brush)FindResource("InputBg"), BorderBrush = (Brush)FindResource("InputBorder"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Padding = new Thickness(9, 3, 9, 3), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = shortcut.Keys, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Foreground = text }
            };
            rows.Add(new SettingRow { Label = shortcut.Action, Content = keys });
        }
    }
}
