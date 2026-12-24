namespace Oxyn.Services;

/// <summary>Réglages des modules Horloge, Températures et Réseau (ping) (globaux : bureau et Switch).</summary>
public sealed class ExtraWidgetSettings : ObservableSettings
{
    private string _tileClockColor = "#FFF7931E";
    private bool _tileClockSeconds = true;
    private string _cpuCurveColor = "#FF00E0FF";
    private string _gpuCurveColor = "#FFFF5A36";


    /// <summary>Couleur des cases du style « à cases » de l'horloge (orange par défaut).</summary>
    public string TileClockColor { get => _tileClockColor; set => Set(ref _tileClockColor, value); }

    /// <summary>ANCIEN réglage (case des secondes de l'ancienne horloge à cases) : lu une fois par la migration, remplacé par <see cref="ClockSeconds"/>.</summary>
    public bool TileClockSeconds { get => _tileClockSeconds; set => Set(ref _tileClockSeconds, value); }

    private string _clockStyle = ClockStyles.Tiles;
    private bool _clockHour12, _clockSeconds = true, _clockShowDate = true, _clockSmooth;
    private string _clockDateFormat = ClockFormat.DefaultDateFormat, _clockTimeZone = "", _clockLabel = "";

    /// <summary>Version des réglages de l'horloge : 0 = anciens modules (à cases, ronde, numérique), 1 = module Horloge unique (voir <see cref="ConfigMigration"/>).</summary>
    public int ClockVersion { get; set; }

    /// <summary>Style de l'horloge (voir <see cref="ClockStyles"/>) : « tiles », « round » ou « digital ».</summary>
    public string ClockStyle { get => _clockStyle; set => Set(ref _clockStyle, ClockStyles.Normalize(value)); }

    /// <summary>Affichage sur 12 heures (sinon 24 heures).</summary>
    public bool ClockHour12 { get => _clockHour12; set => Set(ref _clockHour12, value); }

    /// <summary>Affiche les secondes (case, trotteuse ou chiffres selon le style).</summary>
    public bool ClockSeconds { get => _clockSeconds; set => Set(ref _clockSeconds, value); }

    /// <summary>Affiche la date sous l'heure.</summary>
    public bool ClockShowDate { get => _clockShowDate; set => Set(ref _clockShowDate, value); }

    /// <summary>Format de la date (voir <see cref="ClockFormat.DateFormats"/>).</summary>
    public string ClockDateFormat { get => _clockDateFormat; set => Set(ref _clockDateFormat, ClockFormat.NormalizeDateFormat(value)); }

    /// <summary>Trotteuse fluide (style rond) ; sinon elle avance d'une seconde à la fois.</summary>
    public bool ClockSmooth { get => _clockSmooth; set => Set(ref _clockSmooth, value); }

    /// <summary>Identifiant Windows du fuseau horaire affiché (horloge mondiale) ; vide = fuseau de l'ordinateur.</summary>
    public string ClockTimeZone { get => _clockTimeZone; set => Set(ref _clockTimeZone, value ?? ""); }

    /// <summary>Libellé facultatif affiché au-dessus de l'heure (nom d'une ville, par exemple).</summary>
    public string ClockLabel { get => _clockLabel; set => Set(ref _clockLabel, value ?? ""); }

    // ---------- Module Calendrier : premier jour, semaines, jours fériés, pastilles, prochains rendez-vous ----------
    // Les événements eux-mêmes sont dans agenda.json (AgendaService), pas dans la configuration.

    private string _calendarFirstDay = AgendaFirstDay.Monday;
    private bool _calendarWeekNumbers, _calendarHolidays = true, _calendarDots = true;
    private int _calendarUpcoming = DefaultCalendarUpcoming;

    public const int DefaultCalendarUpcoming = 3, MaxCalendarUpcoming = 10;

