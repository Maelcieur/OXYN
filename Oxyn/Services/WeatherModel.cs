using System.Globalization;

namespace Oxyn.Services;

/// <summary>Unité proposée dans les réglages : identifiant stocké dans la configuration et libellé affiché.</summary>
public sealed record WeatherUnitInfo(string Id, string Label);

/// <summary>
/// Unités du module Météo. L'API répond toujours en °C et en km/h ; la conversion se fait à l'affichage, donc changer d'unité
/// ne demande aucune nouvelle lecture.
/// </summary>
public static class WeatherUnits
{
    public const string Celsius = "c", Fahrenheit = "f", Kmh = "kmh", Ms = "ms", Mph = "mph";

    public static readonly IReadOnlyList<WeatherUnitInfo> Temperatures = new[]
    {
        new WeatherUnitInfo(Celsius, "Degrés Celsius (°C)"),
        new WeatherUnitInfo(Fahrenheit, "Degrés Fahrenheit (°F)"),
    };

    public static readonly IReadOnlyList<WeatherUnitInfo> Winds = new[]
    {
        new WeatherUnitInfo(Kmh, "Kilomètres par heure (km/h)"),
        new WeatherUnitInfo(Ms, "Mètres par seconde (m/s)"),
        new WeatherUnitInfo(Mph, "Miles par heure (mph)"),
    };

    public static string NormalizeTemperature(string? id) => id == Fahrenheit ? Fahrenheit : Celsius;

    public static string NormalizeWind(string? id) => id is Ms or Mph ? id : Kmh;

    /// <summary>Température en °C convertie dans l'unité choisie.</summary>
    public static double Temperature(double celsius, string? unit)
        => NormalizeTemperature(unit) == Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    /// <summary>Vitesse en km/h convertie dans l'unité choisie.</summary>
    public static double Wind(double kmh, string? unit) => NormalizeWind(unit) switch
    {
        Ms => kmh / 3.6,
        Mph => kmh / 1.609344,
        _ => kmh
    };

    public static string WindSuffix(string? unit) => NormalizeWind(unit) switch { Ms => "m/s", Mph => "mph", _ => "km/h" };

    /// <summary>« 12° » (arrondie, sans « -0 »).</summary>
    public static string TemperatureText(double celsius, string? unit)
    {
        var value = Math.Round(Temperature(celsius, unit));
        if (value == 0) value = 0; // évite « -0 »
        return value.ToString("0", WeatherFormat.Fr) + "°";
    }

    /// <summary>« 14 km/h », « 3,9 m/s » (une décimale pour les mètres par seconde).</summary>
    public static string WindText(double kmh, string? unit)
    {
        var u = NormalizeWind(unit);
        var value = Wind(kmh, u);
        return (u == Ms ? Math.Round(value, 1).ToString("0.0", WeatherFormat.Fr) : Math.Round(value).ToString("0", WeatherFormat.Fr)) + " " + WindSuffix(u);
    }
}

/// <summary>Une heure de la prévision heure par heure.</summary>
public sealed record WeatherHour(DateTime Time, double Temperature, int Code, bool IsDay, int? PrecipProbability = null, double? Precip = null, double? Uv = null);

/// <summary>Réglages du module Météo tels que les lit le module au moment d'afficher.</summary>
public sealed record WeatherOptions(
    int Days, bool Hourly, int Hours,
    bool Feels, bool Humidity, bool Wind, bool WindDirection, bool Rain, bool Uv, bool Pressure,
    string TemperatureUnit, string WindUnit, bool ShowUpdated, bool AnimateIcons, bool AnimateSmallIcons = false)
{
    public static WeatherOptions From(ExtraWidgetSettings s) => new(
        s.WeatherDays, s.WeatherHourly, s.WeatherHours,
        s.WeatherFeels, s.WeatherHumidity, s.WeatherWind, s.WeatherWindDirection, s.WeatherRain, s.WeatherUv, s.WeatherPressure,
        s.WeatherTemperatureUnit, s.WeatherWindUnit, s.WeatherShowUpdated, s.WeatherAnimateIcons, s.WeatherAnimateSmallIcons);
}

/// <summary>État de fraîcheur des données affichées.</summary>
public enum WeatherFreshness { Fresh, Stale, Offline }

