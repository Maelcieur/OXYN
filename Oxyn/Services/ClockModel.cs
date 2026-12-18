using System.Globalization;

namespace Oxyn.Services;

/// <summary>Style de l'horloge : identifiant stocké dans la configuration et libellé affiché.</summary>
public sealed record ClockStyleInfo(string Id, string Label);

/// <summary>
/// Liste des styles du module Horloge. Pour en ajouter un : une ligne ici, puis une classe qui implémente <c>IClockStyle</c>
/// dans <c>Widgets/ClockWidgetContent.cs</c> et son entrée dans <c>ClockStyleFactory</c>.
/// </summary>
public static class ClockStyles
{
    public const string Tiles = "tiles", Round = "round", Digital = "digital", Flip = "flip";

    public static readonly IReadOnlyList<ClockStyleInfo> All = new[]
    {
        new ClockStyleInfo(Tiles, "À cases"),
        new ClockStyleInfo(Round, "Ronde"),
        new ClockStyleInfo(Digital, "Numérique"),
        new ClockStyleInfo(Flip, "À volets"),
    };

    /// <summary>Identifiant connu, sinon le style par défaut (à cases).</summary>
    public static string Normalize(string? id) => All.Any(s => s.Id == id) ? id! : Tiles;

    /// <summary>Style qui remplace un ancien module d'horloge (« tileclock », « analogclock », « digitalclock »), null pour tout autre identifiant.</summary>
    public static string? FromLegacyModule(string? moduleId) => moduleId switch
    {
        "tileclock" => Tiles,
        "analogclock" => Round,
        "digitalclock" => Digital,
        _ => null
    };

    /// <summary>Anciens identifiants de modules d'horloge, dans l'ordre des styles.</summary>
    public static readonly IReadOnlyList<string> LegacyModules = new[] { "tileclock", "analogclock", "digitalclock" };
}

/// <summary>Réglages communs à tous les styles, tels que les lit un style au moment d'afficher.</summary>
public sealed record ClockOptions(bool Hour12, bool Seconds, bool ShowDate, string DateFormat, bool Smooth, string Label, string TileColor)
{
    public static ClockOptions From(ExtraWidgetSettings s)
        => new(s.ClockHour12, s.ClockSeconds, s.ClockShowDate, s.ClockDateFormat, s.ClockSmooth, s.ClockLabel?.Trim() ?? "", s.TileClockColor);
}

/// <summary>Calculs purs de l'horloge (aucune dépendance à WPF) : heure d'un fuseau, formats 12 h et 24 h, date, angles des aiguilles.</summary>
public static class ClockFormat
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public const string DefaultDateFormat = "long";

    /// <summary>Formats de date proposés : identifiant stocké, modèle .NET, libellé.</summary>
    public static readonly IReadOnlyList<(string Id, string Pattern, string Label)> DateFormats = new[]
    {
        ("long", "dddd d MMMM", "Complet (lundi 3 mars)"),
        ("medium", "ddd d MMM", "Abrégé (lun. 3 mars)"),
        ("short", "dd/MM/yyyy", "Numérique (03/03/2025)"),
        ("weekday", "dddd", "Jour seul (lundi)"),
    };

    public static string NormalizeDateFormat(string? id) => DateFormats.Any(f => f.Id == id) ? id! : DefaultDateFormat;

    // ---------- Fuseaux horaires ----------

    /// <summary>Fuseau Windows d'identifiant donné ; null si l'identifiant est vide (fuseau de l'ordinateur) ou inconnu.</summary>
    public static TimeZoneInfo? FindZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { return null; }
    }

    /// <summary>
    /// Heure affichée dans le fuseau demandé. <paramref name="now"/> est l'heure de l'ordinateur (ou un instant UTC si son Kind l'indique) ;
    /// sans fuseau (ou fuseau inconnu), l'heure de l'ordinateur est rendue telle quelle. Le résultat a un Kind « non précisé ».
    /// </summary>
    public static DateTime ZoneTime(DateTime now, string? zoneId)
    {
        var zone = FindZone(zoneId);
        if (now.Kind == DateTimeKind.Utc)
            return zone is null ? TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.Local) : TimeZoneInfo.ConvertTimeFromUtc(now, zone);
        var local = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
        return zone is null ? local : TimeZoneInfo.ConvertTime(local, TimeZoneInfo.Local, zone);
    }

    /// <summary>Fuseaux du système triés par décalage : identifiant et libellé (« (UTC+01:00) Paris »).</summary>
    public static IReadOnlyList<(string Id, string Label)> SystemZones()
    {
        try
        {
            return TimeZoneInfo.GetSystemTimeZones()
                .OrderBy(z => z.BaseUtcOffset).ThenBy(z => z.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(z => (z.Id, z.DisplayName))
                .ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Array.Empty<(string, string)>();
        }
    }

    // ---------- Texte ----------

    /// <summary>Heures sur 2 chiffres (cases) ; sur 12 heures : 1 à 12.</summary>
    public static string Hours(DateTime t, bool hour12) => HourValue(t, hour12).ToString("00", Fr);

    /// <summary>Heures sans zéro devant en 12 h (« 3:07 »), sur 2 chiffres en 24 h (« 03:07 »).</summary>
    public static string HoursAndMinutes(DateTime t, bool hour12)
        => hour12 ? $"{HourValue(t, true).ToString(Fr)}:{t.Minute.ToString("00", Fr)}" : t.ToString("HH:mm", Fr);

    public static string Minutes(DateTime t) => t.ToString("mm", Fr);

    public static string Seconds(DateTime t) => t.ToString("ss", Fr);

    /// <summary>« AM » ou « PM ».</summary>
    public static string Period(DateTime t) => t.Hour < 12 ? "AM" : "PM";

    /// <summary>Heure complète pour les tests et les infobulles : « 15:04:05 » ou « 3:04:05 PM ».</summary>
    public static string Full(DateTime t, bool hour12, bool seconds)
        => HoursAndMinutes(t, hour12) + (seconds ? ":" + Seconds(t) : "") + (hour12 ? " " + Period(t) : "");

    private static int HourValue(DateTime t, bool hour12) => hour12 ? (t.Hour % 12 == 0 ? 12 : t.Hour % 12) : t.Hour;

    /// <summary>Date au format choisi, première lettre en majuscule (« Lundi 3 mars »).</summary>
    public static string Date(DateTime t, string? format)
    {
        var pattern = DateFormats.FirstOrDefault(f => f.Id == NormalizeDateFormat(format)).Pattern;
        var text = t.ToString(pattern, Fr);
        return text.Length == 0 ? text : char.ToUpper(text[0], Fr) + text[1..];
    }

    // ---------- Aiguilles ----------

    /// <summary>
    /// Angles en degrés (0 = midi, sens horaire) des aiguilles des heures, des minutes et des secondes.
    /// Trotteuse saccadée : elle saute à la seconde ; fluide : elle suit les millisecondes.
    /// </summary>
    public static (double Hour, double Minute, double Second) Angles(DateTime t, bool smooth)
        => (t.Hour % 12 * 30 + t.Minute * 0.5 + t.Second / 120.0,
            t.Minute * 6 + t.Second * 0.1,
            t.Second * 6 + (smooth ? t.Millisecond * 0.006 : 0));
}
