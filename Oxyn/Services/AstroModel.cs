using System.Collections.Concurrent;
using System.Globalization;

namespace Oxyn.Services;

/// <summary>
/// Lieu des calculs astronomiques : coordonnées, nom et fuseau. Pour une ville de la météo, le fuseau vient d'Open-Meteo
/// (identifiant IANA, sinon décalage UTC) ; sans ville, la position du PC est estimée d'après son fuseau horaire (<see cref="PcLocation"/>).
/// </summary>
public sealed record AstroPlace(double Latitude, double Longitude, string Name, int? UtcOffsetSeconds = null, string? TimeZoneId = null, bool IsPc = false)
{
    /// <summary>Fuseau du lieu (identifiant, sinon décalage fixe, sinon fuseau du PC, sinon estimation par la longitude).</summary>
    public TimeZoneInfo Zone => AstroZones.Resolve(this);

    /// <summary>Heure UTC convertie à l'heure locale du lieu (type Unspecified).</summary>
    public DateTime ToLocal(DateTime utc)
    {
        var u = AstroTime.AsUtc(utc);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(u, Zone), DateTimeKind.Unspecified);
    }

    /// <summary>Minuit (heure locale du lieu) d'une date, converti en UTC.</summary>
    public DateTime LocalToUtc(DateTime local)
    {
        var l = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        var zone = Zone;
        try
        {
            if (zone.IsInvalidTime(l)) l = l.AddHours(1); // minuit sauté par le passage à l'heure d'été
            return TimeZoneInfo.ConvertTimeToUtc(l, zone);
        }
        catch (ArgumentException)
        {
            return DateTime.SpecifyKind(l - zone.BaseUtcOffset, DateTimeKind.Utc);
        }
    }

    /// <summary>Décalage du lieu par rapport à UTC à cet instant, en secondes.</summary>
    public int OffsetSeconds(DateTime utc) => (int)Zone.GetUtcOffset(AstroTime.AsUtc(utc)).TotalSeconds;

    /// <summary>Lieu de la météo ; null si la ville est choisie mais pas encore localisée ; sinon position estimée du PC.</summary>
    public static AstroPlace? From(WeatherSettings weather, WeatherSnapshot? snapshot)
    {
        if (weather.Latitude is { } lat && weather.Longitude is { } lon)
            return new AstroPlace(lat, lon, string.IsNullOrWhiteSpace(weather.Place) ? weather.City : weather.Place,
                snapshot?.UtcOffsetSeconds, snapshot?.TimeZoneId);
        return string.IsNullOrWhiteSpace(weather.City) ? PcLocation.Current() : null;
    }
}

/// <summary>Conversions d'heures communes aux calculs.</summary>
public static class AstroTime
{
    /// <summary>Force le type UTC (une heure locale du PC est convertie, une heure sans type est supposée déjà en UTC).</summary>
    public static DateTime AsUtc(DateTime d) => d.Kind switch
    {
        DateTimeKind.Utc => d,
        DateTimeKind.Local => d.ToUniversalTime(),
        _ => DateTime.SpecifyKind(d, DateTimeKind.Utc)
    };

    public static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static double JulianDay(DateTime utc) => (AsUtc(utc) - Epoch).TotalDays + 2440587.5;

    /// <summary>« UTC+9 », « UTC-3:30 ».</summary>
    public static string OffsetLabel(int seconds)
    {
        var sign = seconds < 0 ? "-" : "+";
        var abs = Math.Abs(seconds);
        var h = abs / 3600;
        var m = abs % 3600 / 60;
        return m == 0 ? $"UTC{sign}{h}" : $"UTC{sign}{h}:{m:00}";
    }
}

/// <summary>Résolution (et mémorisation) du fuseau d'un lieu.</summary>
internal static class AstroZones
{
    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Cache = new();

    public static TimeZoneInfo Resolve(AstroPlace place)
    {
        if (place.IsPc && place.TimeZoneId is null && place.UtcOffsetSeconds is null) return TimeZoneInfo.Local;
        var key = $"{place.TimeZoneId}|{place.UtcOffsetSeconds}|{place.IsPc}|{(place.TimeZoneId is null && place.UtcOffsetSeconds is null ? Math.Round(place.Longitude / 15) : 0)}";
        return Cache.GetOrAdd(key, _ => Create(place));
    }

