using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Étape 4B : module Météo repensé (analyse de la réponse, heures, unités, informations, fraîcheur, migration, icônes animées).</summary>
public class WeatherModuleTests
{
    private static void RunOnSta(Action action) { lock (StaGate.Lock) RunOnStaUnlocked(action); }

    private static void RunOnStaUnlocked(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    /// <summary>Réponse d'exemple de l'API : 7 jours, 3 jours d'heures (de minuit), conditions à 14 h 20 le 13/12/2026 dans une ville à UTC+1.</summary>
    private static string SampleJson(bool hourly = true)
    {
        var days = Enumerable.Range(0, 7).Select(i => new DateTime(2026, 12, 13).AddDays(i)).ToList();
        string Arr(IEnumerable<string> items) => "[" + string.Join(",", items) + "]";
        string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var sb = new StringBuilder();
        sb.Append("""{"utc_offset_seconds":3600,"current":{"time":"2026-12-13T14:15","temperature_2m":8.4,"relative_humidity_2m":76,"apparent_temperature":5.9,"is_day":1,"weather_code":61,"wind_speed_10m":18.0,"wind_direction_10m":225,"pressure_msl":1008.7,"precipitation":0.4},""");
        sb.Append("\"daily\":{");
        sb.Append("\"time\":" + Arr(days.Select(d => $"\"{d:yyyy-MM-dd}\"")) + ",");
        sb.Append("\"weather_code\":" + Arr(new[] { "61", "3", "0", "95", "71", "45", "2" }) + ",");
        sb.Append("\"temperature_2m_max\":" + Arr(days.Select((_, i) => N(9 + i))) + ",");
        sb.Append("\"temperature_2m_min\":" + Arr(days.Select((_, i) => N(3 + i))) + ",");
        sb.Append("\"sunrise\":" + Arr(days.Select(d => $"\"{d:yyyy-MM-dd}T08:30\"")) + ",");
        sb.Append("\"sunset\":" + Arr(days.Select(d => $"\"{d:yyyy-MM-dd}T16:55\"")) + ",");
        sb.Append("\"precipitation_probability_max\":" + Arr(days.Select((_, i) => (i * 10 + 20).ToString())) + ",");
        sb.Append("\"precipitation_sum\":" + Arr(days.Select((_, i) => N(i * 0.7))) + ",");
        sb.Append("\"uv_index_max\":" + Arr(days.Select((_, i) => N(1 + i * 0.5))) + "}");
        if (hourly)
        {
            var hours = Enumerable.Range(0, 72).Select(i => new DateTime(2026, 12, 13).AddHours(i)).ToList();
            sb.Append(",\"hourly\":{");
            sb.Append("\"time\":" + Arr(hours.Select(h => $"\"{h:yyyy-MM-dd}T{h:HH}:00\"")) + ",");
            sb.Append("\"temperature_2m\":" + Arr(hours.Select((_, i) => N(i % 24 - 2 + i / 24))) + ",");
            sb.Append("\"weather_code\":" + Arr(hours.Select((_, i) => (i % 2 == 0 ? 61 : 3).ToString())) + ",");
            sb.Append("\"is_day\":" + Arr(hours.Select(h => h.Hour is >= 8 and < 17 ? "1" : "0")) + ",");
            sb.Append("\"precipitation_probability\":" + Arr(hours.Select((_, i) => i == 14 ? "55" : "null")) + ",");
            sb.Append("\"precipitation\":" + Arr(hours.Select((_, i) => N(i % 5 * 0.1))) + ",");
            sb.Append("\"uv_index\":" + Arr(hours.Select((_, i) => i == 14 ? "1.4" : "0")) + "}");
        }
        sb.Append('}');
        return sb.ToString();
    }

    private static WeatherSnapshot Sample(DateTime? now = null, bool hourly = true)
        => WeatherService.ParseForecast(SampleJson(hourly), "Rouen, France", now ?? new DateTime(2026, 12, 13, 14, 16, 0))!;

    // ---------- Analyse de la réponse ----------

    [Fact]
    public void ParseForecast_LitConditionsInfosJoursEtHeures()
    {
        Assert.True(JsonDocument.Parse(SampleJson()).RootElement.TryGetProperty("hourly", out _)); // JSON d'exemple valide
        var w = Sample();
        Assert.Equal(8.4, w.Temperature, 3);
        Assert.Equal(225, w.WindDirection);
        Assert.Equal(1008.7, w.Pressure!.Value, 3);
        Assert.Equal(0.4, w.Precip);
        Assert.Equal(new DateTime(2026, 12, 13, 14, 15, 0), w.PlaceTime);
        Assert.Equal(new DateTime(2026, 12, 13, 14, 16, 0), w.Time);
        // Probabilité de pluie et UV : ceux de l'heure en cours (14 h) dans la prévision heure par heure.
        Assert.Equal(55, w.PrecipProbability);
        Assert.Equal(1.4, w.Uv!.Value, 3);

        Assert.Equal(7, w.Days.Count);
        Assert.Equal(95, w.Days[3].Code); // orage
        Assert.Equal(30, w.Days[1].PrecipProbability);
        Assert.Equal(1.4, w.Days[2].PrecipSum!.Value, 3);
        Assert.Equal(2.5, w.Days[3].UvMax!.Value, 3);
        Assert.Equal(new DateTime(2026, 12, 13, 8, 30, 0), w.Days[0].Sunrise);

        Assert.Equal(72, w.Hours!.Count);
        Assert.Equal(new DateTime(2026, 12, 14, 3, 0, 0), w.Hours[27].Time);
        Assert.False(w.Hours[27].IsDay);
        Assert.True(w.Hours[10].IsDay);
        Assert.Null(w.Hours[3].PrecipProbability); // « null » de l'API
    }

    [Fact]
    public void ParseForecast_SansHeuresNiInfos_RestePermissif()
    {
        const string json = """
        {"current":{"temperature_2m":12.4,"relative_humidity_2m":81,"apparent_temperature":10.1,"is_day":0,"weather_code":61,"wind_speed_10m":14.2},
         "daily":{"time":["2026-11-04","2026-11-05"],"weather_code":[61,3],"temperature_2m_max":[13.0,11.5],"temperature_2m_min":[7.2,null]}}
        """;
        var w = WeatherService.ParseForecast(json, "Rouen")!;
        Assert.Null(w.Hours);
        Assert.Null(w.WindDirection);
        Assert.Null(w.Pressure);
        Assert.Null(w.Uv);
        Assert.Null(w.PlaceTime);
        Assert.Null(w.Days[0].PrecipProbability);
        Assert.Empty(WeatherFormat.NextHours(w, 6));
        Assert.DoesNotContain(WeatherFormat.DetailLines(w, WeatherOptions.From(new ExtraWidgetSettings { WeatherRain = true, WeatherUv = true, WeatherPressure = true })), l => l.Contains("hPa") || l.Contains("UV"));
    }

    [Fact]
    public void NextHours_CommenceAHeureEnCours_EtTraverseMinuit()
    {
        var w = Sample();
        var six = WeatherFormat.NextHours(w, 6);
        Assert.Equal(6, six.Count);
        Assert.Equal(new DateTime(2026, 12, 13, 14, 0, 0), six[0].Time);
        var tail = WeatherFormat.NextHours(w, 24);
        Assert.Equal(24, tail.Count);
        Assert.Equal(new DateTime(2026, 12, 14, 13, 0, 0), tail[^1].Time);
        Assert.Equal(WeatherFormat.MaxHours, WeatherFormat.NextHours(w, 500).Count); // borné
        Assert.Single(WeatherFormat.NextHours(w, 0));
    }

    [Fact]
    public void ForecastUrl_DemandeLeBonNombreDeJours_EtLesHeuresSeulementSiBesoin()
    {
        var url = WeatherService.ForecastUrl(49.44, 1.1, 7, hourly: true);
        Assert.Contains("latitude=49.44&longitude=1.1", url);
        Assert.Contains("forecast_days=7", url);
        Assert.Contains("&hourly=", url);
        Assert.Contains("wind_direction_10m", url);
        Assert.Contains("uv_index_max", url);
        Assert.DoesNotContain("&hourly=", WeatherService.ForecastUrl(49.44, 1.1, 5, hourly: false));
        Assert.Contains("forecast_days=7", WeatherService.ForecastUrl(0, 0, 40, false)); // borné à 7
        Assert.Contains("forecast_days=1", WeatherService.ForecastUrl(0, 0, -3, false));
        Assert.Contains("longitude=-3.5", WeatherService.ForecastUrl(-33.9, -3.5, 3, false)); // point décimal quelle que soit la culture
    }

    [Theory]
    [InlineData(1, false, 6, 2)]  // au moins aujourd'hui et demain (module Soleil)
    [InlineData(5, false, 6, 5)]
    [InlineData(3, true, 24, 3)]  // 23 + 24 heures : 2 jours suffisent, 3 affichés
    [InlineData(1, true, 24, 2)]
    [InlineData(1, true, 48, 2)]  // heures bornées à 24 : deux jours suffisent
    [InlineData(9, false, 6, 7)]
    public void RequiredDays_CouvreJoursEtHeures(int days, bool hourly, int hours, int expected)
        => Assert.Equal(expected, WeatherFormat.RequiredDays(days, hourly, hours));

    [Fact]
    public void ParseGeocodingList_RendTousLesHomonymes_AvecRegion()
    {
        const string json = """
        {"results":[
          {"name":"Rouen","latitude":49.44,"longitude":1.1,"country":"France","admin1":"Normandie"},
          {"name":"Rouen","latitude":-34.1,"longitude":18.4,"country":"Afrique du Sud","admin1":"Cap-Occidental"},
          {"name":"Rouen","latitude":10,"longitude":20},
          {"name":"","latitude":1,"longitude":2},
          {"name":"Sans position"}]}
        """;
        var places = WeatherService.ParseGeocodingList(json);
        Assert.Equal(3, places.Count);
        Assert.Equal("Rouen, Normandie, France", places[0].Label);
        Assert.Equal("Rouen, France", places[0].Display);
        Assert.Equal("Rouen, Cap-Occidental, Afrique du Sud", places[1].Label);
        Assert.Equal("Rouen", places[2].Display);
        Assert.Equal(-34.1, places[1].Latitude);
        Assert.Empty(WeatherService.ParseGeocodingList("""{"generationtime_ms":0.2}"""));
        // L'ancienne lecture du premier résultat reste valable.
        Assert.Equal("Rouen, France", WeatherService.ParseGeocoding(json)!.Value.Place);
    }

    // ---------- Unités et textes ----------

    [Fact]
    public void Unites_Temperature_ConversionEtTexte()
    {
        Assert.Equal(32, WeatherUnits.Temperature(0, "f"));
        Assert.Equal(212, WeatherUnits.Temperature(100, "f"), 6);
        Assert.Equal(-40, WeatherUnits.Temperature(-40, "f"), 6);
        Assert.Equal(20, WeatherUnits.Temperature(20, "c"));
        Assert.Equal(20, WeatherUnits.Temperature(20, "n'importe quoi"));
        Assert.Equal("12°", WeatherUnits.TemperatureText(11.6, "c"));
        Assert.Equal("54°", WeatherUnits.TemperatureText(12.2, "f"));
        Assert.Equal("0°", WeatherUnits.TemperatureText(-0.3, "c")); // jamais « -0° »
        Assert.Equal("-5°", WeatherUnits.TemperatureText(-5, "c"));
    }

    [Fact]
    public void Unites_Vent_ConversionEtTexte()
    {
        Assert.Equal(10, WeatherUnits.Wind(36, "ms"), 6);
        Assert.Equal(62.1371, WeatherUnits.Wind(100, "mph"), 3);
        Assert.Equal(36, WeatherUnits.Wind(36, "kmh"));
        Assert.Equal("14 km/h", WeatherUnits.WindText(14.2, "kmh"));
        Assert.Equal("3,9 m/s", WeatherUnits.WindText(14.2, "ms"));
        Assert.Equal("9 mph", WeatherUnits.WindText(14.2, "mph"));
        Assert.Equal("km/h", WeatherUnits.WindSuffix(null));
        Assert.Equal("mph", WeatherUnits.NormalizeWind("mph"));
        Assert.Equal("kmh", WeatherUnits.NormalizeWind("nœuds"));
        Assert.Equal("f", WeatherUnits.NormalizeTemperature("f"));
        Assert.Equal("c", WeatherUnits.NormalizeTemperature(""));
    }

    [Theory]
    [InlineData(0, "N")]
    [InlineData(22, "N")]
    [InlineData(23, "NE")]
    [InlineData(90, "E")]
    [InlineData(180, "S")]
    [InlineData(225, "SO")]
    [InlineData(270, "O")]
    [InlineData(315, "NO")]
    [InlineData(359, "N")]
    [InlineData(-45, "NO")]
    [InlineData(720, "N")]
    public void Compass_PointsCardinauxFrancais(double degrees, string expected)
        => Assert.Equal(expected, WeatherFormat.Compass(degrees));

    [Fact]
    public void Libelles_HeuresEtJours()
    {
        Assert.Equal("14 h", WeatherFormat.HourLabel(new DateTime(2026, 12, 13, 14, 30, 0)));
        Assert.Equal("0 h", WeatherFormat.HourLabel(new DateTime(2026, 12, 14, 0, 0, 0)));
        var today = new DateTime(2026, 12, 13, 14, 0, 0);
        Assert.Equal("Auj.", WeatherFormat.DayLabel(today.Date, today));
        Assert.Equal("Lun.", WeatherFormat.DayLabel(new DateTime(2026, 12, 14), today));
        Assert.Equal("0,3 mm", WeatherFormat.PrecipText(0.3));
        Assert.Equal("12 mm", WeatherFormat.PrecipText(12.4));
    }

    // ---------- Informations choisies ----------

    private static WeatherOptions Opts(Action<ExtraWidgetSettings>? change = null)
    {
        var s = new ExtraWidgetSettings();
        change?.Invoke(s);
        return WeatherOptions.From(s);
    }

    [Fact]
    public void DetailLines_ParDefaut_RessentiHumiditeVentEtDirection()
    {
        var lines = WeatherFormat.DetailLines(Sample(), Opts());
        Assert.Equal(new[] { "Ressenti 6° · Humidité 76 %", "Vent 18 km/h SO" }, lines);
    }

    [Fact]
    public void DetailLines_ToutesLesInfos_DansLOrdre_EtUnites()
    {
        var o = Opts(s =>
        {
            s.WeatherRain = true; s.WeatherUv = true; s.WeatherPressure = true;
            s.WeatherTemperatureUnit = "f"; s.WeatherWindUnit = "mph";
        });
        var lines = WeatherFormat.DetailLines(Sample(), o);
        Assert.Equal(3, lines.Count);
        Assert.Equal("Ressenti 43° · Humidité 76 %", lines[0]);
        Assert.Equal("Vent 11 mph SO · Pluie 55 % · 0 mm", lines[1]);
        Assert.Equal("UV 1 · 1009 hPa", lines[2]);
    }

    [Fact]
    public void DetailLines_UneInfoSeule_OuAucune()
    {
        Assert.Equal(new[] { "1009 hPa" }, WeatherFormat.DetailLines(Sample(), Opts(s =>
        {
            s.WeatherFeels = false; s.WeatherHumidity = false; s.WeatherWind = false; s.WeatherWindDirection = false; s.WeatherPressure = true;
        })));
        Assert.Empty(WeatherFormat.DetailLines(Sample(), Opts(s =>
        {
            s.WeatherFeels = false; s.WeatherHumidity = false; s.WeatherWind = false; s.WeatherWindDirection = false;
        })));
        // Direction sans vitesse : « Vent SO ».
        Assert.Equal(new[] { "Vent SO" }, WeatherFormat.DetailLines(Sample(), Opts(s =>
        {
            s.WeatherFeels = false; s.WeatherHumidity = false; s.WeatherWind = false;
        })));
    }

    // ---------- Fraîcheur ----------

    [Fact]
    public void UpdatedLine_FraicheStaleHorsLigne()
    {
        var now = new DateTime(2026, 12, 13, 15, 0, 0);
        Assert.Equal("Mis à jour à 14:50", WeatherFormat.UpdatedLine(now.AddMinutes(-10), false, now, true));
        Assert.Null(WeatherFormat.UpdatedLine(now.AddMinutes(-10), false, now, false)); // heure non demandée
        var stale = WeatherFormat.UpdatedLine(now.AddMinutes(-42), false, now, false);
        Assert.StartsWith("Données anciennes · mises à jour à 14:18", stale); // toujours signalé, même sans l'option
        Assert.Contains("il y a 42 min", stale);
        Assert.Equal("Hors ligne · mises à jour à 14:30", WeatherFormat.UpdatedLine(now.AddMinutes(-30), true, now, false));
        Assert.Equal("Hors ligne", WeatherFormat.UpdatedLine(null, true, now, true));
        Assert.Null(WeatherFormat.UpdatedLine(null, false, now, true));
        Assert.Equal(WeatherFreshness.Fresh, WeatherFormat.Freshness(now.AddMinutes(-19), false, now));
        Assert.Equal(WeatherFreshness.Stale, WeatherFormat.Freshness(now.AddMinutes(-21), false, now));
        Assert.Equal(WeatherFreshness.Offline, WeatherFormat.Freshness(now, true, now));
    }

    // ---------- Migration et réglages ----------

    [Fact]
    public void Migration_AncienneConfig_GardeVilleEtPosition_ValeursParDefautDAujourdHuiEnMieux()
    {
        var c = JsonSerializer.Deserialize<AppConfig>(
            """{"Weather":{"City":"Rouen","Place":"Rouen, France","Latitude":49.44,"Longitude":1.1},"WidgetExtras":{"TempMax":90}}""")!;
        c.MigrateLegacySettings();
        Assert.Equal("Rouen", c.Weather.City);
        Assert.Equal("Rouen, France", c.Weather.Place);
        Assert.Equal(49.44, c.Weather.Latitude);
        Assert.Equal(1.1, c.Weather.Longitude);
        var e = c.WidgetExtras;
        Assert.Equal(90, e.TempMax); // réglages voisins intacts
        Assert.Equal(5, e.WeatherDays);
        Assert.False(e.WeatherHourly);
        Assert.Equal(6, e.WeatherHours);
        Assert.True(e.WeatherFeels && e.WeatherHumidity && e.WeatherWind && e.WeatherWindDirection);
        Assert.False(e.WeatherRain || e.WeatherUv || e.WeatherPressure);
        Assert.Equal("c", e.WeatherTemperatureUnit);
        Assert.Equal("kmh", e.WeatherWindUnit);
        Assert.True(e.WeatherShowUpdated && e.WeatherAnimateIcons);
        Assert.False(e.WeatherAnimateSmallIcons); // seule la grande icône s'anime par défaut
    }

    [Fact]
    public void Reglages_SontBornesEtNormalises_EtSurvivent_ALaSerialisation()
    {
        var e = new ExtraWidgetSettings { WeatherDays = 12, WeatherHours = 99, WeatherTemperatureUnit = "x", WeatherWindUnit = "y" };
        Assert.Equal(7, e.WeatherDays);
        Assert.Equal(24, e.WeatherHours);
        Assert.Equal("c", e.WeatherTemperatureUnit);
        Assert.Equal("kmh", e.WeatherWindUnit);
        e.WeatherDays = 0;
        Assert.Equal(1, e.WeatherDays);

        e.WeatherDays = 3; e.WeatherHourly = true; e.WeatherTemperatureUnit = "f"; e.WeatherWindUnit = "ms"; e.WeatherRain = true; e.WeatherAnimateIcons = false;
        var back = JsonSerializer.Deserialize<ExtraWidgetSettings>(JsonSerializer.Serialize(e))!;
        Assert.Equal((3, true, "f", "ms", true, false), (back.WeatherDays, back.WeatherHourly, back.WeatherTemperatureUnit, back.WeatherWindUnit, back.WeatherRain, back.WeatherAnimateIcons));
    }

    [Fact]
    public void Catalogue_ProprietesMeteo_ExposeesParLInspecteur_AvecLesDefautsDesReglages()
    {
        var defaults = new ExtraWidgetSettings();
        var keys = new[]
        {
            "weather.days", "weather.hourly", "weather.hours", "weather.feels", "weather.humidity", "weather.wind", "weather.windDirection",
            "weather.rain", "weather.uv", "weather.pressure", "weather.temperatureUnit", "weather.windUnit", "weather.updated", "weather.animate", "weather.animateSmall"
        };
        foreach (var key in keys)
        {
            var p = StyleCatalog.Get(key);
            Assert.Equal("weather", p.Module);
        }
        Assert.Equal((double)defaults.WeatherDays, StyleCatalog.Get("weather.days").Default);
        Assert.Equal((double)defaults.WeatherHours, StyleCatalog.Get("weather.hours").Default);
        Assert.Equal(7, StyleCatalog.Get("weather.days").Max);
        Assert.Equal(3, StyleCatalog.Get("weather.windUnit").Choices.Count);

        var sources = new InspectorSources
        {
            Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "weather", Extra = new ExtraWidgetSettings(),
            SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings()
        };
        var model = InspectorModel.ForModule(sources);
        foreach (var key in keys) Assert.NotNull(model.Find(key));
        model.Find("weather.days")!.Set(3.0);
        model.Find("weather.rain")!.Set(true);
        model.Find("weather.windUnit")!.Set("mph");
        Assert.Equal(3, sources.Extra!.WeatherDays);
        Assert.True(sources.Extra.WeatherRain);
        Assert.Equal("mph", sources.Extra.WeatherWindUnit);
        Assert.True(model.Find("weather.days")!.IsModified);
    }

    // ---------- Rendu ----------

    private static BitmapSource Render(FrameworkElement element, double max = 2000)
    {
        element.Measure(new Size(max, max));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)element.DesiredSize.Width), Math.Max(1, (int)element.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var data = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(data, bitmap.PixelWidth * 4, 0);
        return data;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    [Fact]
    public void Icones_ChaqueFamille_JourEtNuit_SansException_EtAnimeesDifferentDeLImmobile()
    {
        RunOnSta(() =>
        {
            foreach (var kind in Enum.GetValues<WeatherKind>())
                foreach (var day in new[] { true, false })
                {
                    var icon = new WeatherIcon { Width = 64, Height = 64, Kind = kind, IsDay = day };
                    var still = Pixels(Render(icon));
                    Assert.Contains(still, b => b != 0); // quelque chose est dessiné
                    Assert.False(icon.Motion); // pas de fenêtre : pas d'animation lancée
                    var frames = new List<byte[]>();
                    icon.Motion = true;
                    foreach (var phase in new[] { 0.0, 0.07, 0.13, 0.3, 0.5, 0.77, 0.99, 1.0 })
                    {
                        icon.Phase = phase;
                        frames.Add(Pixels(Render(icon)));
                    }
                    // Toutes les familles bougent : au moins deux images différentes dans le cycle.
                    Assert.True(frames.Select(Convert.ToBase64String).Distinct().Count() > 1, $"{kind} {(day ? "jour" : "nuit")} : pas de mouvement");
                    // Retour à l'immobile : dessin d'origine, quelle que soit la phase.
                    icon.Motion = false;
                    icon.Phase = 0.6;
                    Assert.Equal(Convert.ToBase64String(still), Convert.ToBase64String(Pixels(Render(icon))));
                }
        });
    }

    [Fact]
    public void Icones_PluieEtNeige_TombentVraiment_OrageClaque()
    {
        RunOnSta(() =>
        {
            foreach (var kind in new[] { WeatherKind.Rain, WeatherKind.Snow, WeatherKind.Drizzle })
            {
                var icon = new WeatherIcon { Width = 48, Height = 48, Kind = kind, Motion = true, Phase = 0.1 };
                var a = Convert.ToBase64String(Pixels(Render(icon)));
                icon.Phase = 0.6;
                Assert.NotEqual(a, Convert.ToBase64String(Pixels(Render(icon))));
            }
            // Orage : l'éclair est plus lumineux pendant l'éclat (phase 0,10) que dans le calme (phase 0,8).
            var storm = new WeatherIcon { Width = 48, Height = 48, Kind = WeatherKind.Storm, Motion = true, Phase = 0.10 };
            var flash = Pixels(Render(storm)).Select(b => (long)b).Sum();
            storm.Phase = 0.8;
            Assert.True(flash > Pixels(Render(storm)).Select(b => (long)b).Sum());
        });
    }

    [Fact]
    public void Icones_OptionOuThemeCoupentLAnimation()
    {
        RunOnSta(() =>
        {
            var window = new Window { Width = 200, Height = 200, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000 };
            var icon = new WeatherIcon { Width = 64, Height = 64, Kind = WeatherKind.Rain };
            window.Content = icon;
            window.Show();
            try
            {
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
                Assert.True(icon.IsLoaded);
                Assert.True(icon.Motion, "animation lancée une fois l'icône affichée");
                icon.Animated = false;
                Assert.False(icon.Motion);
                Assert.Equal(0, icon.Phase);
                icon.Animated = true;
                Assert.True(icon.Motion);
                icon.AnimationScale = 0; // animations coupées dans le thème ou le module
                Assert.False(icon.Motion);
                icon.AnimationScale = 2;
                Assert.True(icon.Motion);
                icon.Kind = WeatherKind.Snow; // la durée du cycle change : l'animation repart
                Assert.True(icon.Motion);
                icon.Visibility = Visibility.Collapsed;
                Assert.False(icon.Motion);
            }
            finally
            {
                window.Content = null;
                window.Close();
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { }); // Unloaded : l'icône se désabonne
            }
        });
    }

