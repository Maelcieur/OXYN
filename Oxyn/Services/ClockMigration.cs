using Oxyn.Services.Styling;

namespace Oxyn.Services;

/// <summary>
/// Migration des anciens modules d'horloge (« tileclock », « analogclock », « digitalclock ») et de l'horloge propre à la Switch
/// vers le module unique « clock » : style, position, apparence et réglages de l'horloge à cases sont conservés.
/// À sens unique et idempotente (<see cref="ExtraWidgetSettings.ClockVersion"/>).
/// </summary>
public static class ClockMigration
{
    public const string ModuleId = "clock";

    /// <summary>Migre la configuration sur place. Renvoie vrai si quelque chose a changé.</summary>
    public static bool Run(AppConfig c)
    {
        var extra = c.WidgetExtras;
        if (extra.ClockVersion >= 1) return false;

        var legacy = ClockStyles.LegacyModules;
        var deckPages = c.Deck.Pages;

        // Ancienne horloge de la Switch : l'élément « clock » de chaque page, avec l'opacité de son fond.
        var deckClockPages = deckPages.Where(p => p.Elements.Any(e => e.Id == ModuleId)).ToList();
        var deckClockVisible = deckClockPages.Any(p => p.Elements.Any(e => e.Id == ModuleId && e.Visible));

        // Le module que l'utilisateur voyait : celui du bureau affiché, sinon celui d'une page de la Switch, sinon le dernier retenu.
        var chosen = c.Layout.FirstOrDefault(w => legacy.Contains(w.Id) && w.Visible)?.Id
                     ?? deckPages.SelectMany(p => p.Elements).FirstOrDefault(e => legacy.Contains(e.Id) && e.Visible)?.Id
                     ?? c.FamilyParts.GetValueOrDefault("clock")?.FirstOrDefault(legacy.Contains)
                     ?? c.Layout.FirstOrDefault(w => legacy.Contains(w.Id))?.Id;
        var fromDeckClock = chosen is null && deckClockVisible;
        if (chosen is null)
            chosen = fromDeckClock ? "digitalclock" : "tileclock";

        var style = ClockStyles.FromLegacyModule(chosen)!;
        extra.ClockStyle = style;
        extra.ClockSeconds = style == ClockStyles.Tiles ? extra.TileClockSeconds : !fromDeckClock;
        extra.ClockShowDate = style != ClockStyles.Tiles;

        // Bureau : position et apparence du module choisi.
        RenameLayout(c.Layout, chosen);
        RenameAppearance(c.Modules, chosen);
        RenameAppearance(c.Deck.Modules, chosen);
        c.FamilyParts.Remove("clock");

        // Switch : un seul élément « clock » par page (l'ancien module choisi, sinon l'ancienne horloge de la Switch).
        foreach (var page in deckPages)
        {
            var olds = page.Elements.Where(e => legacy.Contains(e.Id)).ToList();
            if (olds.Count == 0) continue;
            var existing = page.Elements.FirstOrDefault(e => e.Id == ModuleId);
            var pick = olds.FirstOrDefault(e => e.Visible) ?? olds[0];
            page.Elements.RemoveAll(olds.Contains);
            if (existing is null || (!existing.Visible && pick.Visible))
            {
                if (existing is not null) page.Elements.Remove(existing);
                pick.Id = ModuleId;
                page.Elements.Add(pick);
            }
        }

        // Opacité du fond de l'ancienne horloge de la Switch : devient l'opacité de la carte du module sur la Switch.
        var faded = deckClockPages.Select(p => p.ClockOpacity).Where(o => o < 0.999).DefaultIfEmpty(1).Min();
        if (faded < 0.999 && !c.Deck.Modules.ContainsKey(ModuleId))
        {
            var panel = StyleAdapters.ToTheme(c.Style).PanelOpacity;
            var look = new ModuleAppearance { FollowDesktop = false };
            look.Style.Set("card.opacity", Math.Round(panel * Math.Clamp(faded, 0, 1), 3));
            c.Deck.Modules[ModuleId] = look;
        }

        extra.ClockVersion = 1;
        return true;
    }

    /// <summary>Profil enregistré avant le module unique : ses apparences et positions d'horloge passent sous l'identifiant « clock ».</summary>
    public static void MigrateProfile(Profile profile)
    {
        var legacy = ClockStyles.LegacyModules;
        var chosen = profile.Layout.FirstOrDefault(w => legacy.Contains(w.Id) && w.Visible)?.Id
                     ?? legacy.FirstOrDefault(profile.Modules.ContainsKey)
                     ?? legacy.FirstOrDefault(profile.DeckModules.ContainsKey)
                     ?? profile.Layout.FirstOrDefault(w => legacy.Contains(w.Id))?.Id;
        if (chosen is null) return;
        RenameLayout(profile.Layout, chosen);
        RenameAppearance(profile.Modules, chosen);
        RenameAppearance(profile.DeckModules, chosen);
    }

    private static void RenameLayout(List<WidgetPosition> layout, string chosen)
    {
        var legacy = ClockStyles.LegacyModules;
        var keep = layout.FirstOrDefault(w => w.Id == chosen) ?? layout.FirstOrDefault(w => legacy.Contains(w.Id));
        if (keep is null) return;
        layout.RemoveAll(w => legacy.Contains(w.Id));
        if (layout.All(w => w.Id != ModuleId))
            layout.Add(new WidgetPosition { Id = ModuleId, X = keep.X, Y = keep.Y, Visible = keep.Visible });
    }

    private static void RenameAppearance(Dictionary<string, ModuleAppearance> modules, string chosen)
    {
        var legacy = ClockStyles.LegacyModules;
        ModuleAppearance? source = modules.GetValueOrDefault(chosen);
        if (source is null)
            foreach (var id in legacy)
                if (modules.TryGetValue(id, out var other) && other is not null) { source = other; break; }
        foreach (var id in legacy) modules.Remove(id);
        if (source is not null && !modules.ContainsKey(ModuleId)) modules[ModuleId] = source;
    }
}