    private static TimeZoneInfo Create(AstroPlace place)
    {
        if (!string.IsNullOrWhiteSpace(place.TimeZoneId))
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(place.TimeZoneId); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { /* repli sur le décalage */ }
        }
        if (place.UtcOffsetSeconds is { } offset) return Fixed(offset);
        if (place.IsPc) return TimeZoneInfo.Local;
        return Fixed((int)Math.Round(place.Longitude / 15) * 3600); // lieu sans fuseau connu : fuseau théorique de la longitude
    }

    private static TimeZoneInfo Fixed(int seconds)
        => TimeZoneInfo.CreateCustomTimeZone("oxyn-" + seconds, TimeSpan.FromSeconds(seconds), AstroTime.OffsetLabel(seconds), AstroTime.OffsetLabel(seconds));
}

/// <summary>Position estimée du PC (sans GPS ni appel réseau) : une grande ville du fuseau Windows, sinon le méridien du fuseau.</summary>
public static class PcLocation
{
    private static readonly Dictionary<string, (double Lat, double Lon, string City)> Zones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Romance Standard Time"] = (48.86, 2.35, "Paris"),
        ["W. Europe Standard Time"] = (52.52, 13.40, "Berlin"),
        ["Central Europe Standard Time"] = (47.50, 19.04, "Budapest"),
        ["Central European Standard Time"] = (52.23, 21.01, "Varsovie"),
        ["GMT Standard Time"] = (51.51, -0.13, "Londres"),
        ["GTB Standard Time"] = (37.98, 23.73, "Athènes"),
        ["E. Europe Standard Time"] = (47.01, 28.86, "Chisinau"),
        ["FLE Standard Time"] = (50.45, 30.52, "Kiev"),
        ["Russian Standard Time"] = (55.76, 37.62, "Moscou"),
        ["Turkey Standard Time"] = (41.01, 28.98, "Istanbul"),
        ["Israel Standard Time"] = (31.77, 35.22, "Jérusalem"),
        ["Egypt Standard Time"] = (30.04, 31.24, "Le Caire"),
        ["South Africa Standard Time"] = (-26.20, 28.05, "Johannesburg"),
        ["W. Central Africa Standard Time"] = (6.45, 3.40, "Lagos"),
        ["Arab Standard Time"] = (24.71, 46.68, "Riyad"),
        ["India Standard Time"] = (28.61, 77.21, "New Delhi"),
        ["China Standard Time"] = (39.90, 116.40, "Pékin"),
        ["Singapore Standard Time"] = (1.35, 103.82, "Singapour"),
        ["Tokyo Standard Time"] = (35.68, 139.69, "Tokyo"),
        ["Korea Standard Time"] = (37.57, 126.98, "Séoul"),
        ["AUS Eastern Standard Time"] = (-33.87, 151.21, "Sydney"),
        ["E. Australia Standard Time"] = (-27.47, 153.03, "Brisbane"),
        ["New Zealand Standard Time"] = (-36.85, 174.76, "Auckland"),
        ["Eastern Standard Time"] = (40.71, -74.01, "New York"),
        ["Central Standard Time"] = (41.88, -87.63, "Chicago"),
        ["Mountain Standard Time"] = (39.74, -104.99, "Denver"),
        ["Pacific Standard Time"] = (34.05, -118.24, "Los Angeles"),
        ["Alaskan Standard Time"] = (61.22, -149.90, "Anchorage"),
        ["Hawaiian Standard Time"] = (21.31, -157.86, "Honolulu"),
        ["Atlantic Standard Time"] = (44.65, -63.57, "Halifax"),
        ["Central Standard Time (Mexico)"] = (19.43, -99.13, "Mexico"),
        ["SA Pacific Standard Time"] = (4.71, -74.07, "Bogota"),
        ["E. South America Standard Time"] = (-23.55, -46.63, "São Paulo"),
        ["Argentina Standard Time"] = (-34.60, -58.38, "Buenos Aires"),
    };

    private static AstroPlace? _current;
    private static string? _currentId;

    /// <summary>Position estimée pour un fuseau Windows donné (testable sans changer le fuseau du PC).</summary>
    public static AstroPlace For(TimeZoneInfo zone)
    {
        if (Zones.TryGetValue(zone.Id, out var known))
            return new AstroPlace(known.Lat, known.Lon, "PC (" + known.City + ")", null, null, true);
        // Fuseau inconnu : méridien du fuseau, latitude tempérée de l'hémisphère nord (estimation grossière).
        var offset = zone.BaseUtcOffset.TotalHours;
        return new AstroPlace(45, Math.Clamp(offset * 15, -180, 180), "PC", null, null, true);
    }

    /// <summary>Position estimée du PC (fuseau du système) ; la forme exacte du fuseau, heure d'été comprise, est celle du PC.</summary>
    public static AstroPlace Current()
    {
        var zone = TimeZoneInfo.Local;
        if (_current is not null && _currentId == zone.Id) return _current;
        _currentId = zone.Id;
        return _current = For(zone);
    }
}

