using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>Ville du module Météo (la position est retrouvée une fois par le géocodage d'Open-Meteo).</summary>
public sealed class WeatherSettings : ObservableSettings
{
    private string _city = "";
    private string _place = "";
    private double? _latitude, _longitude;

    /// <summary>Ville saisie par l'utilisateur.</summary>
    public string City { get => _city; set => Set(ref _city, value ?? ""); }

    /// <summary>Nom trouvé par le géocodage (« Rouen, France »), affiché par le module.</summary>
    public string Place { get => _place; set => Set(ref _place, value ?? ""); }

    public double? Latitude { get => _latitude; set => Set(ref _latitude, value); }
    public double? Longitude { get => _longitude; set => Set(ref _longitude, value); }
}

/// <summary>Famille d'icône météo (dessinée par WeatherIcon).</summary>
public enum WeatherKind { Clear, PartlyCloudy, Cloudy, Fog, Drizzle, Rain, Snow, Storm }

public sealed record WeatherDay(DateTime Date, int Code, double Min, double Max, DateTime? Sunrise = null, DateTime? Sunset = null,
    int? PrecipProbability = null, double? PrecipSum = null, double? UvMax = null);

/// <summary>Un résultat du géocodage : une ville possible parmi plusieurs homonymes.</summary>
public sealed record WeatherPlace(string Name, string? Region, string? Country, double Latitude, double Longitude)
{
    /// <summary>« Rouen, France » : nom enregistré et affiché par le module.</summary>
    public string Display => string.IsNullOrEmpty(Country) ? Name : Name + ", " + Country;

    /// <summary>« Rouen, Normandie, France » : libellé de la liste de choix (la région distingue les homonymes).</summary>
    public string Label => string.Join(", ", new[] { Name, Region, Country }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
}

/// <summary>Pollens en grains/m³ (mesurés en Europe seulement : toutes les valeurs sont absentes ailleurs).</summary>
public sealed record AirPollen(double? Alder, double? Birch, double? Grass, double? Mugwort, double? Olive, double? Ragweed)
{
    public bool Available => Entries().Any();

    /// <summary>Total des grains toutes plantes confondues.</summary>
    public double Total => Entries().Sum(e => e.Value);

    /// <summary>Les plantes qui ont une valeur, avec leur nom en français.</summary>
    public IEnumerable<(string Name, double Value)> Entries()
    {
        if (Alder is { } a) yield return ("Aulne", a);
        if (Birch is { } b) yield return ("Bouleau", b);
        if (Grass is { } g) yield return ("Graminées", g);
        if (Mugwort is { } m) yield return ("Armoise", m);
        if (Olive is { } o) yield return ("Olivier", o);
        if (Ragweed is { } r) yield return ("Ambroisie", r);
    }
}

/// <summary>Une heure de l'évolution de l'indice (heure locale de la ville).</summary>
public sealed record AirHour(DateTime Time, int? EuAqi, int? UsAqi);

/// <summary>
/// Qualité de l'air actuelle : indice européen (0 = excellent, 100+ = extrêmement mauvais), indice américain, polluants en µg/m³,
/// pollen, UV et évolution heure par heure. <paramref name="PlaceTime"/> : heure locale de la ville à la mesure.
/// </summary>
public sealed record AirQualitySnapshot(string Place, int Aqi, double? Pm25, double? Pm10, double? No2, double? O3, DateTime Time,
    int? UsAqi = null, double? So2 = null, double? Co = null, double? Uv = null, AirPollen? Pollen = null,
    IReadOnlyList<AirHour>? Hours = null, DateTime? PlaceTime = null);

/// <param name="Time">Instant (heure du PC) de la lecture, pour la fraîcheur des données.</param>
/// <param name="PlaceTime">Heure locale de la ville au moment de la mesure (pour choisir les heures à venir).</param>
/// <param name="Hours">Prévision heure par heure (de minuit du premier jour jusqu'au dernier jour demandé), absente sans « hourly ».</param>
/// <param name="TimeZoneId">Fuseau du lieu (identifiant IANA, « Asia/Tokyo »), pour les heures du module Soleil et de la Lune.</param>
public sealed record WeatherSnapshot(string Place, double Temperature, double FeelsLike, int Humidity, double Wind, int Code,
    bool IsDay, IReadOnlyList<WeatherDay> Days, DateTime Time, int? UtcOffsetSeconds = null,
    double? WindDirection = null, double? Pressure = null, double? Precip = null, int? PrecipProbability = null, double? Uv = null,
    DateTime? PlaceTime = null, IReadOnlyList<WeatherHour>? Hours = null, string? TimeZoneId = null);

/// <summary>
/// Météo par Open-Meteo (gratuit, sans clé) : géocodage de la ville, puis conditions actuelles et prévisions
/// sur quelques jours. Lecture toutes les 15 minutes, seulement si un module Météo est affiché.
/// </summary>
public sealed class WeatherService : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly WeatherSettings _settings;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(15) };
    private bool _enabled, _busy;

    public WeatherService(WeatherSettings settings)
    {
        _settings = settings;
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    /// <summary>Dernière météo lue (null tant qu'aucune lecture n'a abouti).</summary>
    public WeatherSnapshot? Current { get; private set; }

    /// <summary>Dernière qualité de l'air lue (même ville que la météo).</summary>
    public AirQualitySnapshot? Air { get; private set; }

    /// <summary>Dernière erreur en clair (null si la dernière lecture a réussi).</summary>
    public string? Error { get; private set; }

    public event Action? Updated;

    /// <summary>Levé quand une lecture commence (le module affiche « Actualisation… »).</summary>
    public event Action? Started;

    private int _forecastDays = 5;
    private bool _hourly;

    /// <summary>Prévision heure par heure demandée ou non.</summary>
    public bool Hourly => _hourly;

    /// <summary>
    /// Ce que le module affiche : nombre de jours et heure par heure. Si les données déjà lues n'en couvrent pas assez,
    /// une nouvelle lecture est lancée (module actif seulement).
    /// </summary>
    public void SetWindow(int days, bool hourly, int hours)
    {
        var required = WeatherFormat.RequiredDays(days, hourly, hours);
        var missing = Current is { } c && (c.Days.Count < required || (hourly && c.Hours is not { Count: > 0 }));
        _forecastDays = required;
        _hourly = hourly;
        if (_enabled && !SessionActivity.IsPaused && missing) RefreshAsync().Forget("actualisation");
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (value)
            {
                if (SessionActivity.IsPaused) return; // SetPaused(false) démarrera la lecture au retour
                _timer.Start();
                if (Current is null || DateTime.Now - Current.Time > _timer.Interval) RefreshAsync().Forget("actualisation");
            }
            else _timer.Stop();
        }
    }

    /// <summary>Session verrouillée ou veille : plus de lecture ; la reprise relit si les données sont anciennes.</summary>
    public void SetPaused(bool paused)
    {
        if (paused) { _timer.Stop(); return; }
        if (!_enabled) return;
        _timer.Start();
        if (Current is null || DateTime.Now - Current.Time > _timer.Interval) RefreshAsync().Forget("actualisation");
    }

    /// <summary>Villes qui portent ce nom (jusqu'à 8), pour choisir la bonne parmi les homonymes. Vide si aucune.</summary>
    public static async Task<IReadOnlyList<WeatherPlace>> SearchPlacesAsync(string city)
    {
        if (string.IsNullOrWhiteSpace(city)) return Array.Empty<WeatherPlace>();
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=fr&format=json&name=" + Uri.EscapeDataString(city.Trim());
        return ParseGeocodingList(await Http.GetStringAsync(url));
    }

    /// <summary>Ville choisie dans la liste : position enregistrée telle quelle (pas de nouvelle recherche), puis lecture immédiate.</summary>
    public async Task<bool> SetPlaceAsync(WeatherPlace place)
    {
        _settings.City = place.Name;
        _settings.Place = place.Display;
        _settings.Latitude = place.Latitude;
        _settings.Longitude = place.Longitude;
        Current = null;
        Air = null;
        await RefreshAsync();
        return Error is null;
    }

    /// <summary>Adresse de la prévision : jours demandés, et heure par heure si besoin ; l'heure du lieu grâce à timezone=auto.</summary>
    public static string ForecastUrl(double latitude, double longitude, int days, bool hourly)
    {
        var lat = latitude.ToString(CultureInfo.InvariantCulture);
        var lon = longitude.ToString(CultureInfo.InvariantCulture);
        return $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
               "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m,wind_direction_10m,pressure_msl,precipitation" +
               "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,precipitation_probability_max,precipitation_sum,uv_index_max" +
               (hourly ? "&hourly=temperature_2m,weather_code,is_day,precipitation_probability,precipitation,uv_index" : "") +
               $"&timezone=auto&forecast_days={Math.Clamp(days, 1, WeatherFormat.MaxDays)}";
    }

    public async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        Started?.Invoke();
        try
        {
            if (string.IsNullOrWhiteSpace(_settings.City))
            {
                Error = "Choisis une ville dans la personnalisation du module (Widgets, Éditer, entrée « Contenu »).";
                Current = null;
                Air = null;
                return;
            }
            if (_settings.Latitude is null || _settings.Longitude is null)
            {
                var url = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=fr&format=json&name=" + Uri.EscapeDataString(_settings.City);
                var place = ParseGeocoding(await Http.GetStringAsync(url));
                if (place is null)
                {
                    Error = $"Ville « {_settings.City} » introuvable.";
                    Current = null;
                    Air = null;
                    return;
                }
                (_settings.Latitude, _settings.Longitude, _settings.Place) = place.Value;
            }
            var json = await Http.GetStringAsync(ForecastUrl(_settings.Latitude.Value, _settings.Longitude.Value, _forecastDays, hourly: true)); // toujours : pluie et UV « actuels » viennent des heures
            Current = ParseForecast(json, _settings.Place);
            Error = Current is null ? "Réponse météo illisible." : null;
            try
            {
                Air = ParseAirQuality(await Http.GetStringAsync(AirQualityUrl(_settings.Latitude.Value, _settings.Longitude.Value)), _settings.Place);
            }
            catch (Exception ex)
            {
                Log.Warn($"Qualité de l'air : lecture impossible ({ex.Message})");
            }
        }
        catch (Exception ex)
        {
            Error = "Météo indisponible (pas de connexion ?).";
            Log.Warn($"Météo : lecture impossible ({ex.Message})");
        }
        finally
        {
            _busy = false;
            Updated?.Invoke();
        }
    }

    /// <summary>Premier résultat du géocodage : latitude, longitude et nom « Ville, Pays ».</summary>
    public static (double Lat, double Lon, string Place)? ParseGeocoding(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
        var r = results[0];
        var name = r.GetProperty("name").GetString() ?? "";
        if (r.TryGetProperty("country", out var country) && country.GetString() is { Length: > 0 } c) name += ", " + c;
        return (r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble(), name);
    }

    /// <summary>Tous les résultats du géocodage (villes homonymes), dans l'ordre de l'API ; liste vide s'il n'y en a pas.</summary>
    public static IReadOnlyList<WeatherPlace> ParseGeocodingList(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var places = new List<WeatherPlace>();
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return places;
        foreach (var r in results.EnumerateArray())
        {
            if (Number(r, "latitude") is not { } lat || Number(r, "longitude") is not { } lon) continue;
            var name = r.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name)) continue;
            places.Add(new WeatherPlace(name, Text(r, "admin1"), Text(r, "country"), lat, lon));
        }
        return places;
    }

    /// <summary>Lecture de la réponse de prévision (sans appel réseau : testable avec un JSON d'exemple). <paramref name="now"/> : instant de la lecture.</summary>
    public static WeatherSnapshot? ParseForecast(string json, string place, DateTime? now = null)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var cur)) return null;
        var days = new List<WeatherDay>();
        if (doc.RootElement.TryGetProperty("daily", out var daily))
        {
            var time = daily.GetProperty("time");
            var codes = daily.GetProperty("weather_code");
            var max = daily.GetProperty("temperature_2m_max");
            var min = daily.GetProperty("temperature_2m_min");
            daily.TryGetProperty("sunrise", out var sunrise);
            daily.TryGetProperty("sunset", out var sunset);
            daily.TryGetProperty("precipitation_probability_max", out var probability);
            daily.TryGetProperty("precipitation_sum", out var sum);
            daily.TryGetProperty("uv_index_max", out var uvMax);
            for (var i = 0; i < time.GetArrayLength(); i++)
            {
                if (!DateTime.TryParse(time[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                days.Add(new WeatherDay(date, Number(codes[i]) is { } c ? (int)c : 0, Number(min[i]) ?? 0, Number(max[i]) ?? 0,
                    Time(sunrise, i), Time(sunset, i),
                    Item(probability, i) is { } p ? (int)Math.Round(p) : null, Item(sum, i), Item(uvMax, i)));
            }
        }

        var placeTime = cur.TryGetProperty("time", out var t) && DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed : (DateTime?)null;
        var hours = ParseHours(doc.RootElement);
        // Probabilité de pluie et indice UV de l'heure en cours : lus dans la prévision heure par heure.
        var thisHour = placeTime is { } pt ? new DateTime(pt.Year, pt.Month, pt.Day, pt.Hour, 0, 0) : (DateTime?)null;
        var hourNow = thisHour is { } h0 ? hours?.FirstOrDefault(x => x.Time == h0) : null;

        return new WeatherSnapshot(place,
            Number(cur, "temperature_2m") ?? 0, Number(cur, "apparent_temperature") ?? 0,
            (int)(Number(cur, "relative_humidity_2m") ?? 0), Number(cur, "wind_speed_10m") ?? 0,
            (int)(Number(cur, "weather_code") ?? 0), (Number(cur, "is_day") ?? 1) != 0, days, now ?? DateTime.Now,
            Number(doc.RootElement, "utc_offset_seconds") is { } offset ? (int)offset : null,
            WindDirection: Number(cur, "wind_direction_10m"), Pressure: Number(cur, "pressure_msl") ?? Number(cur, "surface_pressure"),
            Precip: Number(cur, "precipitation"), PrecipProbability: hourNow?.PrecipProbability, Uv: hourNow?.Uv,
            PlaceTime: placeTime, Hours: hours, TimeZoneId: Text(doc.RootElement, "timezone"));
    }

    /// <summary>Prévision heure par heure (tableaux « hourly » parallèles) ; null si l'API n'en a pas envoyé.</summary>
    private static IReadOnlyList<WeatherHour>? ParseHours(JsonElement root)
    {
        if (!root.TryGetProperty("hourly", out var hourly) || !hourly.TryGetProperty("time", out var time) || time.ValueKind != JsonValueKind.Array) return null;
        hourly.TryGetProperty("temperature_2m", out var temperature);
        hourly.TryGetProperty("weather_code", out var codes);
        hourly.TryGetProperty("is_day", out var isDay);
        hourly.TryGetProperty("precipitation_probability", out var probability);
        hourly.TryGetProperty("precipitation", out var precipitation);
        hourly.TryGetProperty("uv_index", out var uv);
        var hours = new List<WeatherHour>();
        for (var i = 0; i < time.GetArrayLength(); i++)
        {
            if (!DateTime.TryParse(time[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) continue;
            hours.Add(new WeatherHour(at, Item(temperature, i) ?? 0, Item(codes, i) is { } c ? (int)c : 0, (Item(isDay, i) ?? 1) != 0,
                Item(probability, i) is { } p ? (int)Math.Round(p) : null, Item(precipitation, i), Item(uv, i)));
        }
        return hours;
    }

    private static double? Item(JsonElement array, int i)
        => array.ValueKind == JsonValueKind.Array && i < array.GetArrayLength() ? Number(array[i]) : null;

    private static string? Text(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// Adresse de la qualité de l'air : indices européen et américain, polluants, SO₂, CO, six pollens (Europe seulement), UV, puis
    /// l'évolution heure par heure des deux indices (hier et demain compris, pour la petite courbe).
    /// </summary>
    public static string AirQualityUrl(double latitude, double longitude)
    {
        var lat = latitude.ToString(CultureInfo.InvariantCulture);
        var lon = longitude.ToString(CultureInfo.InvariantCulture);
        return $"https://air-quality-api.open-meteo.com/v1/air-quality?latitude={lat}&longitude={lon}" +
               "&current=european_aqi,us_aqi,pm2_5,pm10,nitrogen_dioxide,ozone,sulphur_dioxide,carbon_monoxide,uv_index," +
               "alder_pollen,birch_pollen,grass_pollen,mugwort_pollen,olive_pollen,ragweed_pollen" +
               "&hourly=european_aqi,us_aqi&past_days=1&forecast_days=2&timezone=auto";
    }

    /// <summary>
    /// Lecture de la réponse de la qualité de l'air (sans appel réseau). Au moins un des deux indices est requis ; le pollen et les
    /// heures sont facultatifs (le pollen n'existe qu'en Europe : toutes les valeurs sont alors nulles ou absentes).
    /// </summary>
    public static AirQualitySnapshot? ParseAirQuality(string json, string place, DateTime? now = null)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var cur)) return null;
        var eu = Number(cur, "european_aqi");
        var us = Number(cur, "us_aqi");
        if (eu is null && us is null) return null;
        var pollen = new AirPollen(Number(cur, "alder_pollen"), Number(cur, "birch_pollen"), Number(cur, "grass_pollen"),
            Number(cur, "mugwort_pollen"), Number(cur, "olive_pollen"), Number(cur, "ragweed_pollen"));
        var placeTime = cur.TryGetProperty("time", out var t) && t.ValueKind == JsonValueKind.String
            && DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : (DateTime?)null;
        return new AirQualitySnapshot(place, (int)Math.Round(eu ?? 0), Number(cur, "pm2_5"), Number(cur, "pm10"),
            Number(cur, "nitrogen_dioxide"), Number(cur, "ozone"), now ?? DateTime.Now,
            UsAqi: us is { } u ? (int)Math.Round(u) : null, So2: Number(cur, "sulphur_dioxide"), Co: Number(cur, "carbon_monoxide"),
            Uv: Number(cur, "uv_index"), Pollen: pollen.Available ? pollen : null, Hours: ParseAirHours(doc.RootElement), PlaceTime: placeTime);
    }

    private static IReadOnlyList<AirHour>? ParseAirHours(JsonElement root)
    {
        if (!root.TryGetProperty("hourly", out var hourly) || !hourly.TryGetProperty("time", out var time) || time.ValueKind != JsonValueKind.Array) return null;
        hourly.TryGetProperty("european_aqi", out var eu);
        hourly.TryGetProperty("us_aqi", out var us);
        var hours = new List<AirHour>();
        for (var i = 0; i < time.GetArrayLength(); i++)
        {
            if (!DateTime.TryParse(time[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) continue;
            hours.Add(new AirHour(at, Item(eu, i) is { } e ? (int)Math.Round(e) : null, Item(us, i) is { } u ? (int)Math.Round(u) : null));
        }
        return hours;
    }

    /// <summary>Indice européen de qualité de l'air → libellé et couleur (#RRGGBB) de l'échelle officielle.</summary>
    public static (string Label, string Color) AirLevel(int aqi) => aqi switch
    {
        < 20 => ("Bon", "#50F0E6"),
        < 40 => ("Correct", "#50CCAA"),
        < 60 => ("Moyen", "#F0E641"),
        < 80 => ("Médiocre", "#FF5050"),
        < 100 => ("Très mauvais", "#C8285A"),
        _ => ("Extrêmement mauvais", "#9B3FB4")
    };

    /// <summary>Heure locale du lieu (« 2026-11-04T07:45 », fuseau du lieu grâce à timezone=auto) ; null si absente.</summary>
    private static DateTime? Time(JsonElement array, int i)
        => array.ValueKind == JsonValueKind.Array && i < array.GetArrayLength() && array[i].GetString() is { } s
           && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    private static double? Number(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) ? Number(v) : null;

    private static double? Number(JsonElement v) => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    /// <summary>Code météo WMO → famille d'icône.</summary>
    public static WeatherKind Kind(int code) => code switch
    {
        0 => WeatherKind.Clear,
        1 or 2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        >= 51 and <= 57 => WeatherKind.Drizzle,
        (>= 61 and <= 67) or (>= 80 and <= 82) => WeatherKind.Rain,
        (>= 71 and <= 77) or 85 or 86 => WeatherKind.Snow,
        >= 95 => WeatherKind.Storm,
        _ => WeatherKind.Cloudy
    };

    /// <summary>Code météo WMO → texte court en français.</summary>
    public static string Describe(int code) => code switch
    {
        0 => "Ciel dégagé",
        1 => "Peu nuageux",
        2 => "Partiellement nuageux",
        3 => "Couvert",
        45 or 48 => "Brouillard",
        >= 51 and <= 55 => "Bruine",
        56 or 57 => "Bruine verglaçante",
        61 => "Pluie faible",
        63 => "Pluie",
        65 => "Forte pluie",
        66 or 67 => "Pluie verglaçante",
        71 => "Neige faible",
        73 => "Neige",
        75 => "Forte neige",
        77 => "Grains de neige",
        80 or 81 => "Averses",
        82 => "Fortes averses",
        85 or 86 => "Averses de neige",
        95 => "Orage",
        96 or 99 => "Orage avec grêle",
        _ => "—"
    };

    public void Dispose() => _timer.Stop();
}
