using System.Globalization;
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

/// <summary>Étape 4D : Lune, Qualité de l'air et Soleil repensés (astronomie locale, fuseaux, indices, rendu).</summary>
public class SkyModulesTests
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(120)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static readonly AstroPlace Paris = new(48.8566, 2.3522, "Paris, France", null, "Europe/Paris");
    private static readonly AstroPlace Tokyo = new(35.6762, 139.6503, "Tokyo, Japon", 32400, "Asia/Tokyo");
    private static readonly AstroPlace Tromso = new(69.6492, 18.9553, "Tromsø, Norvège", null, "Europe/Oslo");

    private static DateTime Utc(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    /// <summary>Écart en minutes entre l'heure locale du lieu de l'événement et l'heure de référence « HH:mm ».</summary>
    private static double MinutesFrom(AstroPlace place, DateTime? utc, string hhmm)
    {
        Assert.NotNull(utc);
        var local = place.ToLocal(utc!.Value);
        var expected = local.Date + TimeSpan.Parse(hhmm, CultureInfo.InvariantCulture);
        return Math.Abs((local - expected).TotalMinutes);
    }

    // ---------- Soleil : valeurs de référence (almanach) ----------

    [Theory]
    [InlineData("2024-06-21", "05:47", "21:58")] // Paris, solstice d'été
    [InlineData("2024-12-21", "08:42", "16:57")] // Paris, solstice d'hiver
    public void Soleil_Paris_LeverEtCoucher_ProchesDesAlmanachs(string date, string rise, string set)
    {
        var day = SunCalc.Day(DateTime.Parse(date, CultureInfo.InvariantCulture), Paris);
        Assert.True(MinutesFrom(Paris, day.Sunrise, rise) <= 4, $"lever {Paris.ToLocal(day.Sunrise!.Value):HH:mm}");
        Assert.True(MinutesFrom(Paris, day.Sunset, set) <= 4, $"coucher {Paris.ToLocal(day.Sunset!.Value):HH:mm}");
    }

    [Theory]
    [InlineData("2024-06-21", "04:25", "19:00")] // Tokyo, solstice d'été
    [InlineData("2024-12-21", "06:47", "16:32")] // Tokyo, solstice d'hiver
    public void Soleil_Tokyo_LeverEtCoucher_ALHeureDeTokyo(string date, string rise, string set)
    {
        var day = SunCalc.Day(DateTime.Parse(date, CultureInfo.InvariantCulture), Tokyo);
        Assert.True(MinutesFrom(Tokyo, day.Sunrise, rise) <= 4, $"lever {Tokyo.ToLocal(day.Sunrise!.Value):HH:mm}");
        Assert.True(MinutesFrom(Tokyo, day.Sunset, set) <= 4, $"coucher {Tokyo.ToLocal(day.Sunset!.Value):HH:mm}");
    }

    [Fact]
    public void Soleil_MidiSolaireEtDureeDuJour_SontCoherents()
    {
        var day = SunCalc.Day(new DateTime(2024, 6, 21), Paris);
        var middle = day.Sunrise!.Value + (day.Sunset!.Value - day.Sunrise.Value) / 2;
        Assert.True(Math.Abs((day.SolarNoon - middle).TotalMinutes) < 6);
        Assert.InRange(day.Length.TotalHours, 15.9, 16.4); // ~16 h 11 à Paris le 21 juin
        // Midi solaire de Paris en juin : environ 13 h 52 (heure d'été).
        Assert.True(MinutesFrom(Paris, day.SolarNoon, "13:52") <= 4);
        var winter = SunCalc.Day(new DateTime(2024, 12, 21), Paris);
        Assert.InRange(winter.Length.TotalHours, 8.0, 8.5); // ~8 h 15
    }

    [Fact]
    public void Soleil_Crepuscules_Ordre_EtDureeRaisonnable()
    {
        var d = SunCalc.Day(new DateTime(2024, 12, 21), Paris);
        // Matin : astronomique < nautique < civil < lever < midi < coucher < civil < nautique < astronomique.
        Assert.True(d.AstronomicalDawn < d.NauticalDawn && d.NauticalDawn < d.CivilDawn && d.CivilDawn < d.Sunrise);
        Assert.True(d.Sunset < d.CivilDusk && d.CivilDusk < d.NauticalDusk && d.NauticalDusk < d.AstronomicalDusk);
        var civil = (d.Sunrise!.Value - d.CivilDawn!.Value).TotalMinutes;
        Assert.InRange(civil, 33, 45);       // crépuscule civil d'hiver à 49 degrés nord
        var nautical = (d.CivilDawn.Value - d.NauticalDawn!.Value).TotalMinutes;
        Assert.InRange(nautical, 38, 55);
        // Heure dorée : du Soleil à -4 degrés (juste avant le lever) à 6 degrés (une heure après).
        Assert.True(d.GoldenMorningStart < d.Sunrise && d.GoldenMorningEnd > d.Sunrise);
        Assert.InRange((d.GoldenMorningEnd!.Value - d.Sunrise.Value).TotalMinutes, 40, 90);
        Assert.True(d.GoldenEveningStart < d.Sunset && d.GoldenEveningEnd > d.Sunset);

        // À Tokyo (35 degrés), le crépuscule civil est plus court qu'à Paris.
        var t = SunCalc.Day(new DateTime(2024, 12, 21), Tokyo);
        Assert.InRange((t.Sunrise!.Value - t.CivilDawn!.Value).TotalMinutes, 27, 38);
    }

    [Fact]
    public void Soleil_PariseEnEte_LaNuitAstronomiqueNExistePas_LesPolesOntJourEtNuitPolaires()
    {
        var d = SunCalc.Day(new DateTime(2024, 6, 21), Paris);
        Assert.Null(d.AstronomicalDawn); // le Soleil ne descend qu'à -17,6 degrés
        Assert.NotNull(d.NauticalDawn);
        Assert.NotNull(d.CivilDawn);

        var summer = SunCalc.Day(new DateTime(2024, 6, 21), Tromso);
        Assert.True(summer.PolarDay);
        Assert.Null(summer.Sunrise);
        Assert.Equal(24, summer.Length.TotalHours);
        var winter = SunCalc.Day(new DateTime(2024, 12, 21), Tromso);
        Assert.True(winter.PolarNight);
        Assert.Null(winter.Sunrise);
        Assert.Equal(TimeSpan.Zero, winter.Length);
        var model = SunModel.NextEvent(summer, summer, Utc("2024-06-21T12:00:00Z"), Tromso, false);
        Assert.Equal("Jour polaire", model);
        Assert.Equal("Nuit polaire", SunModel.NextEvent(winter, winter, Utc("2024-12-21T12:00:00Z"), Tromso, false));
    }

    // ---------- Fuseau de la ville différent de celui du PC ----------

    [Fact]
    public void Fuseau_VilleATokyo_LesHeuresSontCellesDeTokyo_QuelQueSoitLePC()
    {
        // Même instant (lever à Tokyo le 21 juin 2024, vers 19 h 25 UTC la veille) : l'heure affichée est celle de Tokyo.
        var day = SunCalc.Day(new DateTime(2024, 6, 21), Tokyo);
        Assert.Equal(new DateTime(2024, 6, 20, 19, 25, 0).Hour, day.Sunrise!.Value.Hour); // en UTC : 19 h la veille
        Assert.Equal(20, day.Sunrise.Value.Day);
        var shown = SunModel.Time(day.Sunrise, Tokyo, pcTime: false);
        Assert.Matches("^04:2[0-9]$", shown); // 04:25 à Tokyo
        // Un PC à Paris verrait 21 h 25 (heure d'été) : jamais ce que montre le module sans l'option « heure du PC ».
        Assert.Equal(Tokyo.ToLocal(day.Sunrise.Value).ToString("HH:mm"), shown);
        // Option « heure du PC » : même événement, converti vers le fuseau du PC.
        var pc = SunModel.Time(day.Sunrise, Tokyo, pcTime: true);
        Assert.Equal(TimeZoneInfo.ConvertTimeFromUtc(day.Sunrise.Value, TimeZoneInfo.Local).ToString("HH:mm"), pc);
    }

    [Fact]
    public void Fuseau_IdentifiantIanaOuDecalageFixe_DonnentLaMemeHeure_EtLePasDHeureDEteEstSuivi()
    {
        var byOffset = Tokyo with { TimeZoneId = null };
        Assert.Equal(Tokyo.ToLocal(Utc("2024-06-20T19:25:00Z")), byOffset.ToLocal(Utc("2024-06-20T19:25:00Z")));
        // Paris : +2 h en été, +1 h en hiver (jours calculés avec le fuseau du lieu, pas celui du PC).
        Assert.Equal(7200, Paris.OffsetSeconds(Utc("2024-06-21T10:00:00Z")));
        Assert.Equal(3600, Paris.OffsetSeconds(Utc("2024-12-21T10:00:00Z")));
        // Lieu sans fuseau connu : fuseau théorique de sa longitude.
        var unknown = new AstroPlace(0, 150, "Quelque part");
        Assert.Equal(10 * 3600, unknown.OffsetSeconds(Utc("2024-06-21T10:00:00Z")));
        // Jour du changement d'heure (31 mars 2024, Paris) : 23 h de jour civil.
        var start = Paris.LocalToUtc(new DateTime(2024, 3, 31));
        var end = Paris.LocalToUtc(new DateTime(2024, 4, 1));
        Assert.Equal(23, (end - start).TotalHours);
    }

    [Fact]
    public void Fuseau_PrevisionOpenMeteo_PorteLeFuseauDeLaVille()
    {
        var json = """{"utc_offset_seconds":32400,"timezone":"Asia/Tokyo","current":{"time":"2026-12-13T22:15","temperature_2m":5,"relative_humidity_2m":60,"apparent_temperature":3,"is_day":0,"weather_code":0,"wind_speed_10m":8}}""";
        var w = WeatherService.ParseForecast(json, "Tokyo, Japon")!;
        Assert.Equal("Asia/Tokyo", w.TimeZoneId);
        Assert.Equal(32400, w.UtcOffsetSeconds);
        var settings = new WeatherSettings { City = "Tokyo", Place = "Tokyo, Japon", Latitude = 35.6762, Longitude = 139.6503 };
        var place = AstroPlace.From(settings, w)!;
        Assert.Equal("Asia/Tokyo", place.TimeZoneId);
        Assert.False(place.IsPc);
        // Ville choisie mais pas encore localisée : pas de lieu (le module attend) ; sans ville : position du PC.
        Assert.Null(AstroPlace.From(new WeatherSettings { City = "Rouen" }, null));
        Assert.True(AstroPlace.From(new WeatherSettings(), null)!.IsPc);
    }

    [Fact]
    public void LieuDuPc_FuseauConnuOuMeridienDuFuseau()
    {
        var paris = PcLocation.For(TimeZoneInfo.CreateCustomTimeZone("Romance Standard Time", TimeSpan.FromHours(1), "x", "x"));
        Assert.InRange(paris.Latitude, 48, 50);
        Assert.True(paris.IsPc);
        var unknown = PcLocation.For(TimeZoneInfo.CreateCustomTimeZone("Zone inconnue", TimeSpan.FromHours(4), "x", "x"));
        Assert.Equal(60, unknown.Longitude);
        Assert.NotNull(SunModel.ZoneNote(paris, Utc("2024-06-21T10:00:00Z"), false)); // « Position estimée d'après le fuseau du PC »
    }

    [Fact]
    public void Soleil_Textes_ProchainEvenementEtZone()
    {
        var day = SunCalc.Day(new DateTime(2024, 12, 21), Paris);
        var tomorrow = SunCalc.Day(new DateTime(2024, 12, 22), Paris);
        var noon = day.SolarNoon;
        var o = SunOptions.From(new ExtraWidgetSettings());
        var details = SunModel.DetailsLine(day, tomorrow, noon, Paris, o)!;
        Assert.Contains("Durée du jour 8 h", details);
        Assert.Contains("Coucher dans 4 h", details);
        Assert.StartsWith("Lever dans", SunModel.NextEvent(day, tomorrow, day.Sunrise!.Value.AddMinutes(-25), Paris, false));
        Assert.StartsWith("Lever demain à 08:4", SunModel.NextEvent(day, tomorrow, day.Sunset!.Value.AddHours(2), Paris, false));
        Assert.Null(SunModel.DetailsLine(day, tomorrow, noon, Paris, o with { DayLength = false, Next = false }));

        var all = new ExtraWidgetSettings { SunCivil = true, SunNautical = true, SunAstronomical = true, SunGolden = true, SunNoon = true };
        var lines = SunModel.TwilightLines(day, Paris, SunOptions.From(all));
        Assert.Equal(3, lines.Count);
        Assert.StartsWith("Crépuscule civil : 08:", lines[0]);
        Assert.StartsWith("Heure dorée : ", SunModel.GoldenLine(day, Paris, false));
        Assert.StartsWith("Midi solaire 12:", SunModel.NoonLine(day, Paris, false));

        // Mention du fuseau : la ville est dans un autre fuseau que celui du PC (ou non).
        var note = SunModel.ZoneNote(Tokyo, noon, pcTime: false);
        var pcOffset = (int)TimeZoneInfo.Local.GetUtcOffset(noon).TotalSeconds;
        if (pcOffset == 32400) Assert.Null(note); else Assert.Equal("Heures de la ville (UTC+9)", note);
        var pcNote = SunModel.ZoneNote(Tokyo, noon, pcTime: true);
        if (pcOffset == 32400) Assert.Null(pcNote); else Assert.StartsWith("Heures du PC", pcNote);
    }

    // ---------- Lune ----------

    [Theory]
    [InlineData("2025-01-06T23:56:00Z", 0.25)]
    [InlineData("2025-01-13T22:27:00Z", 0.5)]
    [InlineData("2025-01-21T20:31:00Z", 0.75)]
    [InlineData("2025-01-29T12:36:00Z", 0.0)]
    public void Lune_ProchainePhase_AUneMinuteOuDeuxDesAlmanachs(string expected, double fraction)
    {
        var next = MoonCalc.NextPhase(Utc("2025-01-01T00:00:00Z"), fraction);
        Assert.True(Math.Abs((next - Utc(expected)).TotalMinutes) < 20, $"écart {(next - Utc(expected)).TotalMinutes:0} min");
    }

    [Fact]
    public void Lune_Elongation_PhasesConnues_EtDistances()
    {
        var full = MoonCalc.Elongation(Utc("2024-04-23T23:49:00Z"));
        Assert.InRange(full, 179.5, 180.5);
        var newMoon = MoonCalc.Elongation(Utc("2024-04-08T18:21:00Z"));
        Assert.True(newMoon < 0.5 || newMoon > 359.5, $"{newMoon}");
        // Super lune du 17 octobre 2024 : environ 357 360 km.
        Assert.InRange(MoonCalc.DistanceKm(Utc("2024-10-17T11:26:00Z")), 355500, 359500);
        // Un mois lunaire contient un périgée (356 400 à 370 400 km) et un apogée (404 000 à 406 700 km).
        var distances = Enumerable.Range(0, 28 * 24).Select(h => MoonCalc.DistanceKm(Utc("2024-04-01T00:00:00Z").AddHours(h))).ToList();
        Assert.InRange(distances.Min(), 356000, 370500);
        Assert.InRange(distances.Max(), 403500, 407000);
        var text = MoonCalc.DistanceText(357399);
        Assert.StartsWith("357", text);
        Assert.EndsWith("400 km", text);
    }

    [Fact]
    public void Lune_ProchainesPhases_SontOrdonneesEtDansLeFutur()
    {
        var utc = Utc("2026-12-13T12:00:00Z");
        var s = MoonModel.Compute(utc, Paris);
        Assert.Equal(4, s.Upcoming.Count);
        Assert.True(s.Upcoming.Zip(s.Upcoming.Skip(1)).All(p => p.First.Utc < p.Second.Utc));
        Assert.All(s.Upcoming, p => Assert.True(p.Utc > utc && p.Utc < utc.AddDays(30)));
        // Pleine lune du 24 décembre 2026 vers 01 h UTC ; nouvelle lune du 9 décembre 2026 vers 23 h UTC (déjà passée).
        var full = s.Upcoming.First(p => p.Name == "Pleine lune").Utc;
        Assert.InRange((full - Utc("2026-12-24T01:28:00Z")).TotalHours, -4, 4);
        var o = MoonOptions.From(new ExtraWidgetSettings { MoonNext = "newfull" });
        Assert.Equal(2, MoonModel.NextLines(s, o).Count);
        Assert.Equal(3, MoonModel.NextLines(s, o with { Next = "three" }).Count);
        Assert.Empty(MoonModel.NextLines(s, o with { Next = "none" }));
    }

    [Fact]
    public void Lune_LeverEtCoucher_ProchesDeLaPleineEtDeLaNouvelleLune_EtCoherentsAvecLAltitude()
    {
        // Pleine lune du 13 janvier 2025 : elle se lève vers le coucher du Soleil, se couche vers son lever.
        var date = new DateTime(2025, 1, 13);
        var moon = MoonCalc.Day(date, Paris);
        var sun = SunCalc.Day(date, Paris);
        Assert.NotNull(moon.Rise);
        Assert.True(Math.Abs((moon.Rise!.Value - sun.Sunset!.Value).TotalMinutes) < 90, $"lever {Paris.ToLocal(moon.Rise.Value):HH:mm} / coucher du Soleil {Paris.ToLocal(sun.Sunset.Value):HH:mm}");
        var next = MoonCalc.Day(date.AddDays(1), Paris);
        Assert.True(Math.Abs((next.Set!.Value - SunCalc.Day(date.AddDays(1), Paris).Sunrise!.Value).TotalMinutes) < 100);

        // Nouvelle lune du 29 janvier 2025 : elle se lève et se couche avec le Soleil (à 1 h 30 près).
        var newDay = new DateTime(2025, 1, 29);
        var nm = MoonCalc.Day(newDay, Paris);
        var ns = SunCalc.Day(newDay, Paris);
        Assert.True(Math.Abs((nm.Rise!.Value - ns.Sunrise!.Value).TotalMinutes) < 90);
        Assert.True(Math.Abs((nm.Set!.Value - ns.Sunset!.Value).TotalMinutes) < 90);

        // À l'instant calculé, l'altitude du centre est bien celle du seuil de lever (parallaxe comprise : environ +0,1 degré).
        var altitude = MoonCalc.Altitude(moon.Rise.Value, Paris.Latitude, Paris.Longitude);
        Assert.InRange(altitude, -0.1, 0.4);
        Assert.InRange(MoonCalc.RiseAltitude(moon.Rise.Value), 0.0, 0.3);
        // Une minute plus tard, la Lune est au-dessus de l'horizon.
        Assert.True(MoonCalc.Altitude(moon.Rise.Value.AddMinutes(5), Paris.Latitude, Paris.Longitude) > MoonCalc.RiseAltitude(moon.Rise.Value));
    }

    [Fact]
    public void Lune_LeverALHeureDeLaVille_PasDuPc()
    {
        var day = MoonCalc.Day(new DateTime(2025, 1, 13), Tokyo);
        Assert.NotNull(day.Rise);
        var s = new MoonSnapshot(Utc("2025-01-13T03:00:00Z"), 14.5, 1, "Pleine lune", true, 380000, Array.Empty<MoonUpcoming>(), day);
        var line = MoonModel.RiseSetLine(s, Tokyo);
        Assert.Contains(Tokyo.ToLocal(day.Rise!.Value).ToString("HH:mm"), line);
        if (TimeZoneInfo.Local.GetUtcOffset(s.Utc) != TimeSpan.FromHours(9)) Assert.Contains("UTC+9", line);
    }

    [Fact]
    public void Lune_Transition_SeulementPourUnGrandSaut_EtToujoursDansLeSensDesPhases()
    {
        Assert.False(MoonModel.NeedsTransition(10.0, 10.1));
        Assert.True(MoonModel.NeedsTransition(10.0, 12.0));
        Assert.True(MoonModel.NeedsTransition(29.4, 1.0));   // 1,1 jour à travers le passage du mois
        Assert.False(MoonModel.NeedsTransition(29.4, 0.05));
        var (from, to) = MoonModel.TransitionPath(28.0, 1.0);
        Assert.Equal(28.0, from);
        Assert.Equal(1.0 + MoonPhase.SynodicMonth, to, 6);
        Assert.Equal((3.0, 9.0), MoonModel.TransitionPath(3.0, 9.0));
    }

    [Fact]
    public void Lune_Textes_SelonLesInformationsChoisies()
    {
        var s = MoonModel.Compute(Utc("2026-12-13T12:00:00Z"), Paris);
        var all = MoonOptions.From(new ExtraWidgetSettings());
        Assert.Matches(@"^Éclairée à \d+ %  ·  âge \d+,\d jours$", MoonModel.DetailsLine(s, all));
        Assert.StartsWith("Éclairée à", MoonModel.DetailsLine(s, all with { Age = false }));
        Assert.StartsWith("âge", MoonModel.DetailsLine(s, all with { Illumination = false }));
        Assert.Null(MoonModel.DetailsLine(s, all with { Age = false, Illumination = false }));
        Assert.Equal(3, MoonModel.NextLines(s, all).Count);
        Assert.Matches(@"^Distance \d{3}\W?\d00 km$", MoonModel.DistanceLine(s));
        Assert.StartsWith("Lever ", MoonModel.RiseSetLine(s, Paris));
        Assert.Equal(MoonPhase.Name(s.Age), s.PhaseName);
    }

    [Fact]
    public void Lune_NeRecalculePasChaqueMinute()
    {
        RunOnSta(() =>
        {
            var widget = new MoonWidgetContent();
            widget.ShowAt(Utc("2026-12-13T12:00:00Z"));
            var first = widget.Snapshot;
            widget.ShowAt(Utc("2026-12-13T12:01:00Z"));
            widget.ShowAt(Utc("2026-12-13T12:09:00Z"));
            Assert.Same(first, widget.Snapshot);
            widget.ShowAt(Utc("2026-12-13T12:11:00Z"));
            Assert.NotSame(first, widget.Snapshot);
            // Changement de lieu : nouveau calcul.
            var before = widget.Snapshot;
            widget.SetPlace(Tokyo);
            Assert.NotSame(before, widget.Snapshot);
        });
    }

    // ---------- Réglages, catalogue, migration ----------

    [Fact]
    public void Reglages_Defauts_SontLAffichageDAvant_EtSontBornes()
    {
        var e = new ExtraWidgetSettings();
        Assert.True(e.MoonShowPhase && e.MoonShowIllumination && e.MoonShowAge && e.MoonHalo && e.MoonAnimate);
        Assert.False(e.MoonShowRiseSet || e.MoonShowDistance);
        Assert.Equal("three", e.MoonNext);
        Assert.Equal("photo", e.MoonStyle);
        Assert.Equal((136.0, 1.0, 1.0), (e.MoonSize, e.MoonHaloSize, e.MoonHaloOpacity));
        Assert.True(e.SunDayLength && e.SunNext && e.SunArc && e.SunAnimate);
        Assert.False(e.SunCivil || e.SunNautical || e.SunAstronomical || e.SunGolden || e.SunNoon || e.SunPcTime);
        Assert.Equal(("eu", "ring"), (e.AirScale, e.AirShape));
        Assert.True(e.AirPm25 && e.AirPm10 && e.AirNo2 && e.AirO3 && e.AirAnimate);
        Assert.False(e.AirSo2 || e.AirCo || e.AirPollen || e.AirUv || e.AirCurve);
        Assert.Equal(AirLevels.EuColors, e.AirColors());

        e.MoonSize = 5000; e.MoonHaloSize = -3; e.MoonHaloOpacity = double.NaN; e.MoonStyle = "x"; e.MoonNext = "?";
        Assert.Equal((260.0, 0.5, 1.0, "photo", "three"), (e.MoonSize, e.MoonHaloSize, e.MoonHaloOpacity, e.MoonStyle, e.MoonNext));
        e.AirScale = "zz"; e.AirShape = "zz"; e.AirCurveHours = 99; e.AirColor3 = "";
        Assert.Equal(("eu", "ring", 24, AirLevels.EuColors[2]), (e.AirScale, e.AirShape, e.AirCurveHours, e.AirColor3));
    }

    [Fact]
    public void Reglages_SurviventALaSerialisation_EtUneAncienneConfigurationSeRelitTelle()
    {
        var e = new ExtraWidgetSettings
        {
            MoonStyle = "realistic", MoonSize = 180, MoonShowRiseSet = true, MoonNext = "none", SunGolden = true, SunPcTime = true,
            AirScale = "us", AirShape = "bar", AirPollen = true, AirCurve = true, AirColor2 = "#FF123456"
        };
        var back = JsonSerializer.Deserialize<ExtraWidgetSettings>(JsonSerializer.Serialize(e))!;
        Assert.Equal(("realistic", 180.0, true, "none", true, true), (back.MoonStyle, back.MoonSize, back.MoonShowRiseSet, back.MoonNext, back.SunGolden, back.SunPcTime));
        Assert.Equal(("us", "bar", true, true, "#FF123456"), (back.AirScale, back.AirShape, back.AirPollen, back.AirCurve, back.AirColor2));

        var old = JsonSerializer.Deserialize<ExtraWidgetSettings>("""{"TempMax":90,"WeatherDays":4,"ClockStyle":"round"}""")!;
        Assert.Equal(90, old.TempMax);
        Assert.Equal(4, old.WeatherDays);
        Assert.Equal("photo", old.MoonStyle);
        Assert.Equal("ring", old.AirShape);
        Assert.True(old.SunDayLength);
    }

    [Fact]
    public void Catalogue_ProprietesDesTroisModules_ExposeesParLInspecteur_AvecLesDefautsDesReglages()
    {
        var defaults = new ExtraWidgetSettings();
        var moon = new[] { "moon.phase", "moon.illumination", "moon.age", "moon.next", "moon.riseSet", "moon.distance", "moon.style", "moon.size", "moon.halo", "moon.haloSize", "moon.haloOpacity", "moon.animate" };
        var sun = new[] { "sun.civil", "sun.nautical", "sun.astronomical", "sun.golden", "sun.noon", "sun.dayLength", "sun.next", "sun.pcTime", "sun.arc", "sun.animate" };
        var air = new[] { "air.scale", "air.shape", "air.pm25", "air.pm10", "air.no2", "air.o3", "air.so2", "air.co", "air.pollen", "air.uv", "air.curve", "air.curveHours",
            "air.color1", "air.color2", "air.color3", "air.color4", "air.color5", "air.color6", "air.animate" };
        foreach (var (id, keys) in new[] { ("moon", moon), ("sun", sun), ("airquality", air) })
        {
            var sources = new InspectorSources
            {
                Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = id, Extra = new ExtraWidgetSettings(),
                SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings()
            };
            var model = InspectorModel.ForModule(sources);
            foreach (var key in keys)
            {
                Assert.Equal(id, StyleCatalog.Get(key).Module);
                var line = model.Find(key);
                Assert.NotNull(line);
                Assert.False(line!.IsModified, key + " : le défaut du catalogue doit être celui du réglage");
            }
            // Un réglage modifié à travers l'inspecteur arrive bien dans les réglages.
            if (id == "moon") { model.Find("moon.size")!.Set(200.0); model.Find("moon.style")!.Set("drawing"); Assert.Equal((200.0, "drawing"), (sources.Extra!.MoonSize, sources.Extra.MoonStyle)); }
            if (id == "sun") { model.Find("sun.golden")!.Set(true); Assert.True(sources.Extra!.SunGolden); }
            if (id == "airquality") { model.Find("air.shape")!.Set("bar"); model.Find("air.color1")!.Set("#FF00FF00"); Assert.Equal(("bar", "#FF00FF00"), (sources.Extra!.AirShape, sources.Extra.AirColor1)); }
            // Chaque propriété de ces modules est dans une autre rubrique que Position, hormis celles-ci : jamais de doublon de clé.
            Assert.Equal(keys.Length, keys.Distinct().Count());
        }
        Assert.Equal((double)defaults.AirCurveHours, StyleCatalog.Get("air.curveHours").Default);
        Assert.Equal(defaults.MoonSize, StyleCatalog.Get("moon.size").Default);
        Assert.Equal(AirLevels.EuColors[5], StyleCatalog.Get("air.color6").Default);
    }

    // ---------- Qualité de l'air ----------

    [Theory]
    [InlineData("eu", 0, 1, "Bon")]
    [InlineData("eu", 19, 1, "Bon")]
    [InlineData("eu", 20, 2, "Correct")]
    [InlineData("eu", 59, 3, "Moyen")]
    [InlineData("eu", 79, 4, "Médiocre")]
    [InlineData("eu", 99, 5, "Très mauvais")]
    [InlineData("eu", 140, 6, "Extrêmement mauvais")]
    [InlineData("us", 50, 1, "Bon")]
    [InlineData("us", 51, 2, "Modéré")]
    [InlineData("us", 101, 3, "Mauvais pour les sensibles")]
    [InlineData("us", 160, 4, "Mauvais")]
    [InlineData("us", 250, 5, "Très mauvais")]
    [InlineData("us", 320, 6, "Dangereux")]
    public void Air_Niveaux_DesDeuxIndices(string scale, int value, int level, string label)
    {
        var info = AirLevels.Resolve(scale, value, null);
        Assert.Equal((level, label), (info.Level, info.Label));
        if (scale == "eu") Assert.Equal(WeatherService.AirLevel(value).Label, info.Label); // même échelle qu'avant
    }

    [Fact]
    public void Air_Couleurs_OfficiellesParEchelle_EtReglablesParNiveau()
    {
        Assert.Equal("#FF50F0E6", AirLevels.Resolve("eu", 5, AirLevels.EuColors).Color);
        Assert.Equal("#FF00E400", AirLevels.Resolve("us", 5, AirLevels.EuColors).Color); // réglages inchangés : couleurs officielles de l'échelle
        var custom = AirLevels.EuColors.ToArray();
        custom[1] = "#FF123456";
        Assert.Equal("#FF123456", AirLevels.Resolve("eu", 25, custom).Color);
        Assert.Equal("#FF123456", AirLevels.Resolve("us", 75, custom).Color); // couleur choisie : elle prime sur l'échelle
        Assert.Equal("#FFFF7E00", AirLevels.Resolve("us", 120, custom).Color);
        // Position sur la barre : milieu du niveau 1 à 1/12, fin de l'échelle à 1.
        Assert.Equal(1.0 / 12, AirLevels.BarPosition("eu", 10), 6);
        Assert.Equal(1.0, AirLevels.BarPosition("eu", 500), 6);
        Assert.True(AirLevels.BarPosition("us", 75) is > 1.0 / 6 and < 2.0 / 6);
    }

    private const string AirEurope = """
    {"utc_offset_seconds":3600,"timezone":"Europe/Paris",
     "current":{"time":"2026-12-13T14:00","interval":3600,"european_aqi":34,"us_aqi":62,"pm2_5":8.2,"pm10":14.9,"nitrogen_dioxide":11.0,"ozone":52.3,
       "sulphur_dioxide":3.1,"carbon_monoxide":240.0,"uv_index":0.6,
       "alder_pollen":2.0,"birch_pollen":15.0,"grass_pollen":null,"mugwort_pollen":0.0,"olive_pollen":null,"ragweed_pollen":1.0},
     "hourly":{"time":["2026-12-13T00:00","2026-12-13T06:00","2026-12-13T12:00","2026-12-13T14:00","2026-12-13T16:00","2026-12-13T23:00","2026-12-14T11:00","2026-12-14T23:00"],
       "european_aqi":[20,22,30,34,40,null,55,60],"us_aqi":[40,45,55,62,70,null,90,100]}}
    """;

    private const string AirElsewhere = """
    {"current":{"time":"2026-12-13T14:00","european_aqi":41,"us_aqi":58,"pm2_5":12.0,"pm10":20.0,"nitrogen_dioxide":null,"ozone":40.0,
       "sulphur_dioxide":5.0,"carbon_monoxide":300.0,"uv_index":7.2,
       "alder_pollen":null,"birch_pollen":null,"grass_pollen":null,"mugwort_pollen":null,"olive_pollen":null,"ragweed_pollen":null}}
    """;

    [Fact]
    public void Air_Analyse_AvecPollen_Europe_EtHeures()
    {
        var air = WeatherService.ParseAirQuality(AirEurope, "Paris", new DateTime(2026, 12, 13, 14, 1, 0))!;
        Assert.Equal((34, 62), (air.Aqi, air.UsAqi));
        Assert.Equal(8.2, air.Pm25!.Value, 3);
        Assert.Equal(3.1, air.So2!.Value, 3);
        Assert.Equal(240, air.Co!.Value, 3);
        Assert.Equal(0.6, air.Uv!.Value, 3);
        Assert.NotNull(air.Pollen);
        Assert.True(air.Pollen!.Available);
        Assert.Equal(18.0, air.Pollen.Total, 3);
        Assert.Equal(4, air.Pollen.Entries().Count()); // aulne, bouleau, armoise, ambroisie
        Assert.Equal(new DateTime(2026, 12, 13, 14, 0, 0), air.PlaceTime);
        Assert.Equal(8, air.Hours!.Count);
        Assert.Null(air.Hours[5].EuAqi);
        Assert.Equal(55, air.Hours[6].EuAqi);
        Assert.Equal(90, air.Hours[6].UsAqi);

        var all = new ExtraWidgetSettings { AirSo2 = true, AirCo = true, AirPollen = true, AirUv = true };
        var items = AirFormat.Items(air, AirOptions.From(all));
        Assert.Equal(new[] { "pm25", "pm10", "no2", "o3", "so2", "co", "pollen", "uv" }, items.Select(i => i.Key));
        var pollen = items.Single(i => i.Key == "pollen");
        Assert.True(pollen.Available);
        Assert.Equal("18", pollen.Value);
        Assert.Contains("Bouleau : 15 grains/m³", pollen.Detail);
        Assert.Equal("0,6", items.Single(i => i.Key == "uv").Value);
        Assert.Equal("240", items.Single(i => i.Key == "co").Value);
    }

    [Fact]
    public void Air_Analyse_SansPollen_HorsEurope_AfficheNonDisponible()
    {
        var air = WeatherService.ParseAirQuality(AirElsewhere, "Tokyo")!;
        Assert.Null(air.Pollen);
        Assert.Null(air.Hours);
        Assert.Null(air.No2);
        Assert.Equal(7.2, air.Uv!.Value, 3);
        var items = AirFormat.Items(air, AirOptions.From(new ExtraWidgetSettings { AirPollen = true, AirUv = true }));
        var pollen = items.Single(i => i.Key == "pollen");
        Assert.False(pollen.Available);
        Assert.Equal("--", pollen.Value);
        Assert.Equal("non disponible", pollen.Unit);
        Assert.Equal("--", items.Single(i => i.Key == "no2").Value);
        // Réponse sans aucun champ facultatif (ancien format) : toujours lisible.
        var minimal = WeatherService.ParseAirQuality("""{"current":{"european_aqi":34,"pm2_5":8.2}}""", "x")!;
        Assert.Null(minimal.UsAqi);
        Assert.Null(minimal.Pollen);
        Assert.Null(WeatherService.ParseAirQuality("""{"current":{"european_aqi":null,"us_aqi":null}}""", ""));
        Assert.Null(WeatherService.ParseAirQuality("""{"hourly":{}}""", ""));
        // Seul l'indice américain est donné.
        var us = WeatherService.ParseAirQuality("""{"current":{"us_aqi":77}}""", "x")!;
        Assert.Equal((0, 77), (us.Aqi, us.UsAqi));
    }

    [Fact]
    public void Air_Indice_SelonLEchelle_EtCourbeAutourDeLHeureEnCours()
    {
        var air = WeatherService.ParseAirQuality(AirEurope, "Paris")!;
        Assert.Equal(34, AirFormat.IndexOf(air, "eu"));
        Assert.Equal(62, AirFormat.IndexOf(air, "us"));
        var curve = AirFormat.Curve(air, "eu", 3);   // 11 h à 17 h : seulement 12 h, 14 h et 16 h
        Assert.Equal(new[] { 30, 34, 40 }, curve.Select(p => p.Value));
        var wide = AirFormat.Curve(air, "us", 24);  // les valeurs absentes sont ignorées
        Assert.Equal(6, wide.Count);  // 24 h de part et d'autre : la dernière heure (14 déc. 23 h) est hors fenêtre
        Assert.DoesNotContain(wide, p => p.Time == new DateTime(2026, 12, 13, 23, 0, 0));
        Assert.Equal(0.5, AirFormat.NowPosition(air, curve), 6);
        Assert.Empty(AirFormat.Curve(WeatherService.ParseAirQuality(AirElsewhere, "x")!, "eu", 12));
    }

    [Fact]
    public void Air_Url_DemandeToutesLesDonnees()
    {
        var url = WeatherService.AirQualityUrl(49.44, 1.1);
        Assert.StartsWith("https://air-quality-api.open-meteo.com/v1/air-quality?latitude=49.44&longitude=1.1&current=", url);
        foreach (var name in new[] { "european_aqi", "us_aqi", "pm2_5", "pm10", "nitrogen_dioxide", "ozone", "sulphur_dioxide", "carbon_monoxide", "uv_index",
                     "alder_pollen", "birch_pollen", "grass_pollen", "mugwort_pollen", "olive_pollen", "ragweed_pollen" })
            Assert.Contains(name, url);
        Assert.Contains("&hourly=european_aqi,us_aqi", url);
        Assert.Contains("past_days=1", url);
        Assert.Contains("timezone=auto", url);
    }

    // ---------- Rendu (thread STA) ----------

    private static BitmapSource Render(FrameworkElement element, double max = 2000)
    {
        element.Measure(new Size(max, max));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)element.DesiredSize.Width), Math.Max(1, (int)element.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static string Fingerprint(BitmapSource bitmap)
    {
        var data = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(data, bitmap.PixelWidth * 4, 0);
        return Convert.ToBase64String(data);
    }

    private static bool HasContent(BitmapSource bitmap)
    {
        var data = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(data, bitmap.PixelWidth * 4, 0);
        return data.Any(b => b != 0);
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
    public void Lune_Rendu_ChaqueStyle_ChaquePhase_Hemispheres_SansException()
    {
        RunOnSta(() =>
        {
            var seen = new Dictionary<string, HashSet<string>>();
            foreach (var style in new[] { "photo", "drawing", "realistic" })
                foreach (var age in new[] { 0.3, 3.7, 7.4, 11.0, 14.77, 18.5, 22.1, 25.9 })
                    foreach (var southern in new[] { false, true })
                    {
                        var view = new MoonView { Width = 150, Height = 150, StyleId = style, Age = age, Southern = southern };
                        var image = Render(view);
                        Assert.True(HasContent(image), $"{style} {age}");
                        if (!southern) seen.TryAdd(style, new()); // un jeu d'images par style
                        seen[style].Add(Fingerprint(image));
                    }
            foreach (var style in seen.Keys) Assert.True(seen[style].Count >= 6, $"{style} : les phases doivent se distinguer");
            // Les trois styles dessinent des disques différents.
            string Pleine(string s) => Fingerprint(Render(new MoonView { Width = 150, Height = 150, StyleId = s, Age = 14.77 }));
            Assert.Equal(3, new[] { Pleine("photo"), Pleine("drawing"), Pleine("realistic") }.Distinct().Count());
            // Halo : réglable (taille et intensité), coupé ou non.
            string Halo(bool on, double size, double opacity)
                => Fingerprint(Render(new MoonView { Width = 150, Height = 150, Age = 14.77, Halo = on, HaloSize = size, HaloOpacity = opacity }));
            Assert.NotEqual(Halo(true, 1, 1), Halo(false, 1, 1));
            Assert.NotEqual(Halo(true, 1, 1), Halo(true, 1, 0.3));
            Assert.NotEqual(Halo(true, 1, 1), Halo(true, 1.8, 1));
            Assert.Equal(Halo(false, 1, 1), Halo(true, 1, 0)); // intensité nulle = pas de halo
        });
    }

    [Fact]
    public void Lune_Module_Rendu_ToutesOptions_EtTailleDuDisque()
    {
        RunOnSta(() =>
        {
            foreach (var style in new[] { "photo", "drawing", "realistic" })
            {
                var settings = new ExtraWidgetSettings
                {
                    MoonStyle = style, MoonShowRiseSet = true, MoonShowDistance = true, MoonSize = 200, MoonHaloSize = 1.5
                };
                var widget = new MoonWidgetContent(settings);
                widget.SetPlace(Tokyo);
                widget.ShowAt(Utc("2026-12-13T12:00:00Z"));
                var image = Render(widget);
                Assert.True(HasContent(image));
                Assert.True(widget.Disc.Width >= 300 - 1e-6); // disque de 200 px, halo étendu de 1,5
                var texts = Descendants<TextBlock>(widget).ToList();
                Assert.Contains(texts, t => TextPart.GetKey(t) == "riseset" && t.Visibility == Visibility.Visible && t.Text.StartsWith("Lever "));
                Assert.Contains(texts, t => TextPart.GetKey(t) == "distance" && t.Visibility == Visibility.Visible);
                var keys = Movable.FindAll(widget).Select(Movable.GetKey).ToList();
                foreach (var key in new[] { "moon", "phase", "illum", "next", "riseset", "distance" }) Assert.Contains(key, keys);
            }
            // Réglages d'origine : disque de 136, mêmes textes qu'avant.
            var original = new MoonWidgetContent();
            original.ShowAt(Utc("2026-12-13T12:00:00Z"));
            Render(original);
            Assert.Equal(136, original.Disc.Width);
            Assert.Equal(340, original.Width);
            var shown = Descendants<TextBlock>(original).Where(t => t.Visibility == Visibility.Visible).Select(TextPart.GetKey).ToList();
            Assert.Contains("phase", shown);
            Assert.Contains("details", shown);
            Assert.Contains("next", shown);
            Assert.DoesNotContain("riseset", shown);
            Assert.DoesNotContain("distance", shown);
            // Informations décochées.
            original.Apply(new ExtraWidgetSettings { MoonShowPhase = false, MoonShowAge = false, MoonShowIllumination = false, MoonNext = "none" });
            Render(original);
            var after = Descendants<TextBlock>(original).Where(t => t.Visibility == Visibility.Visible).Select(TextPart.GetKey).ToList();
            Assert.DoesNotContain("phase", after);
            Assert.DoesNotContain("details", after);
            Assert.DoesNotContain("next", after);
        });
    }

    [Fact]
    public void Lune_Transition_Animee_SeulementQuandLAnimationEstPermise()
    {
        RunOnSta(() =>
        {
            var window = new Window { Width = 400, Height = 300, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000 };
            var view = new MoonView { Width = 150, Height = 150, Age = 5 };
            window.Content = view;
            window.Show();
            try
            {
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
                view.ShowAge(5.1);                      // petit écart : posé tout de suite
                Assert.False(view.IsTransitioning);
                Assert.Equal(5.1, view.Age, 6);
                view.ShowAge(20);                       // grand écart : transition
                Assert.True(view.IsTransitioning);
                view.Animated = false;
                view.ShowAge(3);                        // animation coupée : posé tout de suite
                Assert.False(view.IsTransitioning);
                Assert.Equal(3, view.Age, 6);
                view.Animated = true;
                view.AnimationScale = 0;                // animations du thème coupées
                view.ShowAge(25);
                Assert.False(view.IsTransitioning);
                Assert.Equal(25, view.Age, 6);
            }
            finally
            {
                window.Content = null;
                window.Close();
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
            }
        });
    }

    [Fact]
    public void Soleil_Module_Rendu_ToutesOptions_ToutesVilles_SansException()
    {
        RunOnSta(() =>
        {
            var all = new ExtraWidgetSettings { SunCivil = true, SunNautical = true, SunAstronomical = true, SunGolden = true, SunNoon = true, SunPcTime = true };
            foreach (var place in new[] { Paris, Tokyo, Tromso, PcLocation.Current(), new AstroPlace(-33.9, 151.2, "Sydney, Australie", 39600, "Australia/Sydney") })
                foreach (var utc in new[] { "2026-12-13T03:00:00Z", "2026-12-13T12:00:00Z", "2026-06-21T22:30:00Z" })
                    foreach (var settings in new[] { new ExtraWidgetSettings(), all })
                    {
                        var widget = new SunWidgetContent(settings);
                        widget.SetPlace(place);
                        widget.ShowAt(Utc(utc));
                        var image = Render(widget);
                        Assert.True(HasContent(image));
                        Assert.NotNull(widget.Today);
                    }
        });
    }

    [Fact]
    public void Soleil_Module_HeuresDeLaVille_EtOptionHeureDuPc()
    {
        RunOnSta(() =>
        {
            var utc = Utc("2024-06-20T23:00:00Z"); // 08 h 00 à Tokyo le 21 juin
            var widget = new SunWidgetContent(new ExtraWidgetSettings { SunNoon = true, SunCivil = true, SunGolden = true });
            widget.SetPlace(Tokyo);
            widget.ShowAt(utc);
            Render(widget);
            string Text(string key) => Descendants<TextBlock>(widget).First(t => TextPart.GetKey(t) == key && t.Visibility == Visibility.Visible).Text;
            var times = Descendants<TextBlock>(widget).Where(t => TextPart.GetKey(t) == "times").Select(t => t.Text).ToList();
            Assert.Equal(2, times.Count);
            Assert.Matches("^04:2[0-9]$", times[0]);   // lever à Tokyo
            Assert.Matches("^19:0[0-9]$|^18:5[0-9]$", times[1]);   // coucher à Tokyo
            Assert.Equal(SunModel.NoonLine(widget.Today!, Tokyo, false), Text("noon"));
            Assert.StartsWith("Crépuscule civil : 03:", Text("twilight"));
            Assert.Contains("Heure dorée", Text("golden"));
            var pcOffset = TimeZoneInfo.Local.GetUtcOffset(utc).TotalSeconds;
            if (pcOffset != 32400) Assert.Equal("Heures de la ville (UTC+9)", Text("zone"));

            widget.Apply(new ExtraWidgetSettings { SunPcTime = true });
            Render(widget);
            var pcTimes = Descendants<TextBlock>(widget).Where(t => TextPart.GetKey(t) == "times").Select(t => t.Text).ToList();
            Assert.Equal(SunModel.Time(widget.Today!.Sunrise, Tokyo, true), pcTimes[0]);
            if (pcOffset != 32400) Assert.NotEqual(times[0], pcTimes[0]);
            Assert.DoesNotContain(Descendants<TextBlock>(widget), t => TextPart.GetKey(t) == "noon" && t.Visibility == Visibility.Visible);
        });
    }

    [Fact]
    public void Soleil_Module_SansVille_AttendLaLocalisation_EtLaMessageDErreurS_Affiche()
    {
        RunOnSta(() =>
        {
            var widget = new SunWidgetContent();
            widget.Update(null, "Ville « Xyz » introuvable.");
            Render(widget);
            Assert.Contains(Descendants<TextBlock>(widget), t => t.Text == "Ville « Xyz » introuvable." && t.Visibility == Visibility.Visible);
            widget.SetPlace(PcLocation.Current());
            widget.ShowAt(Utc("2026-12-13T12:00:00Z"));
            Render(widget);
            Assert.Contains(Descendants<TextBlock>(widget), t => TextPart.GetKey(t) == "zone" && t.Text.StartsWith("Position estimée") && t.Visibility == Visibility.Visible);
            Assert.DoesNotContain(Descendants<TextBlock>(widget), t => t.Text == "Ville « Xyz » introuvable." && t.Visibility == Visibility.Visible);
        });
    }

    [Fact]
    public void Soleil_Arc_Rendu_JourEtNuit_AnimeEtImmobile()
    {
        RunOnSta(() =>
        {
            var arc = new SunArc { Width = 292, Height = 104 };
            var frames = new HashSet<string>();
            foreach (var progress in new[] { -0.2, 0.0, 0.3, 0.5, 0.97, 1.0, 1.3 })
            {
                arc.Progress = progress;
                Assert.True(HasContent(Render(arc)));
            }
            arc.Progress = 0.5;
            arc.Motion = true;
            foreach (var phase in new[] { 0.0, 0.2, 0.45, 0.8 }) { arc.Phase = phase; frames.Add(Fingerprint(Render(arc))); }
            Assert.True(frames.Count > 1, "le soleil rayonne");
            arc.Motion = false;
            arc.Phase = 0.6;
            arc.Progress = 0.5;
            var rest = Fingerprint(Render(arc));
            arc.Phase = 0.1;
            Assert.Equal(rest, Fingerprint(Render(arc))); // immobile : la phase n'agit plus
        });
    }

    [Fact]
    public void Soleil_Arc_OptionEtThemeCoupentLAnimation()
    {
        RunOnSta(() =>
        {
            var window = new Window { Width = 400, Height = 300, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000 };
            var arc = new SunArc { Width = 292, Height = 104 };
            window.Content = arc;
            window.Show();
            try
            {
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
                Assert.True(arc.Motion);
                arc.Animated = false;
                Assert.False(arc.Motion);
                Assert.Equal(0, arc.Phase);
                arc.Animated = true;
                Assert.True(arc.Motion);
                arc.AnimationScale = 0;
                Assert.False(arc.Motion);
                arc.AnimationScale = 1;
                arc.Visibility = Visibility.Collapsed;
                Assert.False(arc.Motion);
            }
            finally
            {
                window.Content = null;
                window.Close();
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
            }
        });
    }

    [Fact]
    public void Air_Module_Rendu_ChaqueForme_ChaqueIndice_AvecEtSansPollen()
    {
        RunOnSta(() =>
        {
            var europe = WeatherService.ParseAirQuality(AirEurope, "Paris, France", new DateTime(2026, 12, 13, 14, 1, 0))!;
            var elsewhere = WeatherService.ParseAirQuality(AirElsewhere, "Tokyo, Japon", new DateTime(2026, 12, 13, 14, 1, 0))!;
            var seen = new HashSet<string>();
            foreach (var shape in new[] { "ring", "bar", "number" })
                foreach (var scale in new[] { "eu", "us" })
                    foreach (var air in new[] { europe, elsewhere })
                    {
                        var settings = new ExtraWidgetSettings
                        {
                            AirShape = shape, AirScale = scale, AirSo2 = true, AirCo = true, AirPollen = true, AirUv = true, AirCurve = true
                        };
                        var widget = new AirQualityWidgetContent(settings);
                        widget.Update(air, null);
                        var image = Render(widget);
                        Assert.True(HasContent(image), $"{shape} {scale}");
                        seen.Add(Fingerprint(image));
                        var texts = Descendants<TextBlock>(widget).ToList();
                        Assert.Equal(8, texts.Count(t => TextPart.GetKey(t) == "pollutant" && t.FontWeight == FontWeights.SemiBold));
                        Assert.Contains(texts, t => TextPart.GetKey(t) == "pollutant" && t.Text == "Pollen");
                        if (ReferenceEquals(air, elsewhere)) Assert.Contains(texts, t => t.Text == "non disponible");
                        else Assert.DoesNotContain(texts, t => t.Text == "non disponible");
                        Assert.Equal(scale == "us" ? "Indice américain (0 = bon)" : "Indice européen (0 = excellent)", texts.First(t => TextPart.GetKey(t) == "scale").Text);
                        Assert.Equal(shape == "bar" ? Visibility.Visible : Visibility.Collapsed, widget.Bar.Visibility);
                        Assert.Equal(shape == "number" ? Visibility.Collapsed : Visibility.Visible, widget.Ring.Visibility);
                        // Courbe seulement avec des heures dans la réponse : 12 h de part et d'autre de 14 h, sans l'heure vide (23 h).
                        Assert.Equal(ReferenceEquals(air, europe) ? 4 : 0, widget.Curve.Count);
                    }
            Assert.True(seen.Count >= 10, "les formes et les indices se distinguent");
        });
    }

    [Fact]
    public void Air_Module_Defauts_QuatrePolluantsEtAnneau_ComportementDAvant()
    {
        RunOnSta(() =>
        {
            var widget = new AirQualityWidgetContent();
            Render(widget); // « Recherche… »
            widget.Update(WeatherService.ParseAirQuality(AirEurope, "Paris, France")!, null);
            Render(widget);
            var texts = Descendants<TextBlock>(widget).Where(t => t.Visibility == Visibility.Visible).ToList();
            Assert.Equal(new[] { "PM2.5", "PM10", "NO₂", "O₃" },
                texts.Where(t => TextPart.GetKey(t) == "pollutant" && t.FontWeight == FontWeights.SemiBold).Select(t => t.Text));
            Assert.Contains(texts, t => TextPart.GetKey(t) == "aqi" && t.Text == "34");
            Assert.Contains(texts, t => TextPart.GetKey(t) == "level" && t.Text == "Correct");
            Assert.Equal(Visibility.Visible, widget.Ring.Visibility);
            Assert.Equal(Visibility.Collapsed, widget.Bar.Visibility);
            Assert.Equal(0, widget.Curve.Count);
            Assert.Equal(270, widget.Width);
            var keys = Movable.FindAll(widget).Select(Movable.GetKey).ToList();
            foreach (var key in new[] { "title", "indicator", "level", "scale", "pollutants" }) Assert.Contains(key, keys);

            // Pas de nouvelle lecture : le message d'erreur s'affiche.
            widget.Update(null, "Météo indisponible (pas de connexion ?).");
            Render(widget);
            Assert.Contains(Descendants<TextBlock>(widget), t => t.Text.StartsWith("Météo indisponible") && t.Visibility == Visibility.Visible);

            // Indice américain absent de la réponse : « -- » plutôt qu'un chiffre inventé.
            widget.Apply(new ExtraWidgetSettings { AirScale = "us" });
            widget.Update(WeatherService.ParseAirQuality("""{"current":{"european_aqi":34}}""", "x")!, null);
            Render(widget);
            Assert.Contains(Descendants<TextBlock>(widget), t => TextPart.GetKey(t) == "aqi" && t.Text == "--");
        });
    }

    [Fact]
    public void Air_Indicateur_AnneauEtBarre_AnimesEtImmobiles()
    {
        RunOnSta(() =>
        {
            var colors = AirLevels.EuColors.Select(c => ThemeService.Parse(c, Colors.Gray)).ToList();
            foreach (var bar in new[] { false, true })
            {
                var indicator = new AirIndicator { Width = bar ? 240 : 78, Height = bar ? 16 : 78 };
                indicator.Show(bar, colors, 3, 0.4);
                var rest = Fingerprint(Render(indicator));
                Assert.True(HasContent(Render(indicator)));
                indicator.Motion = true;
                var frames = new HashSet<string>();
                foreach (var phase in new[] { 0.0, 0.25, 0.5, 0.75 }) { indicator.Phase = phase; frames.Add(Fingerprint(Render(indicator))); }
                Assert.True(frames.Count > 1, bar ? "reflet de la barre" : "reflet de l'anneau");
                indicator.Motion = false;
                indicator.Phase = 0.5;
                Assert.Equal(rest, Fingerprint(Render(indicator))); // immobile : dessin d'origine
                // Remplissage partiel pendant l'animation d'apparition.
                indicator.Reveal = 0.3;
                Assert.NotEqual(rest, Fingerprint(Render(indicator)));
                indicator.Reveal = 1;
                // Un autre niveau se dessine autrement.
                indicator.Show(bar, colors, 5, 0.8);
                Assert.NotEqual(rest, Fingerprint(Render(indicator)));
            }
            var curve = new AirCurve { Width = 240, Height = 44 };
            curve.Show(new[] { new AirPoint(DateTime.Today, 20), new AirPoint(DateTime.Today.AddHours(1), 45), new AirPoint(DateTime.Today.AddHours(2), 30) }, 0.5, Colors.Orange);
            Assert.True(HasContent(Render(curve)));
            Assert.Equal(3, curve.Count);
        });
    }

    [Fact]
    public void Air_Indicateur_OptionEtThemeCoupentLAnimation()
    {
        RunOnSta(() =>
        {
            var window = new Window { Width = 400, Height = 300, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000 };
            var indicator = new AirIndicator { Width = 78, Height = 78 };
            window.Content = indicator;
            window.Show();
            try
            {
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
                Assert.True(indicator.Motion, "reflet lancé une fois l'anneau affiché");
                indicator.Animated = false;
                Assert.False(indicator.Motion);
                indicator.Animated = true;
                Assert.True(indicator.Motion);
                indicator.AnimationScale = 0;
                Assert.False(indicator.Motion);
                indicator.AnimationScale = 1.5;
                Assert.True(indicator.Motion);
                indicator.Visibility = Visibility.Collapsed;
                Assert.False(indicator.Motion);
            }
            finally
            {
                window.Content = null;
                window.Close();
                window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
            }
        });
    }

    [Fact]
    public void TextPart_NouvellesCles_SontDeclareesPourLesTroisModules()
    {
        var moon = TextPart.ByModule["moon"].Select(p => p.Key).ToList();
        foreach (var key in new[] { "title", "phase", "details", "next", "riseset", "distance" }) Assert.Contains(key, moon);
        var sun = TextPart.ByModule["sun"].Select(p => p.Key).ToList();
        foreach (var key in new[] { "title", "times", "details", "noon", "twilight", "golden", "zone" }) Assert.Contains(key, sun);
        var air = TextPart.ByModule["airquality"].Select(p => p.Key).ToList();
        foreach (var key in new[] { "title", "aqi", "level", "scale", "pollutant", "curve", "badge" }) Assert.Contains(key, air);
    }
}