/// <summary>Un instant franchissant un seuil d'altitude : montant (lever) ou descendant (coucher).</summary>
public readonly record struct AstroCrossing(DateTime Utc, bool Rising);

/// <summary>Soleil d'une journée à un endroit : toutes les heures en UTC (null quand l'événement n'a pas lieu, nuit ou jour polaire).</summary>
public sealed record SunDay(
    DateTime Date, DateTime? Sunrise, DateTime? Sunset, DateTime SolarNoon,
    DateTime? CivilDawn, DateTime? CivilDusk, DateTime? NauticalDawn, DateTime? NauticalDusk, DateTime? AstronomicalDawn, DateTime? AstronomicalDusk,
    DateTime? GoldenMorningStart, DateTime? GoldenMorningEnd, DateTime? GoldenEveningStart, DateTime? GoldenEveningEnd,
    bool PolarDay, bool PolarNight)
{
    /// <summary>Durée entre le lever et le coucher (24 h en jour polaire, 0 en nuit polaire).</summary>
    public TimeSpan Length => Sunrise is { } r && Sunset is { } s ? s - r : PolarDay ? TimeSpan.FromHours(24) : TimeSpan.Zero;
}

/// <summary>Lune d'une journée à un endroit : lever et coucher (UTC), null quand la Lune ne se lève ou ne se couche pas ce jour-là.</summary>
public sealed record MoonDay(DateTime Date, DateTime? Rise, DateTime? Set);

/// <summary>Recherche des franchissements d'un seuil (pas de 10 minutes puis dichotomie à la seconde).</summary>
public static class AstroSearch
{
    public static IReadOnlyList<AstroCrossing> Crossings(Func<DateTime, double> f, DateTime startUtc, DateTime endUtc, double stepMinutes = 10)
    {
        var result = new List<AstroCrossing>();
        var step = TimeSpan.FromMinutes(stepMinutes);
        var t0 = AstroTime.AsUtc(startUtc);
        var end = AstroTime.AsUtc(endUtc);
        var v0 = f(t0);
        while (t0 < end)
        {
            var t1 = t0 + step;
            if (t1 > end) t1 = end;
            var v1 = f(t1);
            if ((v0 < 0 && v1 >= 0) || (v0 >= 0 && v1 < 0))
                result.Add(new AstroCrossing(Bisect(f, t0, t1, v0 < 0), v0 < 0));
            t0 = t1;
            v0 = v1;
        }
        return result;
    }

    private static DateTime Bisect(Func<DateTime, double> f, DateTime a, DateTime b, bool rising)
    {
        for (var i = 0; i < 24 && (b - a).TotalSeconds > 0.5; i++)
        {
            var mid = a + TimeSpan.FromTicks((b - a).Ticks / 2);
            var negative = f(mid) < 0;
            if (negative == rising) a = mid; else b = mid;
        }
        return a + TimeSpan.FromTicks((b - a).Ticks / 2);
    }