/// <summary>Calculs et textes purs du module Météo (aucune dépendance à WPF) : informations choisies, heures, jours, fraîcheur, requête.</summary>
public static class WeatherFormat
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public const int MaxDays = 7, MaxHours = 24, DefaultDays = 5, DefaultHours = 6;

    /// <summary>Jours à demander à l'API : ceux affichés, assez pour couvrir les heures voulues, et au moins aujourd'hui et demain (module Soleil).</summary>
    public static int RequiredDays(int days, bool hourly, int hours)
    {
        var forHours = hourly ? (int)Math.Ceiling((23 + Math.Clamp(hours, 1, MaxHours)) / 24.0) : 0;
        return Math.Clamp(Math.Max(Math.Max(days, forHours), 2), 1, MaxDays);
    }

    /// <summary>Direction d'où vient le vent en points cardinaux français (N, NE, E, SE, S, SO, O, NO).</summary>
    public static string Compass(double degrees)
    {
        var names = new[] { "N", "NE", "E", "SE", "S", "SO", "O", "NO" };
        var d = ((degrees % 360) + 360) % 360;
        return names[(int)Math.Round(d / 45) % 8];
    }

    /// <summary>« 14 h ».</summary>
    public static string HourLabel(DateTime t) => $"{t.Hour.ToString(Fr)} h";

    /// <summary>« Auj. » pour aujourd'hui, sinon le jour abrégé (« Lun. »).</summary>
    public static string DayLabel(DateTime date, DateTime today)
    {
        if (date.Date == today.Date) return "Auj.";
        var text = date.ToString("ddd", Fr);
        return text.Length == 0 ? text : char.ToUpper(text[0], Fr) + text[1..];
    }

    /// <summary>Quantité de pluie : « 0,3 mm », « 12 mm ».</summary>
    public static string PrecipText(double mm) => (mm < 10 ? Math.Round(mm, 1).ToString("0.#", Fr) : Math.Round(mm).ToString("0", Fr)) + " mm";

    /// <summary>
    /// Les informations choisies, dans l'ordre, sous forme de lignes de deux informations au plus
    /// (« Ressenti 10° · Humidité 81 % » puis « Vent 14 km/h NO »). Une information absente de la réponse de l'API est omise.
    /// </summary>
    public static IReadOnlyList<string> DetailLines(WeatherSnapshot w, WeatherOptions o)
    {
        var items = new List<string>();
        if (o.Feels) items.Add("Ressenti " + WeatherUnits.TemperatureText(w.FeelsLike, o.TemperatureUnit));
        if (o.Humidity) items.Add($"Humidité {w.Humidity.ToString(Fr)} %");
        if (o.Wind)
        {
            var text = "Vent " + WeatherUnits.WindText(w.Wind, o.WindUnit);
            if (o.WindDirection && w.WindDirection is { } direction) text += " " + Compass(direction);
            items.Add(text);
        }
        else if (o.WindDirection && w.WindDirection is { } onlyDirection)
            items.Add("Vent " + Compass(onlyDirection));
        if (o.Rain && RainText(w) is { } rain) items.Add(rain);
        if (o.Uv && w.Uv is { } uv) items.Add("UV " + Math.Round(uv).ToString("0", Fr));
        if (o.Pressure && w.Pressure is { } pressure) items.Add($"{Math.Round(pressure).ToString("0", Fr)} hPa");

        var lines = new List<string>();
        for (var i = 0; i < items.Count; i += 2)
            lines.Add(i + 1 < items.Count ? items[i] + " · " + items[i + 1] : items[i]);
        return lines;
    }

    /// <summary>« Pluie 40 % · 2,1 mm » : probabilité de l'heure en cours et cumul du jour (l'un ou l'autre selon ce que l'API a donné).</summary>
    public static string? RainText(WeatherSnapshot w)
    {
        var probability = w.PrecipProbability ?? w.Days.FirstOrDefault()?.PrecipProbability;
        var quantity = w.Days.FirstOrDefault()?.PrecipSum ?? w.Precip;
        if (probability is null && quantity is null) return null;
        var parts = new List<string>();
        if (probability is { } p) parts.Add($"{p.ToString(Fr)} %");
        if (quantity is { } q) parts.Add(PrecipText(q));
        return "Pluie " + string.Join(" · ", parts);
    }

    /// <summary>Heures à afficher : à partir de l'heure en cours dans la ville, au plus <paramref name="count"/>.</summary>
    public static IReadOnlyList<WeatherHour> NextHours(WeatherSnapshot w, int count)
    {
        if (w.Hours is not { Count: > 0 } hours) return Array.Empty<WeatherHour>();
        var from = (w.PlaceTime ?? w.Time);
        from = new DateTime(from.Year, from.Month, from.Day, from.Hour, 0, 0);
        return hours.Where(h => h.Time >= from).Take(Math.Clamp(count, 1, MaxHours)).ToList();
    }

    /// <summary>Fraîcheur : hors ligne si la dernière lecture a échoué, ancienne au-delà de <see cref="Widgets.DataFreshness.StaleAfter"/>.</summary>
    public static WeatherFreshness Freshness(DateTime updatedAt, bool offline, DateTime now)
    {
        if (offline) return WeatherFreshness.Offline;
        return now - updatedAt > Widgets.DataFreshness.StaleAfter ? WeatherFreshness.Stale : WeatherFreshness.Fresh;
    }

    /// <summary>
    /// Ligne de mise à jour : « Mis à jour à 14:32 » ; « Données anciennes · mises à jour à 13:50 (il y a 42 min) » quand elles sont périmées ;
    /// « Hors ligne · mises à jour à 13:50 » quand la lecture échoue. Null si rien à dire (heure non demandée et données fraîches).
    /// </summary>
    public static string? UpdatedLine(DateTime? updatedAt, bool offline, DateTime now, bool showUpdated)
    {
        if (updatedAt is not { } at) return offline ? "Hors ligne" : null;
        var time = at.ToString("HH:mm", Fr);
        switch (Freshness(at, offline, now))
        {
            case WeatherFreshness.Offline:
                return now - at < TimeSpan.FromMinutes(1) ? "Hors ligne" : $"Hors ligne · mises à jour à {time}";
            case WeatherFreshness.Stale:
                return $"Données anciennes · mises à jour à {time} ({Widgets.DataFreshness.Age(now - at)})";
            default:
                return showUpdated ? $"Mis à jour à {time}" : null;
        }
    }
}
