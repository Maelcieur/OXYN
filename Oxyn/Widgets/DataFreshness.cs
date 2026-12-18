using System.Windows;
using System.Windows.Controls;

namespace Oxyn.Widgets;

/// <summary>
/// Fraîcheur des données affichées (météo, air, capteurs) : une valeur ancienne ou une source hors ligne ne doit pas
/// passer pour une mesure fraîche. Même idée que le badge du module Claude.
/// </summary>
public static class DataFreshness
{
    /// <summary>Au-delà, des données sans erreur déclarée sont signalées comme anciennes (la météo se relit toutes les 15 min).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(20);

    /// <summary>« Il y a 5 min », « il y a 2 h 10 », « à l'instant ».</summary>
    public static string Age(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1)) return "à l'instant";
        if (age < TimeSpan.FromHours(1)) return $"il y a {(int)age.TotalMinutes} min";
        if (age < TimeSpan.FromDays(1)) return $"il y a {(int)age.TotalHours} h {age.Minutes:00}";
        return $"il y a {(int)age.TotalDays} j";
    }

    /// <summary>
    /// Texte du badge, ou null si tout va bien : « Hors ligne · mis à jour il y a 12 min » quand la source échoue,
    /// « Mis à jour il y a 40 min » quand les données sont simplement anciennes.
    /// </summary>
    public static string? Badge(DateTime? updatedAt, bool offline, DateTime now)
    {
        if (updatedAt is not { } at) return offline ? "Hors ligne" : null;
        var age = now - at;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        if (offline) return age < TimeSpan.FromMinutes(1) ? "Hors ligne" : $"Hors ligne · mis à jour {Age(age)}";
        return age > StaleAfter ? $"Mis à jour {Age(age)}" : null;
    }

    /// <summary>Affiche ou masque un badge (TextBlock) selon <see cref="Badge"/>.</summary>
    public static void Show(TextBlock badge, DateTime? updatedAt, bool offline, DateTime now)
    {
        var text = Badge(updatedAt, offline, now);
        if (badge.Text != (text ?? "")) badge.Text = text ?? "";
        var visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (badge.Visibility != visibility) badge.Visibility = visibility;
    }

    /// <summary>
    /// Module alimenté par des capteurs dont la lecture échoue : atténué avec une infobulle donnant l'heure des dernières
    /// valeurs fiables (rétabli dès que la lecture reprend).
    /// </summary>
    public static void MarkStale(FrameworkElement content, bool stale, DateTime? lastOk)
    {
        content.Opacity = stale ? 0.55 : 1;
        content.ToolTip = stale
            ? (lastOk is { } at ? $"Lecture des capteurs en échec : valeurs de {at:HH:mm}." : "Lecture des capteurs en échec.")
            : null;
    }
}
