using System.Globalization;

namespace Oxyn.Services;

/// <summary>Échelle de l'indice : européen (EAQI, 0 à 100 et plus) ou américain (AQI, 0 à 500).</summary>
public static class AirScales
{
    public const string Eu = "eu", Us = "us";

    public static readonly IReadOnlyList<WeatherUnitInfo> All = new[]
    {
        new WeatherUnitInfo(Eu, "Indice européen (0 = excellent)"),
        new WeatherUnitInfo(Us, "Indice américain (AQI)"),
    };

    public static string Normalize(string? id) => id == Us ? Us : Eu;

    public static string Caption(string scale) => Normalize(scale) == Us ? "Indice américain (0 = bon)" : "Indice européen (0 = excellent)";
}

/// <summary>Forme de l'indicateur : anneau (affichage d'origine), barre ou simple chiffre.</summary>
public static class AirShapes
{
    public const string Ring = "ring", Bar = "bar", Number = "number";

    public static readonly IReadOnlyList<WeatherUnitInfo> All = new[]
    {
        new WeatherUnitInfo(Ring, "Anneau"),
        new WeatherUnitInfo(Bar, "Barre"),
        new WeatherUnitInfo(Number, "Chiffre"),
    };

    public static string Normalize(string? id) => id is Bar or Number ? id : Ring;
}

/// <summary>Un niveau de l'échelle : numéro (1 à 6), libellé et couleur (#AARRGGBB).</summary>
public sealed record AirLevelInfo(int Level, string Label, string Color);

/// <summary>Niveaux des deux échelles, couleurs officielles et couleurs choisies par l'utilisateur (une par niveau, de 1 à 6).</summary>
public static class AirLevels
{
    public const int Count = 6;

    /// <summary>Couleurs de l'échelle européenne (valeurs d'origine du module ; défauts des six réglages de couleur).</summary>
    public static readonly string[] EuColors = { "#FF50F0E6", "#FF50CCAA", "#FFF0E641", "#FFFF5050", "#FFC8285A", "#FF9B3FB4" };

    /// <summary>Couleurs officielles de l'AQI américain : vert, jaune, orange, rouge, violet, marron.</summary>
    public static readonly string[] UsColors = { "#FF00E400", "#FFFFFF00", "#FFFF7E00", "#FFFF0000", "#FF8F3F97", "#FF7E0023" };

    private static readonly string[] EuLabels = { "Bon", "Correct", "Moyen", "Médiocre", "Très mauvais", "Extrêmement mauvais" };
    private static readonly string[] UsLabels = { "Bon", "Modéré", "Mauvais pour les sensibles", "Mauvais", "Très mauvais", "Dangereux" };

    // Bornes basses de chaque niveau, puis borne haute de l'échelle (la barre s'arrête à la dernière).
    private static readonly int[] EuEdges = { 0, 20, 40, 60, 80, 100, 120 };
    private static readonly int[] UsEdges = { 0, 51, 101, 151, 201, 301, 500 };

    /// <summary>Niveau de 1 à 6 d'une valeur d'indice.</summary>
    public static int LevelOf(string? scale, int value)
    {
        var edges = AirScales.Normalize(scale) == AirScales.Us ? UsEdges : EuEdges;
        for (var level = Count; level >= 1; level--)
            if (value >= edges[level - 1]) return level;
        return 1;
    }

    public static string Label(string? scale, int level)
        => (AirScales.Normalize(scale) == AirScales.Us ? UsLabels : EuLabels)[Math.Clamp(level, 1, Count) - 1];

    /// <summary>
    /// Couleur d'un niveau : celle du réglage si elle a été changée ; tant que le réglage garde sa valeur d'origine (couleurs
    /// européennes), la couleur officielle de l'échelle choisie s'applique.
    /// </summary>
    public static string Color(string? scale, int level, IReadOnlyList<string>? custom)
    {
        var i = Math.Clamp(level, 1, Count) - 1;
        var chosen = custom is not null && i < custom.Count ? custom[i] : null;
        if (string.IsNullOrWhiteSpace(chosen) || string.Equals(chosen, EuColors[i], StringComparison.OrdinalIgnoreCase))
            return AirScales.Normalize(scale) == AirScales.Us ? UsColors[i] : EuColors[i];
        return chosen;
    }

    public static AirLevelInfo Resolve(string? scale, int value, IReadOnlyList<string>? custom)
    {
        var level = LevelOf(scale, value);
        return new AirLevelInfo(level, Label(scale, level), Color(scale, level, custom));
    }

    /// <summary>Position de 0 à 1 d'une valeur sur la barre à six sections égales (une section par niveau).</summary>
    public static double BarPosition(string? scale, int value)
    {
        var edges = AirScales.Normalize(scale) == AirScales.Us ? UsEdges : EuEdges;
        var level = LevelOf(scale, value);
        var low = edges[level - 1];
        var high = edges[level];
        var inside = Math.Clamp((value - low) / (double)Math.Max(1, high - low), 0, 1);
        return (level - 1 + inside) / Count;
    }
}

/// <summary>Un polluant ou une donnée affichée dans la grille du module.</summary>
public sealed record AirItem(string Key, string Name, string Value, string Unit, bool Available, string? Detail = null);

