using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Oxyn.Services;
using Oxyn.Widgets;

namespace Oxyn;

/// <summary>Modules Horloges, Calendrier, Météo et Températures : horloge à la seconde, météo, historique des températures.</summary>
public sealed partial class WidgetManager
{
    /// <summary>Modules ajoutés en 1.12 : masqués tant qu'on ne les a pas affichés (pas d'apparition surprise).</summary>
    private static readonly HashSet<string> HiddenByDefault = new() { "clock", "calendar", "weather", "temperatures", "airquality", "sensorbars", "moon", "sun", "searchbar" };

    private readonly DispatcherTimer _clockTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(250) };
    /// <summary>Toutes les températures (identifiant -> °C) à chaque mesure, pour les courbes du module Températures.</summary>
    private readonly List<IReadOnlyDictionary<string, double?>> _temperatureHistory = new();
    private readonly NetworkInfoService _netInfo = new();
    private NetworkInfo? _lastNetInfo;
    private bool _netInfoBusy;
    private WeatherService? _weather;
    private int _lastClockSecond = -1;

    public WeatherService Weather => _weather!;

    private void StartExtraWidgets()
    {
        _weather = new WeatherService(_config.Weather);
        _weather.Updated += PushWeather;
        _weather.Started += () => { foreach (var w in Live<WeatherWidgetContent>()) w.SetRefreshing(); };
        _config.Weather.PropertyChanged += OnExtraSettingsChanged;
        _config.WidgetExtras.PropertyChanged += OnExtraSettingsChanged;
        _config.SensorBars.PropertyChanged += OnExtraSettingsChanged;
        _config.SearchBar.PropertyChanged += OnExtraSettingsChanged;
        _clockTimer.Tick += (_, _) => TickClocks();
        _clockTimer.Start();
        StartAgenda();
    }

    private void StopExtraWidgets()
    {
        _clockTimer.Stop();
        StopAgenda();
        _weather?.Dispose();
    }

    private void OnExtraSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        _configStore.RequestSave();
        RefreshExtraWidgets();
    }

    /// <summary>Horloges et calendrier : mis à jour dès que la seconde change (le minuteur tourne au quart de seconde).</summary>
    private void TickClocks()
    {
        var now = DateTime.Now;
        if (now.Second == _lastClockSecond) return;
        _lastClockSecond = now.Second;
        foreach (var widget in Live<UIElement>().OfType<ITickingWidget>()) widget.Tick(now);
        _deck?.WakeRender(); // la seconde s'affiche à l'heure sur la Switch, même au repos
    }

    /// <summary>Réglages et dernières valeurs envoyés aux modules (nouvellement affichés ou réglages changés).</summary>
    private void RefreshExtraWidgets()
    {
        if (_weather is null) return;
        foreach (var clock in Live<ClockWidgetContent>()) clock.Apply(ExtrasOf(clock));
        foreach (var search in Live<SearchBarWidgetContent>()) search.Apply(_config.SearchBar);
        foreach (var bars in Live<SensorBarsWidgetContent>())
        {
            bars.Apply(BarsOf(bars));
            if (_lastSensors is not null) bars.Update(_lastSensors);
        }
        foreach (var network in Live<NetworkWidgetContent>())
        {
            network.Apply(ExtrasOf(network));
            if (_lastNetInfo is not null) network.UpdateInfo(_lastNetInfo);
        }
        foreach (var chart in Live<TemperatureWidgetContent>())
        {
            chart.Apply(ExtrasOf(chart));
            if (!chart.HasHistory && _temperatureHistory.Count > 0) chart.Load(_temperatureHistory);
        }
        foreach (var weather in Live<WeatherWidgetContent>()) weather.Apply(ExtrasOf(weather));
        foreach (var calendar in Live<CalendarWidgetContent>()) calendar.Apply(ExtrasOf(calendar));
        foreach (var moon in Live<MoonWidgetContent>()) moon.Apply(ExtrasOf(moon));
        foreach (var sun in Live<SunWidgetContent>()) sun.Apply(ExtrasOf(sun));
        foreach (var air in Live<AirQualityWidgetContent>()) air.Apply(ExtrasOf(air));
        // Prévisions lues pour le widget qui en montre le plus (l'île peut avoir ses propres réglages).
        var forecasts = Live<WeatherWidgetContent>().Select(w => ExtrasOf(w)).Append(_config.WidgetExtras).ToList();
        _weather.SetWindow(forecasts.Max(f => f.WeatherDays), forecasts.Any(f => f.WeatherHourly), forecasts.Max(f => f.WeatherHours));
        // La Lune n'a besoin de la lecture que pour localiser la ville choisie (lever et coucher).
        var moonNeedsPlace = _config.Weather.Latitude is null && !string.IsNullOrWhiteSpace(_config.Weather.City) && Live<MoonWidgetContent>().Any(m => ExtrasOf(m).MoonShowRiseSet);
        _weather.Enabled = Live<WeatherWidgetContent>().Any() || Live<AirQualityWidgetContent>().Any() || Live<SunWidgetContent>().Any() || moonNeedsPlace || IslandWants("weather");
        PushWeather();
        _lastClockSecond = -1;
        TickClocks();
    }

    private void PushWeather()
    {
        if (_weather is null) return;
        foreach (var w in Live<WeatherWidgetContent>()) w.Update(_weather.Current, _weather.Error);
        foreach (var a in Live<AirQualityWidgetContent>()) a.Update(_weather.Air, _weather.Error);
        // Lieu des calculs du Soleil et de la Lune : la ville de la météo, sinon la position estimée du PC. Hémisphère sud : la Lune
        // y est vue « à l'envers » (éclairée à gauche quand elle croît).
        var place = AstroPlace.From(_config.Weather, _weather.Current);
        foreach (var s in Live<SunWidgetContent>())
        {
            s.Update(_weather.Current, _weather.Error);
            s.SetPlace(place);
        }
        foreach (var m in Live<MoonWidgetContent>()) m.SetPlace(place);
    }

    /// <summary>Dernières mesures (catalogue complet), pour le module Barres de capteurs et le choix des données.</summary>
    private Dictionary<string, SensorReading>? _lastSensors;

    public IReadOnlyCollection<SensorReading> AvailableSensors => (IReadOnlyCollection<SensorReading>?)_lastSensors?.Values ?? Array.Empty<SensorReading>();

    private void PushSensorBars(HardwareSnapshot snapshot)
    {
        var all = new Dictionary<string, SensorReading>();
        foreach (var r in SensorCatalog.Derived(snapshot)) all[r.Id] = r;
        foreach (var r in snapshot.Sensors ?? Array.Empty<SensorReading>()) all.TryAdd(r.Id, r);
        _lastSensors = all;
        _designValues = null; // les valeurs complètes sont recalculées au prochain besoin
        foreach (var bars in Live<SensorBarsWidgetContent>()) bars.Update(all);
        PushTemperatures(all);
        PushDesigns();
    }

    // ---------- Éléments des modules (dispositions) ----------

    /// <summary>Réseau, disques et FPS, ajoutés au catalogue des capteurs pour les éléments des modules.</summary>
    private readonly Dictionary<string, SensorReading> _designExtras = new();

    private void PushDesignExtras(IEnumerable<SensorReading> readings)
    {
        foreach (var r in readings) _designExtras[r.Id] = r;
        _designValues = null;
        PushDesigns();
    }

    /// <summary>Toutes les données utilisables par un élément : capteurs, réseau, disques, FPS.</summary>
    public IReadOnlyDictionary<string, SensorReading> DesignValues()
    {
        // Une seule fusion par nouvelle mesure (avant : une copie complète à chaque envoi aux éléments).
        if (_designValues is { } cached) return cached;
        var all = new Dictionary<string, SensorReading>(_lastSensors ?? new Dictionary<string, SensorReading>());
        foreach (var (id, r) in _designExtras) all[id] = r;
        return _designValues = all;
    }

    private Dictionary<string, SensorReading>? _designValues;

    /// <summary>Cartes (bureau et Switch) qui affichent des éléments.</summary>
    private IEnumerable<Controls.ModuleCard> DesignCards()
        => _windows.Values.Select(w => w.PreviewCard)
            .Concat(_deck?.Screen.Cards ?? Enumerable.Empty<Controls.ModuleCard>()) // Switch pas encore créée au démarrage
            .Concat(_island?.Cards ?? Enumerable.Empty<Controls.ModuleCard>())
            .Append(_islandPreviewCard).OfType<Controls.ModuleCard>()
            .Where(c => c.HasDesign);

    /// <summary>Vrai si au moins un module affiche des éléments : les mesures complètes doivent alors être lues.</summary>
    private bool AnyDesign() => DesignCards().Any();

    private void PushDesigns()
    {
        var cards = DesignCards().ToList();
        if (cards.Count == 0) return;
        var values = DesignValues();
        foreach (var card in cards) card.UpdateDesign(values);
    }

    /// <summary>Nouvelle lecture des capteurs : un point de plus sur les courbes de températures.</summary>
    private void PushTemperatures(IReadOnlyDictionary<string, SensorReading> all)
    {
        var temperatures = all.Values.Where(r => r.Unit == "°C").ToDictionary(r => r.Id, r => (double?)r.Value);
        _temperatureHistory.Add(temperatures);
        if (_temperatureHistory.Count > Controls.TemperatureChart.HistoryCapacity) _temperatureHistory.RemoveAt(0);
        foreach (var chart in Live<TemperatureWidgetContent>()) chart.Push(temperatures);
    }

    /// <summary>Module Réseau : ping, liaison et adresses, à chaque passe (1,5 s), seulement si une de ces lignes est affichée.</summary>
    private async Task RefreshNetInfo()
    {
        var settings = _config.WidgetExtras;
        if (_netInfoBusy || _disposed) return;
        var shown = Live<NetworkWidgetContent>().Select(n => ExtrasOf(n)).Where(e => e.AnyNetworkDetail).ToList();
        if (shown.Count == 0) return;
        // Intervalle réglable (10 s par défaut) : hors ligne, chaque ping attend sa seconde de délai complète.
        if (_lastNetInfo is not null && (DateTime.UtcNow - _lastNetInfoUtc).TotalSeconds < settings.PingIntervalSeconds) return;
        _lastNetInfoUtc = DateTime.UtcNow;
        _netInfoBusy = true;
        try
        {
            var info = await _netInfo.ReadAsync(settings.PingHost, shown.Any(e => e.ShowPing), shown.Any(e => e.ShowPublicIp));
            if (_disposed) return;
            _lastNetInfo = info;
            foreach (var network in Live<NetworkWidgetContent>().ToList()) network.UpdateInfo(info);
            if (info.PingMs is { } ms) PushDesignExtras(new[] { new SensorReading("net-ping", "Réseau", "Ping", "ms", (float)ms) });
        }
        catch (Exception ex)
        {
            Infrastructure.Log.WarnOnce("refresh:netinfo", "Mesure de la connexion en échec", ex);
        }
        finally
        {
            _netInfoBusy = false;
        }
    }
}