    [Fact]
    public void Module_Rendu_ToutesOptions_ElementsDeplacables_EtNombreDIcones()
    {
        RunOnSta(() =>
        {
            var settings = new ExtraWidgetSettings
            {
                WeatherDays = 7, WeatherHourly = true, WeatherHours = 8, WeatherRain = true, WeatherUv = true, WeatherPressure = true,
                WeatherTemperatureUnit = "f", WeatherWindUnit = "mph"
            };
            var widget = new WeatherWidgetContent(settings);
            Render(widget); // état « Recherche de la météo… »
            widget.Update(Sample(DateTime.Now), null);
            var image = Render(widget);
            Assert.True(image.PixelWidth >= 7 * 62 && image.PixelHeight > 150);

            var keys = Movable.FindAll(widget).Select(Movable.GetKey).ToList();
            foreach (var key in new[] { "title", "icon", "temp", "desc", "info", "hours", "forecast", "updated" })
                Assert.Contains(key, keys);
            Assert.Equal(1 + 7 + 8, Descendants<WeatherIcon>(widget).Count());
            var texts = Descendants<TextBlock>(widget).ToList();
            Assert.Contains(texts, t => TextPart.GetKey(t) == "temp" && t.Text == "47°"); // 8,4 °C
            Assert.Equal(7, texts.Count(t => TextPart.GetKey(t) == "range"));
            Assert.Equal(8, texts.Count(t => TextPart.GetKey(t) == "hourTemp"));
            Assert.Contains(texts, t => TextPart.GetKey(t) == "details" && t.Text.Contains("mph SO") && t.Text.Contains("hPa") && t.Text.Contains("UV"));

            // Moins de jours, sans heures, unités d'origine, sans la pluie.
            settings.WeatherDays = 1; settings.WeatherHourly = false; settings.WeatherRain = false; settings.WeatherTemperatureUnit = "c";
            widget.Apply(settings);
            Render(widget);
            Assert.Equal(1 + 1, Descendants<WeatherIcon>(widget).Count());
            Assert.Contains(Descendants<TextBlock>(widget), t => TextPart.GetKey(t) == "temp" && t.Text == "8°");
        });
    }