    /// <summary>« monday » ou « sunday » (voir <see cref="AgendaFirstDay"/>).</summary>
    public string CalendarFirstDay { get => _calendarFirstDay; set => Set(ref _calendarFirstDay, AgendaFirstDay.Normalize(value)); }
    /// <summary>Numéros de semaine ISO à gauche de la grille.</summary>
    public bool CalendarWeekNumbers { get => _calendarWeekNumbers; set => Set(ref _calendarWeekNumbers, value); }
    /// <summary>Jours fériés français (Pâques, Ascension, Pentecôte… calculés) mis en évidence.</summary>
    public bool CalendarHolidays { get => _calendarHolidays; set => Set(ref _calendarHolidays, value); }
    /// <summary>Pastilles de couleur sous les jours qui ont un événement.</summary>
    private bool _calendarSide, _calendarSquare, _calendarFilled;
    /// <summary>Rendez-vous à droite de la grille au lieu d'en dessous.</summary>
    public bool CalendarSideEvents { get => _calendarSide; set => Set(ref _calendarSide, value); }
    /// <summary>Cases carrées à coins arrondis au lieu de rondes.</summary>
    public bool CalendarSquareDays { get => _calendarSquare; set => Set(ref _calendarSquare, value); }
    /// <summary>Fond léger sur chaque case.</summary>
    public bool CalendarFilledDays { get => _calendarFilled; set => Set(ref _calendarFilled, value); }
    public bool CalendarEventDots { get => _calendarDots; set => Set(ref _calendarDots, value); }
    /// <summary>Nombre de prochains rendez-vous listés sous la grille (0 à 10 ; 0 = pas de liste).</summary>
    public int CalendarUpcoming { get => _calendarUpcoming; set => Set(ref _calendarUpcoming, Math.Clamp(value, 0, MaxCalendarUpcoming)); }

    // ---------- Module Météo : jours, heures, informations, unités, animation ----------
    // Valeurs par défaut = l'affichage d'avant (ressenti, humidité, vent) avec 5 jours au lieu de 4 ; une configuration sans ces champs se relit telle quelle.

    private int _weatherDays = WeatherFormat.DefaultDays, _weatherHours = WeatherFormat.DefaultHours;
    private bool _weatherHourly, _weatherFeels = true, _weatherHumidity = true, _weatherWind = true, _weatherWindDirection = true;
    private bool _weatherRain, _weatherUv, _weatherPressure, _weatherShowUpdated = true, _weatherAnimateIcons = true, _weatherAnimateSmallIcons;
    private string _weatherTemperatureUnit = WeatherUnits.Celsius, _weatherWindUnit = WeatherUnits.Kmh;

    /// <summary>Jours de prévision affichés (1 à 7).</summary>
    public int WeatherDays { get => _weatherDays; set => Set(ref _weatherDays, Math.Clamp(value, 1, WeatherFormat.MaxDays)); }
    /// <summary>Ligne « heure par heure » sous les conditions actuelles.</summary>
    public bool WeatherHourly { get => _weatherHourly; set => Set(ref _weatherHourly, value); }
    /// <summary>Nombre d'heures affichées (1 à 24).</summary>
    public int WeatherHours { get => _weatherHours; set => Set(ref _weatherHours, Math.Clamp(value, 1, WeatherFormat.MaxHours)); }
    public bool WeatherFeels { get => _weatherFeels; set => Set(ref _weatherFeels, value); }
    public bool WeatherHumidity { get => _weatherHumidity; set => Set(ref _weatherHumidity, value); }
    public bool WeatherWind { get => _weatherWind; set => Set(ref _weatherWind, value); }
    /// <summary>Direction du vent (points cardinaux) à côté de sa vitesse.</summary>
    public bool WeatherWindDirection { get => _weatherWindDirection; set => Set(ref _weatherWindDirection, value); }
    /// <summary>Pluie : probabilité et quantité.</summary>
    public bool WeatherRain { get => _weatherRain; set => Set(ref _weatherRain, value); }
    public bool WeatherUv { get => _weatherUv; set => Set(ref _weatherUv, value); }
    public bool WeatherPressure { get => _weatherPressure; set => Set(ref _weatherPressure, value); }
    /// <summary>Heure de la dernière mise à jour affichée en bas du module (l'avertissement « données anciennes » l'est toujours).</summary>
    public bool WeatherShowUpdated { get => _weatherShowUpdated; set => Set(ref _weatherShowUpdated, value); }
    /// <summary>Icônes animées (en plus du réglage d'animation du thème, qui les coupe toutes).</summary>
    public bool WeatherAnimateIcons { get => _weatherAnimateIcons; set => Set(ref _weatherAnimateIcons, value); }
    /// <summary>Anime aussi les petites icônes (heures et jours) ; faux par défaut : seule la grande icône bouge, ce qui épargne le processeur.</summary>
    public bool WeatherAnimateSmallIcons { get => _weatherAnimateSmallIcons; set => Set(ref _weatherAnimateSmallIcons, value); }
    /// <summary>« c » ou « f » (voir <see cref="WeatherUnits"/>).</summary>
    public string WeatherTemperatureUnit { get => _weatherTemperatureUnit; set => Set(ref _weatherTemperatureUnit, WeatherUnits.NormalizeTemperature(value)); }
    /// <summary>« kmh », « ms » ou « mph ».</summary>
    public string WeatherWindUnit { get => _weatherWindUnit; set => Set(ref _weatherWindUnit, WeatherUnits.NormalizeWind(value)); }

