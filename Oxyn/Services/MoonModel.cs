using System.Globalization;

namespace Oxyn.Services;

/// <summary>Style du disque de la Lune : photo (carte de la NASA, affichage d'origine), dessin (aplats) ou réaliste (textures dessinées en code).</summary>
public static class MoonStyles
{
    public const string Photo = "photo", Drawing = "drawing", Realistic = "realistic";

    public static readonly IReadOnlyList<WeatherUnitInfo> All = new[]
    {
        new WeatherUnitInfo(Photo, "Photo"),
        new WeatherUnitInfo(Drawing, "Dessin"),
        new WeatherUnitInfo(Realistic, "Réaliste (dessiné)"),
    };

    public static string Normalize(string? id) => id is Drawing or Realistic ? id : Photo;
}

/// <summary>Prochaines phases listées : les trois suivantes parmi les quatre principales (affichage d'origine), seulement nouvelle et pleine lune, ou aucune.</summary>
public static class MoonNextModes
{
    public const string Three = "three", NewFull = "newfull", None = "none";

    public static readonly IReadOnlyList<WeatherUnitInfo> All = new[]
    {
        new WeatherUnitInfo(Three, "Les trois prochaines phases"),
        new WeatherUnitInfo(NewFull, "Nouvelle lune et pleine lune"),
        new WeatherUnitInfo(None, "Aucune"),
    };

    public static string Normalize(string? id) => id is NewFull or None ? id : Three;
}

/// <summary>Réglages du module Lune tels que les lit le module au moment d'afficher.</summary>
public sealed record MoonOptions(bool Phase, bool Illumination, bool Age, string Next, bool RiseSet, bool Distance,
    double Size, bool Halo, double HaloSize, double HaloOpacity, string Style, bool Animate)
{
    public static MoonOptions From(ExtraWidgetSettings s) => new(
        s.MoonShowPhase, s.MoonShowIllumination, s.MoonShowAge, s.MoonNext, s.MoonShowRiseSet, s.MoonShowDistance,
        s.MoonSize, s.MoonHalo, s.MoonHaloSize, s.MoonHaloOpacity, s.MoonStyle, s.MoonAnimate);
}

/// <summary>Une phase à venir (nom et instant UTC).</summary>
public sealed record MoonUpcoming(string Name, DateTime Utc);

/// <summary>Tout ce que le module Lune affiche à un instant donné (calculé une fois, relu tant que rien ne change).</summary>
public sealed record MoonSnapshot(DateTime Utc, double Age, double Illumination, string PhaseName, bool Waxing, double DistanceKm,
    IReadOnlyList<MoonUpcoming> Upcoming, MoonDay Day);

/// <summary>Calculs et textes purs du module Lune (aucune dépendance à WPF).</summary>
public static class MoonModel
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Intervalle minimal entre deux recalculs : la phase affichée (pourcentage, âge à 0,1 jour) change au mieux toutes les quelques heures.</summary>
    public static readonly TimeSpan RecomputeEvery = TimeSpan.FromMinutes(10);

    /// <summary>Écart d'âge (en jours) à partir duquel le disque s'anime vers la nouvelle phase (réveil du PC, changement d'ordinateur, premier affichage).</summary>
    public const double TransitionThreshold = 0.4;

    private static readonly (double Fraction, string Name)[] Principal =
    {
        (0.0, "Nouvelle lune"), (0.25, "Premier quartier"), (0.5, "Pleine lune"), (0.75, "Dernier quartier")
    };

    /// <summary>État de la Lune à l'instant donné pour le lieu donné (<paramref name="day"/> : lever et coucher déjà calculés pour ce jour et ce lieu).</summary>
    public static MoonSnapshot Compute(DateTime utc, AstroPlace place, MoonDay? day = null)
    {
        var u = AstroTime.AsUtc(utc);
        var age = MoonPhase.Age(u);
        var upcoming = Principal
            .Select(p => new MoonUpcoming(p.Name, MoonCalc.NextPhase(u, p.Fraction)))
            .OrderBy(p => p.Utc)
            .ToList();
        return new MoonSnapshot(u, age, MoonPhase.Illumination(age), MoonPhase.Name(age), MoonPhase.Waxing(age), MoonCalc.DistanceKm(u),
            upcoming, day ?? MoonCalc.Day(place.ToLocal(u), place));
    }

    /// <summary>Le disque doit-il s'animer entre deux âges ? (phase très différente : premier affichage, reprise après une longue veille.)</summary>
    public static bool NeedsTransition(double fromAge, double toAge)
    {
        var d = Math.Abs(toAge - fromAge);
        d = Math.Min(d, MoonPhase.SynodicMonth - d);
        return d >= TransitionThreshold;
    }

    /// <summary>Âge de départ et d'arrivée d'une transition : le disque avance toujours dans le sens des phases (jamais à reculons).</summary>
    public static (double From, double To) TransitionPath(double fromAge, double toAge)
        => (fromAge, toAge < fromAge ? toAge + MoonPhase.SynodicMonth : toAge);

    /// <summary>« Éclairée à 57 % · âge 8,3 jours » selon les informations choisies ; null si rien n'est demandé.</summary>
    public static string? DetailsLine(MoonSnapshot s, MoonOptions o)
    {
        var parts = new List<string>();
        if (o.Illumination) parts.Add($"Éclairée à {s.Illumination * 100:0} %");
        if (o.Age) parts.Add($"âge {s.Age.ToString("0.0", Fr)} jours");
        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    /// <summary>Phases à venir selon le mode choisi, une par ligne (« Pleine lune : Mar. 24 déc., 01:00 », heure du PC).</summary>
    public static IReadOnlyList<string> NextLines(MoonSnapshot s, MoonOptions o)
    {
        IEnumerable<MoonUpcoming> list = MoonNextModes.Normalize(o.Next) switch
        {
            MoonNextModes.None => Array.Empty<MoonUpcoming>(),
            MoonNextModes.NewFull => s.Upcoming.Where(p => p.Name is "Nouvelle lune" or "Pleine lune"),
            _ => s.Upcoming.Take(3)
        };
        return list.Select(p => $"{p.Name} : {Capitalize(p.Utc.ToLocalTime().ToString("ddd d MMM, HH:mm", Fr))}").ToList();
    }

    /// <summary>« Lever 17:42 · Coucher 06:10 » à l'heure du lieu (le nom de la zone est ajouté quand elle diffère de celle du PC).</summary>
    public static string RiseSetLine(MoonSnapshot s, AstroPlace place)
    {
        string T(DateTime? utc) => utc is { } u ? place.ToLocal(u).ToString("HH:mm", Fr) : "--";
        var text = $"Lever {T(s.Day.Rise)}  ·  Coucher {T(s.Day.Set)}";
        var pcOffset = (int)TimeZoneInfo.Local.GetUtcOffset(s.Utc).TotalSeconds;
        if (!place.IsPc && place.OffsetSeconds(s.Utc) != pcOffset) text += $" ({AstroTime.OffsetLabel(place.OffsetSeconds(s.Utc))})";
        return text;
    }

    public static string DistanceLine(MoonSnapshot s) => "Distance " + MoonCalc.DistanceText(s.DistanceKm);

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Fr) + text[1..];
}