/// <summary>Un point de la petite courbe d'évolution.</summary>
public sealed record AirPoint(DateTime Time, int Value);

/// <summary>Réglages du module Qualité de l'air tels que les lit le module au moment d'afficher.</summary>
public sealed record AirOptions(string Scale, string Shape, bool Pm25, bool Pm10, bool No2, bool O3, bool So2, bool Co, bool Pollen, bool Uv,
    bool Curve, int CurveHours, bool Animate, IReadOnlyList<string> Colors)
{
    public static AirOptions From(ExtraWidgetSettings s) => new(
        s.AirScale, s.AirShape, s.AirPm25, s.AirPm10, s.AirNo2, s.AirO3, s.AirSo2, s.AirCo, s.AirPollen, s.AirUv,
        s.AirCurve, s.AirCurveHours, s.AirAnimate, s.AirColors());
}

/// <summary>Calculs et textes purs du module Qualité de l'air (aucune dépendance à WPF).</summary>
public static class AirFormat
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public const int MinCurveHours = 3, MaxCurveHours = 24, DefaultCurveHours = 12;

    /// <summary>Indice à afficher pour l'échelle choisie ; null si l'API ne l'a pas donné.</summary>
    public static int? IndexOf(AirQualitySnapshot air, string? scale)
        => AirScales.Normalize(scale) == AirScales.Us ? air.UsAqi : air.Aqi;

    /// <summary>
    /// Données choisies, dans l'ordre PM2.5, PM10, NO₂, O₃, SO₂, CO, pollen, UV. Une donnée absente de la réponse s'affiche « -- » ;
    /// le pollen, qui n'existe qu'en Europe, indique « non disponible » hors de la zone couverte.
    /// </summary>
    public static IReadOnlyList<AirItem> Items(AirQualitySnapshot air, AirOptions o)
    {
        var items = new List<AirItem>();
        void Add(bool on, string key, string name, double? value, string unit)
        {
            if (on) items.Add(new AirItem(key, name, value is { } v ? Math.Round(v).ToString("0", Fr) : "--", unit, value is not null));
        }
        Add(o.Pm25, "pm25", "PM2.5", air.Pm25, "µg/m³");
        Add(o.Pm10, "pm10", "PM10", air.Pm10, "µg/m³");
        Add(o.No2, "no2", "NO₂", air.No2, "µg/m³");
        Add(o.O3, "o3", "O₃", air.O3, "µg/m³");
        Add(o.So2, "so2", "SO₂", air.So2, "µg/m³");
        Add(o.Co, "co", "CO", air.Co, "µg/m³");
        if (o.Pollen) items.Add(PollenItem(air.Pollen));
        if (o.Uv)
            items.Add(new AirItem("uv", "UV", air.Uv is { } uv ? Math.Round(uv, 1).ToString("0.#", Fr) : "--", "indice", air.Uv is not null));
        return items;
    }

    /// <summary>Pollen : total des grains par m³, détail par plante dans l'infobulle ; « non disponible » sans donnée (hors d'Europe ou hors saison).</summary>
    public static AirItem PollenItem(AirPollen? pollen)
    {
        if (pollen is null || !pollen.Available)
            return new AirItem("pollen", "Pollen", "--", "non disponible", false, "Pollen : non disponible (mesuré en Europe, en saison de pollinisation)");
        var detail = string.Join("\n", pollen.Entries().Select(e => $"{e.Name} : {Math.Round(e.Value).ToString("0", Fr)} grains/m³"));
        return new AirItem("pollen", "Pollen", Math.Round(pollen.Total).ToString("0", Fr), "grains/m³", true, detail);
    }

    /// <summary>
    /// Points de la courbe : <paramref name="halfHours"/> heures avant et après l'heure en cours de la ville (heures récentes et à venir).
    /// Une heure sans valeur est ignorée ; liste vide si l'API n'a pas envoyé de prévision horaire.
    /// </summary>
    public static IReadOnlyList<AirPoint> Curve(AirQualitySnapshot air, string? scale, int halfHours)
    {
        if (air.Hours is not { Count: > 0 } hours) return Array.Empty<AirPoint>();
        var now = air.PlaceTime ?? hours[hours.Count / 2].Time;
        var from = now.AddHours(-Math.Clamp(halfHours, MinCurveHours, MaxCurveHours));
        var to = now.AddHours(Math.Clamp(halfHours, MinCurveHours, MaxCurveHours));
        var us = AirScales.Normalize(scale) == AirScales.Us;
        return hours
            .Where(h => h.Time >= from && h.Time <= to)
            .Select(h => (h.Time, Value: us ? h.UsAqi : h.EuAqi))
            .Where(h => h.Value is not null)
            .Select(h => new AirPoint(h.Time, h.Value!.Value))
            .ToList();
    }

    /// <summary>Position (de 0 à 1) de l'heure en cours dans la fenêtre de la courbe.</summary>
    public static double NowPosition(AirQualitySnapshot air, IReadOnlyList<AirPoint> curve)
    {
        if (curve.Count < 2) return 0.5;
        var now = air.PlaceTime ?? curve[curve.Count / 2].Time;
        var span = (curve[^1].Time - curve[0].Time).TotalHours;
        return span <= 0 ? 0.5 : Math.Clamp((now - curve[0].Time).TotalHours / span, 0, 1);
    }
}