    // ---------- Module Lune : informations, taille et halo du disque, style, transition ----------
    // Valeurs par défaut = l'affichage d'avant (photo de 136 px, halo, phase, éclairement, âge et trois prochaines phases).

    private bool _moonShowPhase = true, _moonShowIllumination = true, _moonShowAge = true, _moonShowRiseSet, _moonShowDistance;
    private bool _moonHalo = true, _moonAnimate = true;
    private string _moonNext = MoonNextModes.Three, _moonStyle = MoonStyles.Photo;
    private double _moonSize = DefaultMoonSize, _moonHaloSize = 1, _moonHaloOpacity = 1;

    public const double DefaultMoonSize = 136;

    public bool MoonShowPhase { get => _moonShowPhase; set => Set(ref _moonShowPhase, value); }
    public bool MoonShowIllumination { get => _moonShowIllumination; set => Set(ref _moonShowIllumination, value); }
    public bool MoonShowAge { get => _moonShowAge; set => Set(ref _moonShowAge, value); }
    /// <summary>« three », « newfull » ou « none » (voir <see cref="MoonNextModes"/>).</summary>
    public string MoonNext { get => _moonNext; set => Set(ref _moonNext, MoonNextModes.Normalize(value)); }
    /// <summary>Lever et coucher de la Lune (calcul local, à la position de la ville de la météo ou du PC).</summary>
    public bool MoonShowRiseSet { get => _moonShowRiseSet; set => Set(ref _moonShowRiseSet, value); }
    public bool MoonShowDistance { get => _moonShowDistance; set => Set(ref _moonShowDistance, value); }
    /// <summary>Diamètre du disque, en pixels (60 à 260).</summary>
    public double MoonSize { get => _moonSize; set => Set(ref _moonSize, Math.Clamp(double.IsFinite(value) ? value : DefaultMoonSize, 60, 260)); }
    public bool MoonHalo { get => _moonHalo; set => Set(ref _moonHalo, value); }
    /// <summary>Étendue du halo (1 = affichage d'origine).</summary>
    public double MoonHaloSize { get => _moonHaloSize; set => Set(ref _moonHaloSize, Math.Clamp(double.IsFinite(value) ? value : 1, 0.5, 2.5)); }
    /// <summary>Intensité du halo (1 = affichage d'origine).</summary>
    public double MoonHaloOpacity { get => _moonHaloOpacity; set => Set(ref _moonHaloOpacity, Math.Clamp(double.IsFinite(value) ? value : 1, 0, 2)); }
    /// <summary>« photo », « drawing » ou « realistic » (voir <see cref="MoonStyles"/>).</summary>
    public string MoonStyle { get => _moonStyle; set => Set(ref _moonStyle, MoonStyles.Normalize(value)); }
    /// <summary>Transition animée du disque quand la phase change (en plus du réglage d'animation du thème, qui la coupe).</summary>
    public bool MoonAnimate { get => _moonAnimate; set => Set(ref _moonAnimate, value); }

    // ---------- Module Soleil : crépuscules, heure dorée, midi solaire, fuseau des heures, animation ----------
    // Valeurs par défaut = l'affichage d'avant (lever, coucher, durée du jour, prochain événement) ; les heures sont celles de la ville.

    private bool _sunCivil, _sunNautical, _sunAstronomical, _sunGolden, _sunNoon, _sunDayLength = true, _sunNext = true;
    private bool _sunArc = true, _sunAnimate = true, _sunPcTime;