    /// <summary>Instant du maximum d'une fonction unimodale sur l'intervalle (recherche par sections d'or).</summary>
    public static DateTime Maximum(Func<DateTime, double> f, DateTime startUtc, DateTime endUtc)
    {
        const double phi = 0.6180339887498949;
        var a = AstroTime.AsUtc(startUtc).Ticks;
        var b = AstroTime.AsUtc(endUtc).Ticks;
        var c = b - (long)((b - a) * phi);
        var d = a + (long)((b - a) * phi);
        for (var i = 0; i < 60 && b - a > TimeSpan.TicksPerSecond; i++)
        {
            if (f(new DateTime(c, DateTimeKind.Utc)) > f(new DateTime(d, DateTimeKind.Utc))) b = d; else a = c;
            c = b - (long)((b - a) * phi);
            d = a + (long)((b - a) * phi);
        }
        return new DateTime((a + b) / 2, DateTimeKind.Utc);
    }
}

/// <summary>Soleil : position (Meeus, chapitre 25, précision de l'ordre de la minute pour le lever et le coucher) et événements d'une journée.</summary>
public static class SunCalc
{
    private const double Rad = Math.PI / 180;

    /// <summary>Altitude du bord supérieur au lever et au coucher : réfraction (34') et rayon apparent (16').</summary>
    public const double SunriseAltitude = -0.833;
    public const double CivilAltitude = -6, NauticalAltitude = -12, AstronomicalAltitude = -18;
    /// <summary>Heure dorée : le Soleil entre -4° et 6° d'altitude.</summary>
    public const double GoldenLow = -4, GoldenHigh = 6;

    /// <summary>Longitude écliptique apparente du Soleil (degrés), ascension droite et déclinaison (radians).</summary>
    public static (double Longitude, double Ra, double Dec) Equatorial(double jd)
    {
        var t = (jd - 2451545.0) / 36525.0;
        var l0 = 280.46646 + 36000.76983 * t + 0.0003032 * t * t;
        var m = (357.52911 + 35999.05029 * t - 0.0001537 * t * t) * Rad;
        var c = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Math.Sin(m) + (0.019993 - 0.000101 * t) * Math.Sin(2 * m) + 0.000289 * Math.Sin(3 * m);
        var omega = (125.04 - 1934.136 * t) * Rad;
        var lambda = (l0 + c - 0.00569 - 0.00478 * Math.Sin(omega)) * Rad;
        var epsilon = (23.439291 - 0.0130042 * t + 0.00256 * Math.Cos(omega)) * Rad;
        var ra = Math.Atan2(Math.Cos(epsilon) * Math.Sin(lambda), Math.Cos(lambda));
        var dec = Math.Asin(Math.Sin(epsilon) * Math.Sin(lambda));
        return (Norm360(lambda / Rad), ra, dec);
    }

    /// <summary>Temps sidéral moyen de Greenwich, en degrés.</summary>
    public static double Gmst(double jd)
    {
        var t = (jd - 2451545.0) / 36525.0;
        return Norm360(280.46061837 + 360.98564736629 * (jd - 2451545.0) + 0.000387933 * t * t - t * t * t / 38710000.0);
    }

    /// <summary>Altitude d'un astre (degrés) d'après son ascension droite et sa déclinaison, pour un lieu (longitude positive à l'est).</summary>
    public static double AltitudeOf(double ra, double dec, double jd, double latitude, double longitude)
    {
        var hour = (Gmst(jd) + longitude) * Rad - ra;
        var lat = latitude * Rad;
        return Math.Asin(Math.Sin(lat) * Math.Sin(dec) + Math.Cos(lat) * Math.Cos(dec) * Math.Cos(hour)) / Rad;
    }

    /// <summary>Altitude du centre du Soleil (degrés), sans réfraction.</summary>
    public static double Altitude(DateTime utc, double latitude, double longitude)
    {
        var jd = AstroTime.JulianDay(utc);
        var (_, ra, dec) = Equatorial(jd);
        return AltitudeOf(ra, dec, jd, latitude, longitude);
    }