    [Fact]
    public void Module_IconesAnimeesEtImmobiles_SansException_ChaqueCodeMeteo()
    {
        RunOnSta(() =>
        {
            foreach (var code in new[] { 0, 2, 3, 45, 53, 63, 73, 95 })
                foreach (var animated in new[] { true, false })
                    foreach (var small in new[] { true, false })
                    {
                        var json = SampleJson().Replace("\"weather_code\":61,", $"\"weather_code\":{code},");
                        var widget = new WeatherWidgetContent(new ExtraWidgetSettings { WeatherAnimateIcons = animated, WeatherAnimateSmallIcons = small, WeatherHourly = true });
                        widget.Update(WeatherService.ParseForecast(json, "Rouen")!, null);
                        Render(widget);
                        var icons = Descendants<WeatherIcon>(widget).ToList();
                        Assert.True(icons.Count > 2);
                        // La grande icône suit l'option générale ; les petites (heures et jours) demandent en plus leur propre option.
                        Assert.Equal(animated, icons.Where(i => i.Width >= 40).Single().Animated);
                        foreach (var icon in icons.Where(i => i.Width < 40)) Assert.Equal(animated && small, icon.Animated);
                    }
        });
    }

    [Fact]
    public void Module_DonneesPerimees_SontSignaleesEnOrange_EtLeClicAnnonceLActualisation()
    {
        RunOnSta(() =>
        {
            var widget = new WeatherWidgetContent();
            widget.Update(Sample(DateTime.Now.AddMinutes(-3)), null);
            Render(widget);
            var updated = () => Descendants<TextBlock>(widget).First(t => TextPart.GetKey(t) == "updated");
            Assert.StartsWith("Mis à jour à ", updated().Text);
            Assert.Equal(Visibility.Visible, updated().Visibility);

            widget.Update(Sample(DateTime.Now.AddHours(-2)), null);
            Assert.StartsWith("Données anciennes", updated().Text);
            var brush = Assert.IsType<SolidColorBrush>(updated().Foreground);
            Assert.True(brush.Color.R > 200 && brush.Color.G < 200 && brush.Color.B < 120); // orange

            widget.Update(Sample(DateTime.Now.AddMinutes(-3)), "Météo indisponible (pas de connexion ?).");
            Assert.StartsWith("Hors ligne", updated().Text);

            widget.Update(Sample(DateTime.Now), null);
            widget.SetRefreshing();
            Assert.Equal("Actualisation…", updated().Text);
            widget.Tick(DateTime.Now); // pas d'écrasement pendant la lecture
            Assert.Equal("Actualisation…", updated().Text);
            widget.Update(Sample(DateTime.Now), null);
            Assert.StartsWith("Mis à jour à ", updated().Text);

            // Heure non demandée : rien tant que les données sont fraîches, mais l'avertissement reste.
            var quiet = new WeatherWidgetContent(new ExtraWidgetSettings { WeatherShowUpdated = false });
            quiet.Update(Sample(DateTime.Now), null);
            Render(quiet);
            Assert.Equal(Visibility.Collapsed, Descendants<TextBlock>(quiet).First(t => TextPart.GetKey(t) == "updated").Visibility);
            quiet.Update(Sample(DateTime.Now.AddHours(-1)), null);
            Assert.StartsWith("Données anciennes", Descendants<TextBlock>(quiet).First(t => TextPart.GetKey(t) == "updated").Text);
        });
    }

    [Fact]
    public void Module_SansDonnees_AfficheLeMessage()
    {
        RunOnSta(() =>
        {
            var widget = new WeatherWidgetContent();
            widget.Update(null, "Ville « Xyz » introuvable.");
            Render(widget);
            Assert.Contains(Descendants<TextBlock>(widget), t => t.Text == "Ville « Xyz » introuvable." && t.Visibility == Visibility.Visible);
            Assert.DoesNotContain(Descendants<WeatherIcon>(widget), i => i.IsVisible);
        });
    }
}