    public bool SunCivil { get => _sunCivil; set => Set(ref _sunCivil, value); }
    public bool SunNautical { get => _sunNautical; set => Set(ref _sunNautical, value); }
    public bool SunAstronomical { get => _sunAstronomical; set => Set(ref _sunAstronomical, value); }
    /// <summary>Heure dorée du matin et du soir (Soleil entre -4 et 6 degrés d'altitude).</summary>
    public bool SunGolden { get => _sunGolden; set => Set(ref _sunGolden, value); }
    public bool SunNoon { get => _sunNoon; set => Set(ref _sunNoon, value); }
    public bool SunDayLength { get => _sunDayLength; set => Set(ref _sunDayLength, value); }
    /// <summary>Prochain événement (« Coucher dans 3 h 10 »).</summary>
    public bool SunNext { get => _sunNext; set => Set(ref _sunNext, value); }
    /// <summary>Arc de la course du soleil.</summary>
    public bool SunArc { get => _sunArc; set => Set(ref _sunArc, value); }
    /// <summary>Soleil qui rayonne et se met en place (en plus du réglage d'animation du thème, qui l'immobilise).</summary>
    public bool SunAnimate { get => _sunAnimate; set => Set(ref _sunAnimate, value); }
    /// <summary>Heures affichées à l'heure du PC (sinon à l'heure locale de la ville).</summary>
    public bool SunPcTime { get => _sunPcTime; set => Set(ref _sunPcTime, value); }

    // ---------- Module Qualité de l'air : indice, forme, polluants, courbe, couleurs des niveaux, animation ----------
    // Valeurs par défaut = l'affichage d'avant (indice européen, anneau, PM2.5, PM10, NO₂ et O₃).

    private string _airScale = AirScales.Eu, _airShape = AirShapes.Ring;
    private bool _airPm25 = true, _airPm10 = true, _airNo2 = true, _airO3 = true, _airSo2, _airCo, _airPollen, _airUv, _airCurve, _airAnimate = true;
    private int _airCurveHours = AirFormat.DefaultCurveHours;
    private readonly string[] _airColors = (string[])AirLevels.EuColors.Clone();

    /// <summary>« eu » ou « us » (voir <see cref="AirScales"/>).</summary>
    public string AirScale { get => _airScale; set => Set(ref _airScale, AirScales.Normalize(value)); }
    /// <summary>« ring », « bar » ou « number » (voir <see cref="AirShapes"/>).</summary>
    public string AirShape { get => _airShape; set => Set(ref _airShape, AirShapes.Normalize(value)); }
    public bool AirPm25 { get => _airPm25; set => Set(ref _airPm25, value); }
    public bool AirPm10 { get => _airPm10; set => Set(ref _airPm10, value); }
    public bool AirNo2 { get => _airNo2; set => Set(ref _airNo2, value); }
    public bool AirO3 { get => _airO3; set => Set(ref _airO3, value); }
    public bool AirSo2 { get => _airSo2; set => Set(ref _airSo2, value); }
    public bool AirCo { get => _airCo; set => Set(ref _airCo, value); }
    /// <summary>Pollen (Europe seulement : « non disponible » ailleurs).</summary>
    public bool AirPollen { get => _airPollen; set => Set(ref _airPollen, value); }
    public bool AirUv { get => _airUv; set => Set(ref _airUv, value); }
    /// <summary>Petite courbe de l'évolution de l'indice.</summary>
    public bool AirCurve { get => _airCurve; set => Set(ref _airCurve, value); }
    /// <summary>Heures de part et d'autre de l'heure en cours sur la courbe (3 à 24).</summary>
    public int AirCurveHours { get => _airCurveHours; set => Set(ref _airCurveHours, Math.Clamp(value, AirFormat.MinCurveHours, AirFormat.MaxCurveHours)); }
    /// <summary>Anneau animé (en plus du réglage d'animation du thème, qui l'immobilise).</summary>
    public bool AirAnimate { get => _airAnimate; set => Set(ref _airAnimate, value); }

    /// <summary>Couleurs des six niveaux (1 = meilleur). Tant qu'elles gardent leur valeur d'origine, l'échelle choisie applique ses propres couleurs.</summary>
    public string AirColor1 { get => _airColors[0]; set => SetAirColor(0, value); }
    public string AirColor2 { get => _airColors[1]; set => SetAirColor(1, value); }
    public string AirColor3 { get => _airColors[2]; set => SetAirColor(2, value); }
    public string AirColor4 { get => _airColors[3]; set => SetAirColor(3, value); }
    public string AirColor5 { get => _airColors[4]; set => SetAirColor(4, value); }
    public string AirColor6 { get => _airColors[5]; set => SetAirColor(5, value); }

    private void SetAirColor(int index, string? value)
    {
        var v = string.IsNullOrWhiteSpace(value) ? AirLevels.EuColors[index] : value;
        if (_airColors[index] == v) return;
        _airColors[index] = v;
        Raise("AirColor" + (index + 1));
    }