    /// <summary>Événements du jour local <paramref name="localDate"/> (la date compte, pas l'heure) au lieu donné.</summary>
    public static SunDay Day(DateTime localDate, AstroPlace place)
    {
        var date = localDate.Date;
        var start = place.LocalToUtc(date);
        var end = place.LocalToUtc(date.AddDays(1));
        double Alt(DateTime t) => Altitude(t, place.Latitude, place.Longitude);
        IReadOnlyList<AstroCrossing> Cross(double altitude) => AstroSearch.Crossings(t => Alt(t) - altitude, start, end);
        static DateTime? First(IReadOnlyList<AstroCrossing> list, bool rising) => list.Where(c => c.Rising == rising).Select(c => (DateTime?)c.Utc).FirstOrDefault();
        static DateTime? Last(IReadOnlyList<AstroCrossing> list, bool rising) => list.Where(c => c.Rising == rising).Select(c => (DateTime?)c.Utc).LastOrDefault();

        var horizon = Cross(SunriseAltitude);
        var civil = Cross(CivilAltitude);
        var nautical = Cross(NauticalAltitude);
        var astro = Cross(AstronomicalAltitude);
        var goldenLow = Cross(GoldenLow);
        var goldenHigh = Cross(GoldenHigh);
        var noon = AstroSearch.Maximum(Alt, start, end);
        var rise = First(horizon, true);
        var set = Last(horizon, false);
        var polarDay = rise is null && set is null && Alt(noon) > SunriseAltitude;
        return new SunDay(date, rise, set, noon,
            First(civil, true), Last(civil, false), First(nautical, true), Last(nautical, false), First(astro, true), Last(astro, false),
            First(goldenLow, true), First(goldenHigh, true), Last(goldenHigh, false), Last(goldenLow, false),
            polarDay, rise is null && set is null && !polarDay);
    }

    internal static double Norm360(double degrees) => (degrees % 360 + 360) % 360;
}

/// <summary>
/// Lune : position (Meeus, chapitre 47, termes principaux : environ 0,05 degré), distance, lever et coucher d'une journée, instants exacts des phases.
/// Le lever et le coucher tiennent compte de la parallaxe (la Lune est proche) : altitude du centre = 0,7275 x parallaxe - 34'.
/// </summary>
public static class MoonCalc
{
    private const double Rad = Math.PI / 180;

    // D, M, M', F, coefficient de la longitude (1e-6 degré), coefficient de la distance (1e-3 km).
    private static readonly (int D, int M, int Mp, int F, double L, double R)[] LongitudeTerms =
    {
        (0, 0, 1, 0, 6288774, -20905355), (2, 0, -1, 0, 1274027, -3699111), (2, 0, 0, 0, 658314, -2955968), (0, 0, 2, 0, 213618, -569925),
        (0, 1, 0, 0, -185116, 48888), (0, 0, 0, 2, -114332, -3149), (2, 0, -2, 0, 58793, 246158), (2, -1, -1, 0, 57066, -152138),
        (2, 0, 1, 0, 53322, -170733), (2, -1, 0, 0, 45758, -204586), (0, 1, -1, 0, -40923, -129620), (1, 0, 0, 0, -34720, 108743),
        (0, 1, 1, 0, -30383, 104755), (2, 0, 0, -2, 15327, 10321), (0, 0, 1, 2, -12528, 0), (0, 0, 1, -2, 10980, 79661),
        (4, 0, -1, 0, 10675, -34782), (0, 0, 3, 0, 10034, -23210), (4, 0, -2, 0, 8548, -21636), (2, 1, -1, 0, -7888, 24208),
        (2, 1, 0, 0, -6766, 30824), (1, 0, -1, 0, -5163, -8379), (1, 1, 0, 0, 4987, -16675), (2, -1, 1, 0, 4036, -12831),
        (2, 0, 2, 0, 3994, -10445), (4, 0, 0, 0, 3861, -11650), (2, 0, -3, 0, 3665, 14403), (0, 1, -2, 0, -2689, -7003),
        (2, 0, -1, 2, -2602, 0), (2, -1, -2, 0, 2390, 10056),
    };

