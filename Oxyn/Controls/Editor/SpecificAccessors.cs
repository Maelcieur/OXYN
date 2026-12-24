using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Réglage stocké HORS de la cascade (champ de <see cref="ModuleAppearance"/>, <see cref="BuilderBlock"/>, <see cref="ElementLayout"/> ou réglages
/// propres d'un module) mais décrit par le catalogue : l'inspecteur le lit et l'écrit par ces accesseurs, sans migration.
/// </summary>
internal sealed class Accessor
{
    public required string Key { get; init; }

    /// <summary>Valeur actuelle ; null = non définie (le réglage hérite alors de la cascade, voir <see cref="Inherits"/>).</summary>
    public required Func<InspectorSources, string?, object?> Read { get; init; }

    /// <summary>Écrit une valeur déjà bornée ; null = effacer (retour à la valeur d'origine du réglage).</summary>
    public required Action<InspectorSources, string?, object?> Write { get; init; }

    /// <summary>Vrai si le réglage a une valeur propre (« modifié »).</summary>
    public required Func<InspectorSources, string?, bool> IsSet { get; init; }

    public Func<InspectorSources, string?, bool>? Available { get; init; }

    /// <summary>Une valeur non définie est celle de la cascade (couleur propre d'un bloc, style de jauge hérité).</summary>
    public bool Inherits { get; init; }

    /// <summary>Faux pour une position : elle n'a pas de valeur héritée, donc ni badge « thème » ni « modifié ».</summary>
    public bool ShowBadge { get; init; } = true;

    public bool Resettable { get; init; } = true;
}

/// <summary>Table des accesseurs : réglages de carte et réglages propres aux modules, positions des éléments, champs des blocs ajoutés.</summary>
internal static class SpecificAccessors
{
    private static readonly Dictionary<string, Accessor> ModuleTable = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Accessor> BlockTable = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Accessor> PositionTable = new(StringComparer.Ordinal);

    /// <summary>Accesseur d'une propriété au niveau du module (carte et réglages propres du module) ; null s'il n'y en a pas ou si la source manque.</summary>
    public static Accessor? ForModule(string key, InspectorSources sources)
        => ModuleTable.TryGetValue(key, out var accessor) && (accessor.Available?.Invoke(sources, null) ?? true) ? accessor : null;

    /// <summary>Accesseur d'une propriété au niveau d'un élément : position d'un élément déplaçable, champ d'un bloc ajouté.</summary>
    public static Accessor? ForElement(string key, InspectorSources sources, string elementKey)
    {
        var table = elementKey.StartsWith("block:", StringComparison.Ordinal) ? BlockTable
            : elementKey.StartsWith("text:", StringComparison.Ordinal) || elementKey.StartsWith("button:", StringComparison.Ordinal) ? null
            : PositionTable;
        return table is not null && table.TryGetValue(key, out var accessor) && (accessor.Available?.Invoke(sources, elementKey) ?? true) ? accessor : null;
    }

    /// <summary>Valeurs de tous les réglages propres du module (sauvegarde pour l'annulation).</summary>
    public static Dictionary<string, object> SnapshotModule(InspectorSources sources)
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var property in StyleCatalog.All)
            if (property.Module is not null && property.Module == sources.ModuleId && ForModule(property.Key, sources) is { } accessor
                && accessor.Read(sources, null) is { } value)
                values[property.Key] = value;
        return values;
    }

    public static void RestoreModule(InspectorSources sources, IReadOnlyDictionary<string, object> values)
    {
        foreach (var (key, value) in values)
            if (ForModule(key, sources) is { } accessor) accessor.Write(sources, null, value);
    }

    // ---------- Construction ----------

    private static object Def(string key) => StyleCatalog.Get(key).Default;

    private static bool Same(object? a, object? b)
        => a is double x && b is double y ? Math.Abs(x - y) < 1e-9 : Equals(a, b);

    private static double D(object value) => System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Réglage toujours défini (champ non nul) : « modifié » quand il diffère de la valeur d'origine du catalogue.</summary>
    private static Accessor Plain(string key, Func<InspectorSources, string?, object> get, Action<InspectorSources, string?, object> set,
        Func<InspectorSources, string?, bool>? available = null, object? origin = null)
    {
        var fallback = origin ?? Def(key);
        return new Accessor
        {
            Key = key,
            Read = (s, e) => get(s, e),
            Write = (s, e, v) => set(s, e, v ?? fallback),
            IsSet = (s, e) => !Same(get(s, e), fallback),
            Available = available
        };
    }

    private static void AddModule(Accessor accessor) => ModuleTable.Add(accessor.Key, accessor);

    private static void Mod(string key, Func<ModuleAppearance, object> get, Action<ModuleAppearance, object> set)
        => AddModule(Plain(key, (s, _) => get(s.Module!), (s, _, v) => set(s.Module!, v), (s, _) => s.Module is not null));

    private static void Ext(string key, Func<ExtraWidgetSettings, object> get, Action<ExtraWidgetSettings, object> set)
        => AddModule(Plain(key, (s, _) => get(s.Extra!), (s, _, v) => set(s.Extra!, v), (s, _) => s.Extra is not null));

    private static void Bars(string key, Func<SensorBarsSettings, object> get, Action<SensorBarsSettings, object> set)
        => AddModule(Plain(key, (s, _) => get(s.SensorBars!), (s, _, v) => set(s.SensorBars!, v), (s, _) => s.SensorBars is not null));

    private static void Find(string key, Func<SearchBarSettings, object> get, Action<SearchBarSettings, object> set)
        => AddModule(Plain(key, (s, _) => get(s.Search!), (s, _, v) => set(s.Search!, v), (s, _) => s.Search is not null));

    private static void Cfg(string key, Func<AppConfig, object> get, Action<AppConfig, object> set)
        => AddModule(Plain(key, (s, _) => get(s.Config!), (s, _, v) => set(s.Config!, v), (s, _) => s.Config is not null));

    /// <summary>Réglage de la page affichée de la Switch (tuiles, fond, horloge) ; l'écran est redessiné après l'écriture.</summary>
    private static void Page(string key, Func<Oxyn.Deck.DeckSettings, object> get, Action<Oxyn.Deck.DeckSettings, object> set)
        => AddModule(Plain(key, (s, _) => get(s.Deck!), (s, _, v) => { set(s.Deck!, v); s.DeckChanged?.Invoke(); }, (s, _) => s.Deck is not null));

    /// <summary>
    /// Couleur de la Switch entière (fond de page, fond du widget des tuiles) : écrite au niveau de la Switch ; les pages qui avaient
    /// leur propre couleur la perdent, pour qu'une seule valeur fasse foi.
    /// </summary>
    private static void DeckColor(string key, Func<Oxyn.Deck.DeckPage, string> get, Action<Oxyn.Deck.DeckPage, string> set, string pageDefault)
        => AddModule(new Accessor
        {
            Key = key,
            Read = (s, _) => s.Deck!.Resolve<string>(key) is var own && s.Deck.IsOwn(key) ? own : get(s.Deck.Page),
            Write = (s, _, v) =>
            {
                if (v is string color) s.Deck!.Look.Style.Set(key, color);
                else s.Deck!.Look.Style.Clear(key);
                foreach (var page in s.Deck.Pages) set(page, pageDefault);
                s.DeckChanged?.Invoke();
            },
            IsSet = (s, _) => s.Deck!.IsOwn(key) || !string.Equals(get(s.Deck.Page), pageDefault, StringComparison.OrdinalIgnoreCase),
            Available = (s, _) => s.Deck is not null
        });

    /// <summary>Couleur du mode console : celle du thème console choisi tant qu'elle n'est pas modifiée.</summary>
    private static void ConsoleColor(string key, Func<global::Oxyn.ConsoleMode.ConsoleTheme, Color> ofTheme)
        => AddModule(new Accessor
        {
            Key = key,
            Read = (s, _) => s.Console!.Colors.GetString(key) is { Length: > 0 } own ? own : Hex(ofTheme(global::Oxyn.ConsoleMode.ConsoleThemes.Find(s.Console.ThemeId))),
            Write = (s, _, v) =>
            {
                if (v is string color) s.Console!.Colors.Set(key, color);
                else s.Console!.Colors.Clear(key);
            },
            IsSet = (s, _) => s.Console!.Colors.GetString(key) is { Length: > 0 },
            Available = (s, _) => s.Console is not null
        });

    private static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private static void Block(string key, Func<BuilderBlock, object?> get, Action<BuilderBlock, object?> set, Func<BuilderBlock, bool> isSet,
        bool inherits = false, bool badge = true, bool resettable = true)
        => BlockTable.Add(key, new Accessor
        {
            Key = key,
            Read = (s, e) => ElementKinds.BlockOf(s.Module, e!) is { } b ? get(b) : null,
            Write = (s, e, v) =>
            {
                if (ElementKinds.BlockOf(s.Module, e!) is not { } b) return;
                set(b, v);
                s.Module!.NotifyDesignChanged();
            },
            IsSet = (s, e) => ElementKinds.BlockOf(s.Module, e!) is { } b && isSet(b),
            Available = (s, e) => ElementKinds.BlockOf(s.Module, e!) is not null,
            Inherits = inherits,
            ShowBadge = badge,
            Resettable = resettable
        });

    private static void Place(string key, Func<ElementLayout, double> get, Action<ElementLayout, double> set)
        => PositionTable.Add(key, new Accessor
        {
            Key = key,
            Read = (s, e) => s.Module!.Elements.TryGetValue(e!, out var layout) && layout is not null ? get(layout) : 0.0,
            Write = (s, e, v) =>
            {
                set(s.Module!.GetElement(e!), v is null ? 0 : D(v));
                s.Module.NotifyElementsChanged();
            },
            IsSet = (s, e) => s.Module!.Elements.TryGetValue(e!, out var layout) && layout is not null && Math.Abs(get(layout)) > 1e-9,
            Available = (s, _) => s.Module is not null,
            ShowBadge = false
        });

    static SpecificAccessors()
    {
        // ----- Carte : taille, adaptation et image de fond (champs de ModuleAppearance) -----
        Mod("card.autoSize", m => m.AutoSize, (m, v) => m.AutoSize = (bool)v);
        Mod("card.scale", m => m.ContentScale, (m, v) => m.ContentScale = D(v));
        Mod("card.width", m => m.Width, (m, v) => m.Width = D(v));
        Mod("card.height", m => m.Height, (m, v) => m.Height = D(v));
        Mod("card.fit", m => m.StretchMode, (m, v) => m.StretchMode = (string)v);
        AddModule(new Accessor
        {
            Key = "card.image",
            Read = (s, _) => s.Module!.BackgroundImage ?? "",
            Write = (s, _, v) => s.Module!.BackgroundImage = v is string { Length: > 0 } path ? path : null,
            IsSet = (s, _) => !string.IsNullOrEmpty(s.Module!.BackgroundImage),
            Available = (s, _) => s.Module is not null
        });
        Mod("card.image.opacity", m => m.BackgroundImageOpacity, (m, v) => m.BackgroundImageOpacity = D(v));
        Mod("card.image.dim", m => m.BackgroundDim, (m, v) => m.BackgroundDim = D(v));

        // ----- Lecture en cours, visualiseur, volume, disques -----
        Mod("media.layout", m => m.MediaLayout, (m, v) => m.MediaLayout = (string)v);
        Mod("media.progress", m => m.MediaProgress, (m, v) => m.MediaProgress = (string)v);
        Mod("media.buttonBackground", m => m.MediaButtonBackground, (m, v) => m.MediaButtonBackground = (bool)v);
        Mod("media.iconSet", m => m.MediaIconSet, (m, v) => m.MediaIconSet = (string)v);
        Mod("media.spin", m => m.MediaSpin, (m, v) => m.MediaSpin = (bool)v);
        Mod("media.coverCorners", m => m.MediaCoverCorners, (m, v) => m.MediaCoverCorners = (string)v);
        Mod("media.bg", m => m.MediaBackground, (m, v) => m.MediaBackground = (string)v);
        Mod("media.bg.blur", m => m.MediaBlur, (m, v) => m.MediaBlur = D(v));
        Mod("media.bg.style", m => m.MediaAnimStyle, (m, v) => m.MediaAnimStyle = (string)v);
        Mod("media.bg.duration", m => m.MediaAnimDuration, (m, v) => m.MediaAnimDuration = D(v));
        Mod("media.bg.zoom", m => m.MediaAnimZoom, (m, v) => m.MediaAnimZoom = D(v));
        Mod("media.bg.pan", m => m.MediaAnimPan, (m, v) => m.MediaAnimPan = D(v));
        Mod("visualizer.style", m => m.VisualizerStyle, (m, v) => m.VisualizerStyle = (string)v);
        Mod("visualizer.bars", m => (double)m.VisualizerBars, (m, v) => m.VisualizerBars = (int)Math.Round(D(v)));
        Mod("visualizer.sensitivity", m => m.VisualizerSensitivity, (m, v) => m.VisualizerSensitivity = D(v));
        Mod("volume.style", m => m.VolumeStyle, (m, v) => m.VolumeStyle = (string)v);
        Mod("disk.style", m => m.DiskStyle, (m, v) => m.DiskStyle = (string)v);

        // ----- Barres de capteurs -----
        Bars("sensorbars.style", b => b.Style, (b, v) => b.Style = (string)v);
        Bars("sensorbars.orientation", b => b.Orientation, (b, v) => b.Orientation = (string)v);
        Bars("sensorbars.segments", b => (double)b.Segments, (b, v) => b.Segments = (int)Math.Round(D(v)));
        Bars("sensorbars.width", b => b.BarWidth, (b, v) => b.BarWidth = D(v));
        Bars("sensorbars.height", b => b.BarHeight, (b, v) => b.BarHeight = D(v));
        Bars("sensorbars.spacing", b => b.Spacing, (b, v) => b.Spacing = D(v));
        Bars("sensorbars.cornerRadius", b => b.CornerRadius, (b, v) => b.CornerRadius = D(v));
        Bars("sensorbars.glow", b => b.Glow, (b, v) => b.Glow = (bool)v);
        Bars("sensorbars.alert", b => b.Alert, (b, v) => b.Alert = (bool)v);
        Bars("sensorbars.alertPercent", b => b.AlertPercent, (b, v) => b.AlertPercent = D(v));
        Bars("sensorbars.alertColor", b => b.AlertColor, (b, v) => b.AlertColor = (string)v);

        // ----- Courbes de températures et horloge à cases -----
        Ext("temp.thickness", e => e.TempLineThickness, (e, v) => e.TempLineThickness = D(v));
        Ext("temp.fill", e => e.TempFill, (e, v) => e.TempFill = (bool)v);
        Ext("temp.min", e => e.TempMin, (e, v) => e.TempMin = D(v));
        Ext("temp.max", e => e.TempMax, (e, v) => e.TempMax = D(v));
        Ext("temp.cpuColor", e => e.CpuCurveColor, (e, v) => e.CpuCurveColor = (string)v);
        Ext("temp.gpuColor", e => e.GpuCurveColor, (e, v) => e.GpuCurveColor = (string)v);
        Ext("clock.style", e => e.ClockStyle, (e, v) => e.ClockStyle = (string)v);
        Ext("clock.hour12", e => e.ClockHour12, (e, v) => e.ClockHour12 = (bool)v);
        Ext("clock.seconds", e => e.ClockSeconds, (e, v) => e.ClockSeconds = (bool)v);
        Ext("clock.date", e => e.ClockShowDate, (e, v) => e.ClockShowDate = (bool)v);
        Ext("clock.dateFormat", e => e.ClockDateFormat, (e, v) => e.ClockDateFormat = (string)v);
        Ext("clock.smooth", e => e.ClockSmooth, (e, v) => e.ClockSmooth = (bool)v);
        Ext("clock.timeZone", e => e.ClockTimeZone, (e, v) => e.ClockTimeZone = (string)v);
        Ext("clock.label", e => e.ClockLabel, (e, v) => e.ClockLabel = (string)v);
        Ext("clock.tileColor", e => e.TileClockColor, (e, v) => e.TileClockColor = (string)v);

        // ----- Calendrier -----
        Ext("calendar.layout", e => e.CalendarSideEvents ? "Side" : "Bottom", (e, v) => e.CalendarSideEvents = (string)v == "Side");
        Ext("calendar.dayShape", e => e.CalendarSquareDays ? "Square" : "Round", (e, v) => e.CalendarSquareDays = (string)v == "Square");
        Ext("calendar.dayFill", e => e.CalendarFilledDays, (e, v) => e.CalendarFilledDays = (bool)v);
        Ext("calendar.firstDay", e => e.CalendarFirstDay, (e, v) => e.CalendarFirstDay = (string)v);
        Ext("calendar.weekNumbers", e => e.CalendarWeekNumbers, (e, v) => e.CalendarWeekNumbers = (bool)v);
        Ext("calendar.holidays", e => e.CalendarHolidays, (e, v) => e.CalendarHolidays = (bool)v);
        Ext("calendar.dots", e => e.CalendarEventDots, (e, v) => e.CalendarEventDots = (bool)v);
        Ext("calendar.upcoming", e => (double)e.CalendarUpcoming, (e, v) => e.CalendarUpcoming = (int)Math.Round(D(v)));

        // ----- Météo -----
        Ext("weather.days", e => (double)e.WeatherDays, (e, v) => e.WeatherDays = (int)Math.Round(D(v)));
        Ext("weather.hourly", e => e.WeatherHourly, (e, v) => e.WeatherHourly = (bool)v);
        Ext("weather.hours", e => (double)e.WeatherHours, (e, v) => e.WeatherHours = (int)Math.Round(D(v)));
        Ext("weather.feels", e => e.WeatherFeels, (e, v) => e.WeatherFeels = (bool)v);
        Ext("weather.humidity", e => e.WeatherHumidity, (e, v) => e.WeatherHumidity = (bool)v);
        Ext("weather.wind", e => e.WeatherWind, (e, v) => e.WeatherWind = (bool)v);
        Ext("weather.windDirection", e => e.WeatherWindDirection, (e, v) => e.WeatherWindDirection = (bool)v);
        Ext("weather.rain", e => e.WeatherRain, (e, v) => e.WeatherRain = (bool)v);
        Ext("weather.uv", e => e.WeatherUv, (e, v) => e.WeatherUv = (bool)v);
        Ext("weather.pressure", e => e.WeatherPressure, (e, v) => e.WeatherPressure = (bool)v);
        Ext("weather.temperatureUnit", e => e.WeatherTemperatureUnit, (e, v) => e.WeatherTemperatureUnit = (string)v);
        Ext("weather.windUnit", e => e.WeatherWindUnit, (e, v) => e.WeatherWindUnit = (string)v);
        Ext("weather.updated", e => e.WeatherShowUpdated, (e, v) => e.WeatherShowUpdated = (bool)v);
        Ext("weather.animate", e => e.WeatherAnimateIcons, (e, v) => e.WeatherAnimateIcons = (bool)v);
        Ext("weather.animateSmall", e => e.WeatherAnimateSmallIcons, (e, v) => e.WeatherAnimateSmallIcons = (bool)v);

        // ----- Lune -----
        Ext("moon.phase", e => e.MoonShowPhase, (e, v) => e.MoonShowPhase = (bool)v);
        Ext("moon.illumination", e => e.MoonShowIllumination, (e, v) => e.MoonShowIllumination = (bool)v);
        Ext("moon.age", e => e.MoonShowAge, (e, v) => e.MoonShowAge = (bool)v);
        Ext("moon.next", e => e.MoonNext, (e, v) => e.MoonNext = (string)v);
        Ext("moon.riseSet", e => e.MoonShowRiseSet, (e, v) => e.MoonShowRiseSet = (bool)v);
        Ext("moon.distance", e => e.MoonShowDistance, (e, v) => e.MoonShowDistance = (bool)v);
        Ext("moon.style", e => e.MoonStyle, (e, v) => e.MoonStyle = (string)v);
        Ext("moon.size", e => e.MoonSize, (e, v) => e.MoonSize = D(v));
        Ext("moon.halo", e => e.MoonHalo, (e, v) => e.MoonHalo = (bool)v);
        Ext("moon.haloSize", e => e.MoonHaloSize, (e, v) => e.MoonHaloSize = D(v));
        Ext("moon.haloOpacity", e => e.MoonHaloOpacity, (e, v) => e.MoonHaloOpacity = D(v));
        Ext("moon.animate", e => e.MoonAnimate, (e, v) => e.MoonAnimate = (bool)v);

        // ----- Soleil -----
        Ext("sun.civil", e => e.SunCivil, (e, v) => e.SunCivil = (bool)v);
        Ext("sun.nautical", e => e.SunNautical, (e, v) => e.SunNautical = (bool)v);
        Ext("sun.astronomical", e => e.SunAstronomical, (e, v) => e.SunAstronomical = (bool)v);
        Ext("sun.golden", e => e.SunGolden, (e, v) => e.SunGolden = (bool)v);
        Ext("sun.noon", e => e.SunNoon, (e, v) => e.SunNoon = (bool)v);
        Ext("sun.dayLength", e => e.SunDayLength, (e, v) => e.SunDayLength = (bool)v);
        Ext("sun.next", e => e.SunNext, (e, v) => e.SunNext = (bool)v);
        Ext("sun.pcTime", e => e.SunPcTime, (e, v) => e.SunPcTime = (bool)v);
        Ext("sun.arc", e => e.SunArc, (e, v) => e.SunArc = (bool)v);
        Ext("sun.animate", e => e.SunAnimate, (e, v) => e.SunAnimate = (bool)v);

        // ----- Qualité de l'air -----
        Ext("air.scale", e => e.AirScale, (e, v) => e.AirScale = (string)v);
        Ext("air.shape", e => e.AirShape, (e, v) => e.AirShape = (string)v);
        Ext("air.pm25", e => e.AirPm25, (e, v) => e.AirPm25 = (bool)v);
        Ext("air.pm10", e => e.AirPm10, (e, v) => e.AirPm10 = (bool)v);
        Ext("air.no2", e => e.AirNo2, (e, v) => e.AirNo2 = (bool)v);
        Ext("air.o3", e => e.AirO3, (e, v) => e.AirO3 = (bool)v);
        Ext("air.so2", e => e.AirSo2, (e, v) => e.AirSo2 = (bool)v);
        Ext("air.co", e => e.AirCo, (e, v) => e.AirCo = (bool)v);
        Ext("air.pollen", e => e.AirPollen, (e, v) => e.AirPollen = (bool)v);
        Ext("air.uv", e => e.AirUv, (e, v) => e.AirUv = (bool)v);
        Ext("air.curve", e => e.AirCurve, (e, v) => e.AirCurve = (bool)v);
        Ext("air.curveHours", e => (double)e.AirCurveHours, (e, v) => e.AirCurveHours = (int)Math.Round(D(v)));
        Ext("air.color1", e => e.AirColor1, (e, v) => e.AirColor1 = (string)v);
        Ext("air.color2", e => e.AirColor2, (e, v) => e.AirColor2 = (string)v);
        Ext("air.color3", e => e.AirColor3, (e, v) => e.AirColor3 = (string)v);
        Ext("air.color4", e => e.AirColor4, (e, v) => e.AirColor4 = (string)v);
        Ext("air.color5", e => e.AirColor5, (e, v) => e.AirColor5 = (string)v);
        Ext("air.color6", e => e.AirColor6, (e, v) => e.AirColor6 = (string)v);
        Ext("air.animate", e => e.AirAnimate, (e, v) => e.AirAnimate = (bool)v);

        // ----- Barre de recherche -----
        Find("search.opacity", f => f.BarOpacity, (f, v) => f.BarOpacity = D(v));
        Find("search.border.opacity", f => f.BorderOpacity, (f, v) => f.BorderOpacity = D(v));
        Find("search.width", f => f.BarWidth, (f, v) => f.BarWidth = D(v));
        Find("search.height", f => f.BarHeight, (f, v) => f.BarHeight = D(v));
        Find("search.popupOpacity", f => f.PopupOpacity, (f, v) => f.PopupOpacity = D(v));

        // ----- Barre de raccourcis : opacités, orientation, icônes et animation (champs de la configuration) -----
        Cfg("dock.panelOpacity", c => c.DockPanelOpacity, (c, v) => c.DockPanelOpacity = Math.Clamp(D(v), 0, 1));
        Cfg("dock.borderOpacity", c => c.DockBorderOpacity, (c, v) => c.DockBorderOpacity = Math.Clamp(D(v), 0, 1));
        Cfg("dock.orientation", c => c.DockOrientation, (c, v) => c.DockOrientation = (string)v);
        Cfg("dock.animDirection", c => c.DockAnimationDirection, (c, v) => c.DockAnimationDirection = (string)v);
        Cfg("dock.iconSize", c => c.DockIconSize, (c, v) => c.DockIconSize = Math.Clamp(D(v), ConfigMigration.MinDockIconSize, ConfigMigration.MaxDockIconSize));
        Cfg("dock.iconSpacing", c => c.DockIconSpacing, (c, v) => c.DockIconSpacing = Math.Clamp(D(v), 0, ConfigMigration.MaxDockIconSpacing));

        // ----- Switch : apparence de la page affichée -----
        Page("deck.tile.style", d => d.TileStyle.ToString(), (d, v) => d.TileStyle = Enum.TryParse<Oxyn.Deck.DeckTileStyle>((string)v, out var style) ? style : Oxyn.Deck.DeckTileStyle.Glass);
        Page("deck.tile.size", d => d.TileSize, (d, v) => d.TileSize = Math.Round(D(v)));
        Page("deck.tile.iconScale", d => d.TileIconScale, (d, v) => d.TileIconScale = Oxyn.Deck.DeckSettings.ClampIconScale(D(v)) ?? 0.5);
        Page("deck.tile.names", d => d.ShowTileNames, (d, v) => d.ShowTileNames = (bool)v);
        Page("deck.tile.columns", d => d.Pages.Count > 0 ? (double)d.Page.AppsColumns : 0.0, (d, v) => { if (d.Pages.Count > 0) d.Page.AppsColumns = Math.Clamp((int)Math.Round(D(v)), 0, Oxyn.Deck.DeckLimits.MaxColumns); });
        Page("deck.apps.opacity", d => d.AppsOpacity, (d, v) => d.AppsOpacity = D(v));
        Page("deck.apps.bg.enabled", d => d.AppsBackgroundEnabled, (d, v) => d.AppsBackgroundEnabled = (bool)v);
        Page("deck.apps.bg.opacity", d => d.AppsBackgroundOpacity, (d, v) => d.AppsBackgroundOpacity = D(v));
        Page("deck.apps.wells", d => d.AppsWells, (d, v) => d.AppsWells = (bool)v);
        Page("deck.page.dim", d => d.BackgroundDim, (d, v) => d.BackgroundDim = D(v));
        Page("deck.clock.opacity", d => d.ClockOpacity, (d, v) => d.ClockOpacity = D(v));
        DeckColor("deck.page.color", p => p.BackgroundColor, (p, c) => p.BackgroundColor = c, Oxyn.Deck.DeckSettings.DefaultPageColor);
        DeckColor("deck.apps.bg.color", p => p.AppsBackgroundColor, (p, c) => p.AppsBackgroundColor = c, Oxyn.Deck.DeckSettings.DefaultAppsPlateColor);

        // ----- Mode console : couleurs posées par-dessus le thème choisi -----
        ConsoleColor("console.accent", t => t.Accent);
        ConsoleColor("console.background", t => t.Bg);
        ConsoleColor("console.text", t => t.Text);

        // ----- Position d'un élément déplaçable (décalage X, Y de ElementLayout) -----
        Place("position.x", l => l.X, (l, v) => l.X = v);
        Place("position.y", l => l.Y, (l, v) => l.Y = v);

        // ----- Bloc ajouté : position, taille et réglages propres du BuilderBlock -----
        Block("position.x", b => b.X, (b, v) => b.X = v is null ? 0 : D(v), b => Math.Abs(b.X) > 1e-9, badge: false, resettable: false);
        Block("position.y", b => b.Y, (b, v) => b.Y = v is null ? 0 : D(v), b => Math.Abs(b.Y) > 1e-9, badge: false, resettable: false);
        Block("position.width", b => b.Width, (b, v) => b.Width = v is null ? 140 : D(v), _ => false, badge: false, resettable: false);
        Block("position.height", b => b.Height, (b, v) => b.Height = v is null ? 24 : D(v), _ => false, badge: false, resettable: false);
        Block("gauge.shape", b => StyleAdapters.ShapeOf(b.Sweep), (b, v) => b.Sweep = StyleAdapters.SweepOf(v as string) ?? 270, b => Math.Abs(b.Sweep - 270) > 0.5);
        Block("gauge.style", b => b.Design, (b, v) => { b.Design = v as string; b.Segmented = (v as string) == "Segments"; }, b => b.Design is not null, inherits: true);
        Block("gauge.ticks.show", b => b.Ticks is not null, (b, v) => b.Ticks = v is true ? b.Ticks ?? "Lines" : null, b => b.Ticks is not null);
        Block("gauge.ticks.style", b => b.Ticks, (b, v) => b.Ticks = v as string, b => b.Ticks is not null, inherits: true);
        Block("gauge.thickness", b => b.Thickness, (b, v) => b.Thickness = v is null ? 1 : D(v), b => Math.Abs(b.Thickness - 1) > 1e-9);
        Block("gauge.max", b => b.Max, (b, v) => b.Max = v is null ? 0 : D(v), b => b.Max > 0);
        Block("gauge.segmented", b => b.Segmented, (b, v) => b.Segmented = v is true, b => b.Segmented);
        Block("graph.fill", b => b.Fill, (b, v) => b.Fill = v is not false, b => !b.Fill);
        Block("graph.seconds", b => (double)b.HistorySeconds, (b, v) => b.HistorySeconds = v is null ? 60 : (int)Math.Round(D(v)), b => b.HistorySeconds != 60);
        Block("graph.smoothing", b => b.Smoothing, (b, v) => b.Smoothing = v as string, b => b.Smoothing is not null, inherits: true);
        Block("graph.fillOpacity", b => b.FillOpacity, (b, v) => b.FillOpacity = v is null ? 0.35 : Math.Clamp(D(v), 0, 1), b => Math.Abs(b.FillOpacity - 0.35) > 1e-9);
        Block("element.color", b => b.Color, (b, v) => b.Color = v as string, b => !string.IsNullOrEmpty(b.Color), inherits: true);
        Block("text.size", b => b.FontSize, (b, v) => b.FontSize = v is null ? 13 : D(v), b => Math.Abs(b.FontSize - 13) > 1e-9);
        Block("text.uppercase", b => b.Uppercase, (b, v) => b.Uppercase = v is true, b => b.Uppercase);
        Block("text.custom", b => (b.Type == "Text" ? b.Text : b.Label) ?? "",
            (b, v) =>
            {
                var text = v as string;
                if (b.Type == "Text") b.Text = text ?? "";
                else b.Label = string.IsNullOrWhiteSpace(text) ? null : text;
            },
            b => !string.IsNullOrWhiteSpace(b.Type == "Text" ? b.Text : b.Label));
    }
}