    /// <summary>Les six couleurs de niveau, dans l'ordre.</summary>
    public IReadOnlyList<string> AirColors() => _airColors.ToArray();

    /// <summary>Couleur de la courbe de température du processeur.</summary>
    public string CpuCurveColor { get => _cpuCurveColor; set => Set(ref _cpuCurveColor, value); }

    /// <summary>Couleur de la courbe de température de la carte graphique.</summary>
    public string GpuCurveColor { get => _gpuCurveColor; set => Set(ref _gpuCurveColor, value); }

    /// <summary>
    /// Courbes du module Températures (donnée, libellé, couleur) ; vide = processeur et carte graphique, avec les
    /// couleurs ci-dessus (réglage d'origine).
    /// </summary>
    public List<TemperatureSeries> TemperatureSeries { get; set; } = new();

    /// <summary>Courbes réellement affichées (celles d'origine si la liste est vide).</summary>
    public IReadOnlyList<TemperatureSeries> EffectiveTemperatureSeries() => TemperatureSeries is { Count: > 0 }
        ? TemperatureSeries
        : new[]
        {
            new TemperatureSeries { Source = SensorCatalog.CpuTemp, Label = "CPU", Color = CpuCurveColor },
            new TemperatureSeries { Source = SensorCatalog.GpuTemp, Label = "GPU", Color = GpuCurveColor }
        };

    private double _tempLineThickness = 2, _tempMin = 20, _tempMax = 100;
    private bool _tempFill = true;

    /// <summary>Épaisseur des courbes de températures, en pixels.</summary>
    public double TempLineThickness { get => _tempLineThickness; set => Set(ref _tempLineThickness, value); }
    /// <summary>Dégradé sous chaque courbe.</summary>
    public bool TempFill { get => _tempFill; set => Set(ref _tempFill, value); }
    /// <summary>Bas et haut de l'échelle, en °C.</summary>
    public double TempMin { get => _tempMin; set => Set(ref _tempMin, value); }
    public double TempMax { get => _tempMax; set => Set(ref _tempMax, value); }

    /// <summary>Liste des courbes modifiée (Paramètres) : le module se reconstruit.</summary>
    public void NotifySeriesChanged() => Raise(nameof(TemperatureSeries));

    // ---------- Module Réseau : ping et connexion ----------

    private string _pingHost = "1.1.1.1";
    private bool _showPing = true, _showLink = true, _showLocalIp, _showPublicIp;

    /// <summary>Adresse mesurée par le ping (nom ou IP).</summary>
    public string PingHost { get => _pingHost; set => Set(ref _pingHost, value); }
    /// <summary>Ligne du ping (avec gigue et pertes) sous les débits.</summary>
    public bool ShowPing { get => _showPing; set => Set(ref _showPing, value); }
    /// <summary>Ligne de la liaison : Wi-Fi (réseau, signal) ou câble, et sa vitesse.</summary>
    public bool ShowLink { get => _showLink; set => Set(ref _showLink, value); }
    /// <summary>Adresse IP locale du PC.</summary>
    public bool ShowLocalIp { get => _showLocalIp; set => Set(ref _showLocalIp, value); }
    /// <summary>Adresse IP publique (demandée à api.ipify.org toutes les 10 minutes).</summary>
    public bool ShowPublicIp { get => _showPublicIp; set => Set(ref _showPublicIp, value); }

    private int _pingIntervalSeconds = DefaultPingIntervalSeconds;
    public const int DefaultPingIntervalSeconds = 10;

    /// <summary>Secondes entre deux mesures de connexion (ping, liaison, IP) : 10 par défaut, entre 2 et 300 (interface à venir).</summary>
    public int PingIntervalSeconds
    {
        get => _pingIntervalSeconds;
        set => Set(ref _pingIntervalSeconds, Math.Clamp(value, 2, 300));
    }

    /// <summary>Vrai si une ligne de connexion est affichée (les mesures ne tournent que dans ce cas).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AnyNetworkDetail => ShowPing || ShowLink || ShowLocalIp || ShowPublicIp;
}

/// <summary>Une courbe du module Températures.</summary>
public sealed class TemperatureSeries
{
    /// <summary>Identifiant de la donnée (SensorReading.Id).</summary>
    public string Source { get; set; } = SensorCatalog.CpuTemp;
    public string Label { get; set; } = "CPU";
    public string Color { get; set; } = "#FF00E0FF";
}
