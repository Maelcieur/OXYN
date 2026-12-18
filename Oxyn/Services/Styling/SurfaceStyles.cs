namespace Oxyn.Services.Styling;

/// <summary>
/// Les écrans qui suivent le thème (alertes, barre de raccourcis, barre de recherche, Switch, console) : identifiants des modules du
/// catalogue qui les portent, et outils communs de migration et de normalisation de leurs valeurs propres.
/// </summary>
public static class SurfaceStyles
{
    public const string Alerts = "alerts", Dock = "shortcuts", Search = "searchbar", Deck = "deck", Console = "console";

    /// <summary>Identifiants de module du catalogue qui sont des écrans à style en cascade.</summary>
    public static readonly IReadOnlySet<string> Modules = new HashSet<string>(StringComparer.Ordinal) { Alerts, Dock, Search, Deck, Console };

    public static bool IsSurface(string? moduleId) => moduleId is not null && Modules.Contains(moduleId);

    /// <summary>
    /// Ne garde dans <paramref name="values"/> que les clés de <paramref name="module"/> au bon type, ramenées dans la plage du catalogue
    /// (profil importé, fichier modifié à la main). Renvoie vrai si quelque chose a changé.
    /// </summary>
    public static bool Normalize(StyleValues values, string module)
    {
        var changed = false;
        foreach (var key in values.Keys.ToList())
        {
            var property = StyleCatalog.Find(key);
            if (property is null || property.Module != module || !property.TryNormalize(values.GetRaw(key), out var normalized))
            {
                values.Clear(key);
                changed = true;
                continue;
            }
            if (!Equals(normalized, values.GetRaw(key)))
            {
                values.Set(key, normalized);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Barre de raccourcis d'avant la refonte : sa carte et son contour étaient en dur (#232530 et blanc). Elle suit désormais la carte du
    /// thème ; ces deux couleurs sont figées quand le thème donnerait un autre aspect, pour que rien ne change. Renvoie vrai si une valeur est posée.
    /// </summary>
    public static bool PinOldDock(ModuleAppearance dockLook, StyleValues theme)
    {
        var changed = false;
        if (!SameColor(theme.GetString("card.color"), "#FF232530") && !dockLook.Style.Has("dock.color"))
        {
            dockLook.Style.Set("dock.color", "#FF232530");
            changed = true;
        }
        if (!SameColor(theme.GetString("card.border.color"), "#FFFFFFFF") && !dockLook.Style.Has("dock.border.color"))
        {
            dockLook.Style.Set("dock.border.color", "#FFFFFFFF");
            changed = true;
        }
        return changed;
    }

    private static bool SameColor(string? a, string b)
        => string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || (a is { Length: 7 } && string.Equals("#FF" + a[1..], b, StringComparison.OrdinalIgnoreCase));
}
