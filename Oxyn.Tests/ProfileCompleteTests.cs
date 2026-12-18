using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Oxyn.Deck;
using Oxyn.Models;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Profils complets : aller-retour sur tout le périmètre apparence et disposition, aucun secret, application partielle, anciens profils, imports corrompus.</summary>
public sealed class ProfileCompleteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "OxynProfileComplete-" + Guid.NewGuid().ToString("N"));

    public ProfileCompleteTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* dossier temporaire */ }
    }

    private string Dir(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    // ---------- Configurations ----------

    private static AppConfig NewConfig()
    {
        var config = new AppConfig();
        config.Deck.Migrate();
        return config;
    }

    /// <summary>Une configuration où chaque réglage d'apparence et de disposition a une valeur différente de celle par défaut.</summary>
    private static AppConfig RichConfig()
    {
        var c = NewConfig();
        c.Theme.GaugeStartColor = "#FF112233";
        c.Theme.CornerRadius = 7;
        c.Theme.TextFont = "Consolas";
        c.Style.Set("card.opacity", 0.5);

        c.Modules["cpu"] = new ModuleAppearance { Width = 333, Height = 111, AutoSize = false };
        c.Modules["cpu"].Style.Set("card.color", "#FF445566");
        c.Modules["cpu"].SetElementValue("ring", "gauge.thickness", 1.5);
        c.Modules["searchbar"] = new ModuleAppearance();
        c.Modules["searchbar"].Style.Set("search.color", "#FF102030");
        c.Deck.Modules["gpu"] = new ModuleAppearance { Width = 222, FollowDesktop = false };
        c.Deck.Modules["gpu"].Style.Set("card.cornerRadius", 3.0);

        var x = c.WidgetExtras;
        foreach (var bool_ in typeof(ExtraWidgetSettings).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() is null))
            bool_.SetValue(x, !(bool)bool_.GetValue(x)!);
        x.TileClockColor = "#FF010203";
        x.ClockStyle = ClockStyles.Round;
        x.ClockDateFormat = ClockFormat.DateFormats.Last().Id;
        x.ClockTimeZone = "Tokyo Standard Time";
        x.ClockLabel = "Tokyo";
        x.CalendarFirstDay = AgendaFirstDay.Sunday;
        x.CalendarUpcoming = 6;
        x.WeatherDays = 3;
        x.WeatherHours = 8;
        x.WeatherTemperatureUnit = WeatherUnits.Fahrenheit;
        x.WeatherWindUnit = WeatherUnits.Mph;
        x.MoonStyle = MoonStyles.Drawing;
        x.MoonSize = 180;
        x.MoonNext = MoonNextModes.None;
        x.AirScale = AirScales.Us;
        x.AirShape = AirShapes.Bar;
        x.AirColor3 = "#FF123456";
        x.AirCurveHours = 12;
        x.CpuCurveColor = "#FF0A0B0C";
        x.TemperatureSeries = new() { new TemperatureSeries { Source = SensorCatalog.GpuTemp, Label = "Carte", Color = "#FFABCDEF" } };
        x.TempLineThickness = 3.5;
        x.TempMin = 30;
        x.TempMax = 90;
        x.PingIntervalSeconds = 30;
        x.PingHost = "10.1.1.1";   // propre à ce PC : exclu

        c.SensorBars.Style = "Gradient";
        c.SensorBars.Orientation = "Vertical";
        c.SensorBars.Items = new() { new SensorBarItem { SensorId = SensorCatalog.RamLoad, Label = "Mémoire", Max = 80, Color = "#FF00FF00" } };
        c.SensorBars.Glow = false;
        c.SensorBars.AlertPercent = 70;

        c.SearchBar.BarWidth = 640;
        c.SearchBar.BarHeight = 50;
        c.SearchBar.BarOpacity = 0.5;
        c.SearchBar.BorderOpacity = 0.7;
        c.SearchBar.PopupOpacity = 0.6;
        c.SearchBar.Engine = "bing";   // préférence : exclue

        c.Alerts.CpuEnabled = true;
        c.Alerts.CpuTemperature = 91;
        c.Alerts.GpuEnabled = true;
        c.Alerts.MouseEnabled = false;
        c.Alerts.ClaudeWeekEnabled = true;
        c.Alerts.ClaudeWeekPercent = 75;
        c.Alerts.AgendaEnabled = false;
        c.Alerts.SoundEnabled = false;
        c.Alerts.DurationSeconds = 12;
        c.Alerts.Look.Style.Set("alert.position", "TopLeft");
        c.Alerts.Look.Style.Set("alert.cornerRadius", 5.0);

        c.DockPanelOpacity = 0.4;
        c.DockBorderOpacity = 0.6;
        c.DockOrientation = "Vertical";
        c.DockAnimationDirection = "Left";
        c.DockIconSize = 64;
        c.DockIconSpacing = 12;
        c.DockLook.Style.Set("dock.cornerRadius", 9.0);

        c.Console.ThemeId = Oxyn.ConsoleMode.ConsoleThemes.All[3].Id;
        c.Console.Covers3D = false;
        c.Console.ShowFps = true;
        c.Console.UiSounds = false;
        c.Console.IntroEnabled = false;
        c.Console.Colors.Set("console.accent", "#FFAA2200");

        c.Deck.PageTransition = DeckPageTransition.Zoom;
        c.Deck.PageTransitionDuration = 500;
        c.Deck.PageTransitionEasing = DeckTransitionEasing.Linear;
        c.Deck.Look.Style.Set("deck.page.color", "#FF0A0A0A");
        var first = c.Deck.Pages[0];
        first.Name = "Accueil";
        first.Elements.Add(new DeckElement { Id = "cpu", X = 40, Y = 60, Width = 310, Height = 170, Scale = 1.25 });
        first.AppsColumns = 5;
        first.TileStyle = DeckTileStyle.Flat;
        first.TileSize = 140;
        first.TileIconScale = 0.8;
        first.AppsOpacity = 0.7;
        first.BackgroundColor = "#FF223344";
        first.BackgroundDim = 0.5;
        first.ClockOpacity = 0.3;
        first.AppsBackgroundEnabled = true;
        first.AppsBackgroundColor = "#FF334455";
        first.AppsBackgroundOpacity = 0.4;
        first.AppsWells = false;
        first.Apps.Add(new ShortcutItem { Name = "Secret", Path = @"C:\Users\moi\prive.exe" });
        var second = new DeckPage { Name = "Jeux", AppsColumns = 3, OwnLook = true, TileStyle = DeckTileStyle.Glass, BackgroundColor = "#FF445566" };
        second.Elements.Add(new DeckElement { Id = "gpu", X = 10, Y = 20, Width = 200, Height = 100, Visible = false });
        second.Apps.Add(new ShortcutItem { Name = "Jeu", Path = @"C:\Jeux\jeu.exe" });
        c.Deck.Pages.Add(second);

        c.Layout.Add(new WidgetPosition { Id = "cpu", X = 123, Y = 45, Visible = true });
        return c;
    }

    private static JsonNode? Node<T>(T value) => JsonSerializer.SerializeToNode(value);

    /// <summary>Le périmètre apparence et disposition d'une configuration, sans aucune donnée ni compte.</summary>
    private static JsonObject Covered(AppConfig c)
    {
        var o = new JsonObject();
        o["Style"] = Node(c.Style);
        o["Modules"] = Node(c.Modules);
        var extras = Node(c.WidgetExtras)!.AsObject();
        extras.Remove("PingHost");
        extras.Remove("ClockVersion");
        o["WidgetExtras"] = extras;
        o["SensorBars"] = Node(c.SensorBars);
        o["Search"] = new JsonObject
        {
            ["BarOpacity"] = c.SearchBar.BarOpacity, ["BorderOpacity"] = c.SearchBar.BorderOpacity,
            ["BarWidth"] = c.SearchBar.BarWidth, ["BarHeight"] = c.SearchBar.BarHeight, ["PopupOpacity"] = c.SearchBar.PopupOpacity
        };
        o["Alerts"] = Node(c.Alerts);
        o["Dock"] = new JsonObject
        {
            ["PanelOpacity"] = c.DockPanelOpacity, ["BorderOpacity"] = c.DockBorderOpacity, ["Orientation"] = c.DockOrientation,
            ["Animation"] = c.DockAnimationDirection, ["IconSize"] = c.DockIconSize, ["IconSpacing"] = c.DockIconSpacing,
            ["Look"] = Node(c.DockLook)
        };
        var pages = Node(c.Deck.Pages)!.AsArray();
        foreach (var page in pages.OfType<JsonObject>())
        {
            page.Remove("Apps");      // tuiles : données de l'utilisateur
            page.Remove("JoyCon");    // touches : réglages de la manette
            page.Remove("Id");        // la page existante garde son identifiant
        }
        o["Deck"] = new JsonObject
        {
            ["Modules"] = Node(c.Deck.Modules), ["Look"] = Node(c.Deck.Look), ["Pages"] = pages,
            ["PageTransition"] = c.Deck.PageTransition.ToString(), ["Duration"] = c.Deck.PageTransitionDuration,
            ["Easing"] = c.Deck.PageTransitionEasing.ToString()
        };
        o["Console"] = new JsonObject
        {
            ["ThemeId"] = c.Console.ThemeId, ["Covers3D"] = c.Console.Covers3D, ["ShowFps"] = c.Console.ShowFps,
            ["UiSounds"] = c.Console.UiSounds, ["IntroEnabled"] = c.Console.IntroEnabled, ["Colors"] = Node(c.Console.Colors)
        };
        return o;
    }

    private static string Json(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    private static void AssertSameCovered(AppConfig expected, AppConfig actual)
    {
        var e = Covered(expected);
        var a = Covered(actual);
        foreach (var (key, value) in e)
            Assert.True(Json(value!) == Json(a[key]!), $"Écart sur « {key} » :\nattendu {Json(value!)}\nobtenu {Json(a[key]!)}");
    }

    // ---------- Aller-retour ----------

    [Fact]
    public void RoundTrip_RichConfigurationComesBackIdentical_ThroughDiskAndDefaultConfiguration()
    {
        var rich = RichConfig();
        var hostA = new FakeProfileHost();
        CopyAll(rich, hostA.Config);
        var serviceA = new ProfileService(hostA, Dir("a"));
        serviceA.SaveCurrent("Complet");

        var hostB = new FakeProfileHost();   // configuration par défaut
        hostB.Config.Deck.Migrate();
        hostB.Config.WidgetExtras.PingHost = "192.168.0.9";
        hostB.Config.Weather.City = "Brest";
        var serviceB = new ProfileService(hostB, Dir("a"));   // même dossier de données : relecture sur disque
        serviceB.Apply("Complet", includeLayout: true);

        AssertSameCovered(rich, hostB.Config);
        Assert.Equal("cpu", Assert.Single(hostB.Config.Layout).Id);

        // Ce qui est propre au PC reste en place.
        Assert.Equal("192.168.0.9", hostB.Config.WidgetExtras.PingHost);
        Assert.Equal("Brest", hostB.Config.Weather.City);
        Assert.Equal("google", hostB.Config.SearchBar.Engine);
    }

    [Fact]
    public void RoundTrip_SurvivesExportAndImport()
    {
        var host = new FakeProfileHost();
        CopyAll(RichConfig(), host.Config);
        var service = new ProfileService(host, Dir("a"));
        service.SaveCurrent("P");
        var file = Path.Combine(Dir("a"), "p" + ProfileService.PackageExtension);
        service.Export("P", file);

        var other = new FakeProfileHost();
        other.Config.Deck.Migrate();
        var importer = new ProfileService(other, Dir("b"));
        var name = importer.Import(file);
        importer.Apply(name, includeLayout: false);

        AssertSameCovered(host.Config, other.Config);
        Assert.Empty(other.Config.Layout);
    }

    /// <summary>Recopie par JSON de ce qui compte pour le test (le faux hôte a son propre AppConfig).</summary>
    private static void CopyAll(AppConfig source, AppConfig target)
    {
        target.Style.CopyFrom(source.Style);
        SettingsCopier.CopyInto(source.WidgetExtras, target.WidgetExtras);
        SettingsCopier.CopyInto(source.SensorBars, target.SensorBars);
        target.Modules.Clear();
        foreach (var (id, m) in source.Modules) target.Modules[id] = SettingsCopier.Clone(m);
        var s = source.SearchBar;
        (target.SearchBar.BarWidth, target.SearchBar.BarHeight, target.SearchBar.BarOpacity, target.SearchBar.BorderOpacity, target.SearchBar.PopupOpacity, target.SearchBar.Engine)
            = (s.BarWidth, s.BarHeight, s.BarOpacity, s.BorderOpacity, s.PopupOpacity, s.Engine);
        target.Alerts = SettingsCopier.Clone(source.Alerts);
        (target.DockPanelOpacity, target.DockBorderOpacity, target.DockOrientation, target.DockAnimationDirection, target.DockIconSize, target.DockIconSpacing)
            = (source.DockPanelOpacity, source.DockBorderOpacity, source.DockOrientation, source.DockAnimationDirection, source.DockIconSize, source.DockIconSpacing);
        target.DockLook = SettingsCopier.Clone(source.DockLook);
        target.Console = SettingsCopier.Clone(source.Console);
        target.Deck = SettingsCopier.Clone(source.Deck);
        target.Layout.AddRange(SettingsCopier.Clone(source.Layout));
    }

    // ---------- Aucun secret ----------

    [Fact]
    public void NoSecretOrPersonalDataInStoredOrExportedProfile()
    {
        var host = new FakeProfileHost();
        CopyAll(RichConfig(), host.Config);
        var c = host.Config;
        c.Obs.Password = "mdp-obs-secret";
        c.Obs.Host = "obs.exemple.test";
        c.Twitch.AccessToken = "jeton-twitch-acces";
        c.Twitch.RefreshToken = "jeton-twitch-refresh";
        c.Twitch.Login = "streameur-prive";
        c.Voicemod.CustomKey = "cle-voicemod";
        c.Console.SteamGridDbKey = "cle-steamgrid";
        c.Console.CheatSlipsToken = "jeton-cheatslips";
        c.Console.TvRemoteHost = "192.168.77.77";
        c.Console.TvRemoteCertificate = "certificat-tv";
        c.Console.EmergencyHotkey = "Ctrl+Shift+F9";
        c.Weather.City = "Quimperlé";
        c.Weather.Latitude = 47.8643;
        c.Power.PricePerKwh = 0.7771;
        c.WidgetExtras.PingHost = "10.1.1.1";
        c.SearchBar.Engine = "moteur-prive";

        var dir = Dir("a");
        var service = new ProfileService(host, dir);
        service.SaveCurrent("P");
        var package = Path.Combine(dir, "p" + ProfileService.PackageExtension);
        service.Export("P", package);

        string packaged;
        using (var zip = ZipFile.OpenRead(package))
        using (var reader = new StreamReader(zip.GetEntry("profile.json")!.Open(), Encoding.UTF8))
            packaged = reader.ReadToEnd();
        var stored = File.ReadAllText(Path.Combine(dir, "Profiles", "P.json"));

        foreach (var text in new[] { stored, packaged })
            foreach (var secret in new[]
            {
                "mdp-obs-secret", "obs.exemple.test", "jeton-twitch", "streameur-prive", "cle-voicemod", "cle-steamgrid", "jeton-cheatslips",
                "192.168.77.77", "certificat-tv", "Ctrl+Shift+F9", "Quimperl", "47.8643", "0.7771", "10.1.1.1", "moteur-prive",
                "Secret", "prive.exe", "jeu.exe", "Protected", "Password", "Token"
            })
                Assert.DoesNotContain(secret, text);
    }

    // ---------- Application partielle ----------

    [Fact]
    public void PartialApply_OnlyTouchesTheChosenParts()
    {
        var rich = RichConfig();
        var profile = Profile.Capture(rich);

        AppConfig Target() => NewConfig();

        // Widgets seuls : le thème et les modules changent, pas la Switch, la console ni les alertes.
        var a = Target();
        profile.ApplyTo(a, includeLayout: false, ProfileParts.Widgets);
        Assert.Equal("#FF112233", a.Theme.GaugeStartColor);
        Assert.True(a.WidgetExtras.ClockHour12);
        Assert.Equal("Gradient", a.SensorBars.Style);
        Assert.Equal(Oxyn.ConsoleMode.ConsoleThemes.Default.Id, a.Console.ThemeId);
        Assert.False(a.Alerts.CpuEnabled);
        Assert.Equal(DeckPageTransition.SlideFade, a.Deck.PageTransition);
        Assert.Equal(420, a.SearchBar.BarWidth);
        Assert.Empty(a.Layout);

        // Switch seule.
        var b = Target();
        profile.ApplyTo(b, includeLayout: true, ProfileParts.Switch);
        Assert.Equal(DeckPageTransition.Zoom, b.Deck.PageTransition);
        Assert.Equal(2, b.Deck.Pages.Count);
        Assert.Equal("Jeux", b.Deck.Pages[1].Name);
        Assert.Empty(b.Deck.Pages[1].Apps);                          // jamais de tuiles
        Assert.Equal("#FF0A0A0A", b.Deck.Look.Style.GetString("deck.page.color"));
        Assert.NotEqual("#FF112233", b.Theme.GaugeStartColor);
        Assert.Empty(b.Layout);                                      // la disposition ne suit que les widgets du bureau
        Assert.Empty(b.Modules);

        // Console seule.
        var c = Target();
        profile.ApplyTo(c, includeLayout: false, ProfileParts.Console);
        Assert.Equal(rich.Console.ThemeId, c.Console.ThemeId);
        Assert.False(c.Console.Covers3D);
        Assert.Equal("#FFAA2200", c.Console.Colors.GetString("console.accent"));
        Assert.Equal(DeckPageTransition.SlideFade, c.Deck.PageTransition);

        // Alertes et barres seules.
        var d = Target();
        profile.ApplyTo(d, includeLayout: false, ProfileParts.Alerts);
        Assert.True(d.Alerts.CpuEnabled);
        Assert.Equal(91, d.Alerts.CpuTemperature);
        Assert.Equal("TopLeft", d.Alerts.Look.Style.GetString("alert.position"));
        Assert.Equal(64, d.DockIconSize);
        Assert.Equal(640, d.SearchBar.BarWidth);
        Assert.NotEqual("#FF112233", d.Theme.GaugeStartColor);

        // Rien de coché : rien ne change.
        var e = Target();
        var before = Json(Covered(e));
        profile.ApplyTo(e, includeLayout: true, ProfileParts.None);
        Assert.Equal(before, Json(Covered(e)));
    }

    // ---------- Anciens profils ----------

    [Fact]
    public void OldProfile_WithoutExtrasOrSurfaces_AppliesWithoutTouchingTheRest()
    {
        const string old = """
        {"FormatVersion":1,"Name":"Ancien",
         "Theme":{"GaugeStartColor":"#FF010203","CornerRadius":11},
         "Modules":{"tileclock":{"Width":300}},
         "Dock":{"IconSize":70,"PanelOpacity":0.5},
         "Layout":[{"Id":"tileclock","X":10,"Y":20,"Visible":true},{"Id":"cpu","X":1,"Y":2,"Visible":true}]}
        """;
        var profile = JsonSerializer.Deserialize<Profile>(old)!;
        Assert.Null(profile.Extras);
        Assert.Null(profile.Surfaces);

        var config = NewConfig();
        config.WidgetExtras.ClockStyle = ClockStyles.Round;
        config.Alerts.CpuEnabled = true;
        config.Alerts.CpuTemperature = 77;
        config.Console.ThemeId = Oxyn.ConsoleMode.ConsoleThemes.All[2].Id;
        config.Deck.PageTransition = DeckPageTransition.Fade;
        config.SensorBars.Style = "Solid";
        config.SearchBar.BarWidth = 500;
        config.Deck.Pages[0].Name = "Ma page";

        profile.ApplyTo(config, includeLayout: true);

        Assert.Equal("#FF010203", config.Theme.GaugeStartColor);
        Assert.Equal(11, config.Theme.CornerRadius);
        Assert.Equal(70, config.DockIconSize);
        Assert.Contains(config.Layout, w => w.Id == "clock");               // migration de l'horloge
        Assert.DoesNotContain(config.Layout, w => w.Id == "tileclock");
        Assert.True(config.Modules.ContainsKey("clock"));
        // Rien de ce que l'ancien profil ignorait n'est modifié.
        Assert.Equal(ClockStyles.Round, config.WidgetExtras.ClockStyle);
        Assert.True(config.Alerts.CpuEnabled);
        Assert.Equal(77, config.Alerts.CpuTemperature);
        Assert.Equal(Oxyn.ConsoleMode.ConsoleThemes.All[2].Id, config.Console.ThemeId);
        Assert.Equal(DeckPageTransition.Fade, config.Deck.PageTransition);
        Assert.Equal("Solid", config.SensorBars.Style);
        Assert.Equal(500, config.SearchBar.BarWidth);
        Assert.Equal("Ma page", config.Deck.Pages[0].Name);
    }

    [Fact]
    public void ProfileSavedByThePreviousVersion_StillLoadsFromDisk()
    {
        var dir = Dir("a");
        Directory.CreateDirectory(Path.Combine(dir, "Profiles"));
        File.WriteAllText(Path.Combine(dir, "Profiles", "Vieux.json"),
            """{"FormatVersion":1,"Name":"Vieux","SavedAtUtc":"2026-10-01T10:00:00Z","Theme":{"GaugeEndColor":"#FF0000AA"},"DeckScreen":{"BackgroundColor":"#FF101010","BackgroundDim":0.2}}""");
        var host = new FakeProfileHost();
        host.Config.Deck.Migrate();
        var service = new ProfileService(host, dir);

        Assert.Equal("Vieux", Assert.Single(service.List()).Name);
        service.Apply("Vieux", includeLayout: false);

        Assert.Equal("#FF0000AA", host.Config.Theme.GaugeEndColor);
        Assert.Equal("#FF101010", host.Config.Deck.Pages[0].BackgroundColor);   // le résumé de l'écran vaut pour les profils sans pages
    }

    // ---------- Imports corrompus ----------

    private string MakeProfileZip(string json)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ProfileService.PackageExtension);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var stream = zip.CreateEntry("profile.json").Open();
        stream.Write(Encoding.UTF8.GetBytes(json));
        return path;
    }

    [Theory]
    [InlineData("{pas du json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"Extras":{"Deck":"oups"}}""")]
    [InlineData("""{"Extras":{"Alerts":{"CpuTemperature":"chaud"}}}""")]
    [InlineData("""{"Modules":{"cpu":{"Width":"large"}}}""")]
    [InlineData("""{"FormatVersion":99}""")]
    public void CorruptImport_IsRefusedWithAReadableMessageAndWritesNothing(string json)
    {
        var dir = Dir("victim");
        var service = new ProfileService(new FakeProfileHost(), dir);
        var ex = Assert.Throws<ProfileException>(() => service.Import(MakeProfileZip(json)));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Empty(service.List());
    }

    [Fact]
    public void Import_NormalizesOutOfRangeValuesAndDropsTilesAndKeys()
    {
        const string json = """
        {"Name":"Trafiqué",
         "Extras":{
           "Alerts":{"CpuTemperature":9999,"DurationSeconds":-5,"MousePercent":0},
           "Console":{"ThemeId":"inconnu"},
           "SearchBar":{"BarWidth":99999,"BarOpacity":7},
           "Widgets":{"PingHost":"pirate.example","WeatherDays":99,"TemperatureSeries":[null,{"Source":"","Label":"x","Color":"#FF000000"}]},
           "SensorBars":{"Style":"Bizarre","Orientation":"Diagonale","Items":[null]},
           "Deck":{"PageTransitionDuration":1,"Pages":[null,{"Name":"  ","TileSize":99999,
              "Apps":[{"Name":"Virus","Path":"C:\\evil.exe"}],
              "JoyCon":{"Buttons":{}},
              "Elements":[{"Id":"shortcuts"},{"Id":"cpu","X":5,"Width":-4},null,{"Id":""}]}]}}}
        """;
        var host = new FakeProfileHost();
        host.Config.Deck.Migrate();
        var service = new ProfileService(host, Dir("a"));
        var name = service.Import(MakeProfileZip(json));
        var profile = service.Load(name);

        var extras = profile.Extras!;
        Assert.Equal(130, extras.Alerts!.CpuTemperature);
        Assert.Equal(1, extras.Alerts.DurationSeconds);
        Assert.Equal(1, extras.Alerts.MousePercent);
        Assert.Equal(Oxyn.ConsoleMode.ConsoleThemes.Default.Id, extras.Console!.ThemeId);
        Assert.Equal(1200, extras.SearchBar!.BarWidth);
        Assert.Equal(1, extras.SearchBar.BarOpacity);
        Assert.Equal("1.1.1.1", extras.Widgets!.PingHost);
        Assert.Equal(7, extras.Widgets.WeatherDays);
        Assert.Empty(extras.Widgets.TemperatureSeries);
        Assert.Equal("Segments", extras.SensorBars!.Style);
        Assert.Equal("Horizontal", extras.SensorBars.Orientation);
        Assert.Empty(extras.SensorBars.Items);
        Assert.Equal(100, extras.Deck!.PageTransitionDuration);
        var page = Assert.Single(extras.Deck.Pages);
        Assert.Equal("Page", page.Name);
        Assert.Equal(DeckLimits.MaxTileSize, page.TileSize);
        Assert.Empty(page.Apps);
        Assert.Null(page.JoyCon);
        var element = Assert.Single(page.Elements);
        Assert.Equal("cpu", element.Id);
        Assert.Equal(300, element.Width);

        service.Apply(name, includeLayout: false);
        Assert.Empty(host.Config.Deck.Pages[0].Apps);
        Assert.Equal("1.1.1.1", host.Config.WidgetExtras.PingHost);   // celle de ce PC, jamais celle du fichier
    }

    // ---------- Styles personnels ----------

    [Fact]
    public void CustomStyle_KeepsEveryThemePropertyOfTheCatalog()
    {
        // Le thème global n'a que les propriétés du pont thème : un style personnel les porte toutes.
        Assert.All(new AppConfig().Style.Keys, key => Assert.NotNull(StyleAdapters.LinkOfKey(key)));

        var theme = ThemePresets.All[4].CreateTheme();
        theme.AnimationSpeed = 1.7;
        theme.BorderStyle = "Dashed";
        var custom = new CustomStyle { Name = "Mien", Theme = theme };
        foreach (var link in StyleAdapters.ThemeLinks)
        {
            Assert.True(custom.Style.Has(link.Key), link.Key);
            Assert.Equal(link.Get(theme), link.Get(custom.Theme));
        }

        // Aller-retour par la configuration enregistrée.
        var json = JsonSerializer.Serialize(new List<CustomStyle> { custom });
        var back = JsonSerializer.Deserialize<List<CustomStyle>>(json)![0];
        foreach (var link in StyleAdapters.ThemeLinks) Assert.Equal(link.Get(theme), link.Get(back.Theme));
    }

    [Fact]
    public void CustomStyle_FromAnOldFileIsCompletedWithDefaults()
    {
        var style = JsonSerializer.Deserialize<CustomStyle>("""{"Name":"Court","Theme":{"CornerRadius":3}}""")!;
        StyleAdapters.EnsureComplete(style.Style);
        Assert.All(StyleAdapters.ThemeLinks, link => Assert.True(style.Style.Has(link.Key), link.Key));
        Assert.Equal(3, style.Theme.CornerRadius);
    }

    // ---------- Garde-fou : aucun réglage ajouté sans décision ----------

    private static IEnumerable<string> SerializedProperties(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always })
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name is { } n && p.Name.StartsWith("Legacy") ? "Legacy:" + n : p.Name);

    private static void AssertClassified(Type type, IEnumerable<string> covered, IEnumerable<string> excluded)
    {
        var known = covered.Concat(excluded).ToHashSet();
        var unknown = SerializedProperties(type).Where(p => !known.Contains(p)).ToList();
        Assert.True(unknown.Count == 0,
            $"{type.Name} : réglage(s) {string.Join(", ", unknown)} sans décision : à mettre dans le profil (ProfileExtras) ou à exclure ici, avec la raison.");
    }

    [Fact]
    public void EveryAppConfigSettingIsEitherInTheProfileOrExcludedOnPurpose()
    {
        AssertClassified(typeof(AppConfig),
            covered: new[] { "Layout", "Style", "WidgetExtras", "SensorBars", "SearchBar", "Modules", "DockPanelOpacity", "DockBorderOpacity",
                "DockOrientation", "DockAnimationDirection", "DockIconSize", "DockIconSpacing", "Alerts", "DockLook", "Deck", "Console" },
            excluded: new[]
            {
                "HiddenAudioDeviceIds", "HiddenVolumeMixerApps", "AudioDevices", "AppIcons",   // appareils et applications du PC
                "Legacy:Theme", "Legacy:PanelOpacity", "Legacy:BorderOpacity", "Legacy:GaugeStartColorHex", "Legacy:GaugeEndColorHex", "StyleVersion", "FamilyParts", // migration
                "Power", "Weather",                                                              // données personnelles : tarif, matériel, ville
                "WidgetsLocked", "ElementGridSize", "ElementGuides", "SettingsNavCollapsed", "SettingsOpenSections", // préférences de l'éditeur
                "CustomStyles",                                                                  // galerie « mes styles » : sa propre liste
                "Obs", "Twitch", "Voicemod", "Updates", "Plugins", "Privacy", "ConnectedApps",   // comptes, connexions et choix de confidentialité
                "AgendaSubscriptions"                                                            // agendas en ligne : adresses ICS secrètes (chiffrées)
            });
    }

    [Fact]
    public void EveryNestedSettingIsEitherInTheProfileOrExcludedOnPurpose()
    {
        AssertClassified(typeof(ExtraWidgetSettings),
            covered: SerializedProperties(typeof(ExtraWidgetSettings)).Except(new[] { "PingHost", "ClockVersion" }),
            excluded: new[] { "PingHost", "ClockVersion" });   // adresse propre au PC ; version de migration

        AssertClassified(typeof(SearchBarSettings),
            covered: new[] { "BarOpacity", "BorderOpacity", "BarWidth", "BarHeight", "PopupOpacity" },
            excluded: new[] { "Engine", "Suggestions", "Bookmarks", "Favorites", "CustomEngines", "Commands", "Legacy:BarColor", "Legacy:BorderColor" });   // préférences et données : moteur, favoris, commandes

        AssertClassified(typeof(AlertSettings),
            covered: new[] { "CpuEnabled", "CpuTemperature", "GpuEnabled", "GpuTemperature", "MouseEnabled", "MousePercent", "ClaudeSessionEnabled",
                "ClaudeSessionPercent", "ClaudeWeekEnabled", "ClaudeWeekPercent", "AgendaEnabled", "SoundEnabled", "DurationSeconds", "Look" },
            excluded: new[] { "Legacy:BackgroundColor", "Legacy:BackgroundOpacity", "Legacy:CornerRadius", "Legacy:AutoAccent", "Legacy:AccentColor",
                "Legacy:ShowBorder", "Legacy:ShowGlow", "Legacy:Position", "Legacy:Scale", "AnyClaude" });

        AssertClassified(typeof(ConsoleSettings),
            covered: new[] { "ThemeId", "Covers3D", "ShowFps", "UiSounds", "IntroEnabled", "Colors" },
            excluded: new[]
            {
                "TvTargetId", "TvAudioDeviceId", "KeepTvAudioForced", "DisableTvWhenIdle", "TvRemoteHost", "TvRemoteMac", "TvHdmiInput",
                "TvInputCommand", "TvAutoPower", "TvAutoOff",                                  // la TV et l'audio du salon
                "SteamGridDbKeyProtected", "CheatSlipsTokenProtected", "TvRemoteCertificateProtected",   // clés et certificats
                "EmergencyHotkey", "StartCombo", "Vibration", "PauseGameInMenus"               // manette et comportement
            });   // les listes de jeux, d'émulateurs et de triches ne sont pas dans la configuration : fichiers à part

        AssertClassified(typeof(DeckSettings),
            covered: new[] { "PageTransition", "PageTransitionDuration", "PageTransitionEasing", "Pages", "Modules", "Look" },
            excluded: new[]
            {
                "Enabled", "Brightness", "Fps", "SnapToGrid", "NightClock", "NightBrightness", "ScreenOffMinutes",   // appareil
                "JoyCon", "CurrentPage",                                                                              // manette, page affichée
                "DefaultBackgroundColor", "DefaultBackgroundImage", "DefaultBackgroundDim", "DefaultTileSize", "DefaultClockOpacity",
                "DefaultAppsOpacity", "DefaultTileStyle", "DefaultTileIconScale", "DefaultShowTileNames", "Legacy:Elements"   // anciens fichiers
            });

        AssertClassified(typeof(DeckPage),
            covered: new[] { "Name", "Elements", "AppsColumns", "OwnLook", "TileSize", "TileStyle", "TileIconScale", "ShowTileNames", "AppsOpacity",
                "BackgroundColor", "BackgroundImage", "BackgroundDim", "ClockOpacity", "AppsBackgroundEnabled", "AppsBackgroundColor",
                "AppsBackgroundOpacity", "AppsBackgroundTexture", "AppsWells", "Id" },
            excluded: new[] { "Apps", "JoyCon" });   // tuiles et touches : données de l'utilisateur
    }
}