    // D, M, M', F, coefficient de la latitude (1e-6 degré).
    private static readonly (int D, int M, int Mp, int F, double B)[] LatitudeTerms =
    {
        (0, 0, 0, 1, 5128122), (0, 0, 1, 1, 280602), (0, 0, 1, -1, 277693), (2, 0, 0, -1, 173237), (2, 0, -1, 1, 55413),
        (2, 0, -1, -1, 46271), (2, 0, 0, 1, 32573), (0, 0, 2, 1, 17198), (2, 0, 1, -1, 9266), (0, 0, 2, -1, 8822),
        (2, -1, 0, -1, 8216), (2, 0, -2, -1, 4324), (2, 0, 1, 1, 4200), (2, 1, 0, -1, -3359), (2, -1, -1, 1, 2463),
        (2, -1, 0, 1, 2211), (2, -1, -1, -1, 2065), (0, 1, -1, -1, -1870), (4, 0, -1, -1, 1828), (0, 1, 0, 1, -1794),
    };

    /// <summary>Longitude et latitude écliptiques (degrés) et distance à la Terre (km).</summary>
    public static (double Longitude, double Latitude, double DistanceKm) Position(double jd)
    {
        var t = (jd - 2451545.0) / 36525.0;
        var lp = SunCalc.Norm360(218.3164477 + 481267.88123421 * t - 0.0015786 * t * t) * Rad;
        var d = SunCalc.Norm360(297.8501921 + 445267.1114034 * t - 0.0018819 * t * t) * Rad;
        var m = SunCalc.Norm360(357.5291092 + 35999.0502909 * t - 0.0001536 * t * t) * Rad;
        var mp = SunCalc.Norm360(134.9633964 + 477198.8675055 * t + 0.0087414 * t * t) * Rad;
        var f = SunCalc.Norm360(93.2720950 + 483202.0175233 * t - 0.0036539 * t * t) * Rad;
        var e = 1 - 0.002516 * t - 0.0000074 * t * t;
        var a1 = SunCalc.Norm360(119.75 + 131.849 * t) * Rad;
        var a2 = SunCalc.Norm360(53.09 + 479264.290 * t) * Rad;
        var a3 = SunCalc.Norm360(313.45 + 481266.484 * t) * Rad;

        double sl = 0, sr = 0, sb = 0;
        foreach (var (td, tm, tmp, tf, l, r) in LongitudeTerms)
        {
            var arg = td * d + tm * m + tmp * mp + tf * f;
            var factor = Math.Abs(tm) == 1 ? e : Math.Abs(tm) == 2 ? e * e : 1;
            sl += l * factor * Math.Sin(arg);
            sr += r * factor * Math.Cos(arg);
        }
        foreach (var (td, tm, tmp, tf, b) in LatitudeTerms)
        {
            var arg = td * d + tm * m + tmp * mp + tf * f;
            var factor = Math.Abs(tm) == 1 ? e : Math.Abs(tm) == 2 ? e * e : 1;
            sb += b * factor * Math.Sin(arg);
        }
        sl += 3958 * Math.Sin(a1) + 1962 * Math.Sin(lp - f) + 318 * Math.Sin(a2);
        sb += -2235 * Math.Sin(lp) + 382 * Math.Sin(a3) + 175 * Math.Sin(a1 - f) + 175 * Math.Sin(a1 + f) + 127 * Math.Sin(lp - mp) - 115 * Math.Sin(lp + mp);
        return (SunCalc.Norm360(lp / Rad + sl / 1e6), sb / 1e6, 385000.56 + sr / 1000);
    }

    /// <summary>Ascension droite et déclinaison (radians) à partir de la position écliptique.</summary>
    public static (double Ra, double Dec) Equatorial(double jd)
    {
        var (lon, lat, _) = Position(jd);
        var t = (jd - 2451545.0) / 36525.0;
        var eps = (23.439291 - 0.0130042 * t) * Rad;
        var l = lon * Rad;
        var b = lat * Rad;
        var ra = Math.Atan2(Math.Sin(l) * Math.Cos(eps) - Math.Tan(b) * Math.Sin(eps), Math.Cos(l));
        var dec = Math.Asin(Math.Sin(b) * Math.Cos(eps) + Math.Cos(b) * Math.Sin(eps) * Math.Sin(l));
        return (ra, dec);
    }

    /// <summary>Distance Terre-Lune en km.</summary>
    public static double DistanceKm(DateTime utc) => Position(AstroTime.JulianDay(utc)).DistanceKm;

    /// <summary>Altitude géocentrique du centre de la Lune (degrés).</summary>
    public static double Altitude(DateTime utc, double latitude, double longitude)
    {
        var jd = AstroTime.JulianDay(utc);
        var (ra, dec) = Equatorial(jd);
        return SunCalc.AltitudeOf(ra, dec, jd, latitude, longitude);
    }

    /// <summary>Seuil d'altitude du centre au lever et au coucher, selon la parallaxe du moment (environ 0,13 degré).</summary>
    public static double RiseAltitude(DateTime utc)
    {
        var parallax = Math.Asin(6378.14 / DistanceKm(utc)) / Rad;
        return 0.7275 * parallax - 34.0 / 60;
    }

    /// <summary>Lever et coucher de la Lune pendant le jour local donné.</summary>
    public static MoonDay Day(DateTime localDate, AstroPlace place)
    {
        var date = localDate.Date;
        var start = place.LocalToUtc(date);
        var end = place.LocalToUtc(date.AddDays(1));
        var threshold = RiseAltitude(start.AddHours(12));
        var crossings = AstroSearch.Crossings(t => Altitude(t, place.Latitude, place.Longitude) - threshold, start, end);
        return new MoonDay(date,
            crossings.Where(c => c.Rising).Select(c => (DateTime?)c.Utc).FirstOrDefault(),
            crossings.Where(c => !c.Rising).Select(c => (DateTime?)c.Utc).FirstOrDefault());
    }

    /// <summary>Élongation Lune-Soleil en degrés (0 nouvelle lune, 90 premier quartier, 180 pleine lune, 270 dernier quartier).</summary>
    public static double Elongation(DateTime utc)
    {
        var jd = AstroTime.JulianDay(utc);
        return SunCalc.Norm360(Position(jd).Longitude - SunCalc.Equatorial(jd).Longitude);
    }

    /// <summary>
    /// Instant (UTC) de la prochaine phase (0 nouvelle lune, 0,25 premier quartier, 0,5 pleine lune, 0,75 dernier quartier),
    /// affiné à la minute près depuis l'estimation de <see cref="MoonPhase.Next"/>.
    /// </summary>
    public static DateTime NextPhase(DateTime fromUtc, double cycleFraction)
    {
        var from = AstroTime.AsUtc(fromUtc);
        var target = cycleFraction * 360;
        double Gap(DateTime t) { var g = Elongation(t) - target; return g > 180 ? g - 360 : g <= -180 ? g + 360 : g; }
        var estimate = MoonPhase.Next(from, cycleFraction).ToUniversalTime();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var a = estimate.AddDays(-2);
            var b = estimate.AddDays(2);
            if (Gap(a) < 0 && Gap(b) >= 0)
            {
                for (var i = 0; i < 40 && (b - a).TotalSeconds > 20; i++)
                {
                    var mid = a + TimeSpan.FromTicks((b - a).Ticks / 2);
                    if (Gap(mid) < 0) a = mid; else b = mid;
                }
                var root = a + TimeSpan.FromTicks((b - a).Ticks / 2);
                if (root > from) return root;
            }
            estimate = estimate.AddDays(MoonPhase.SynodicMonth); // la phase estimée était déjà passée : la suivante
        }
        return estimate;
    }

    /// <summary>« 384 400 km » (arrondi à la centaine, espace insécable fine).</summary>
    public static string DistanceText(double km) => (Math.Round(km / 100) * 100).ToString("#,0", CultureInfo.GetCultureInfo("fr-FR")) + " km";
}
