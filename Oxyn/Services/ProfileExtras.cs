using Oxyn.Deck;

namespace Oxyn.Services;

/// <summary>
/// Parties d'un profil que l'on peut appliquer séparément (cases « Inclure » de la page Profils).
/// La disposition (modules affichés et positions du bureau) reste une option à part : <c>includeLayout</c>.
/// </summary>
[Flags]
public enum ProfileParts
{
    None = 0,
    /// <summary>Widgets du bureau : thème global, modules, réglages des modules (horloge, météo, courbes, barres de capteurs…).</summary>
    Widgets = 1,
    /// <summary>Écran de la Switch : apparence des modules, des pages, des tuiles et du fond.</summary>
    Switch = 2,
    /// <summary>Mode console : thème, couleurs propres et affichages.</summary>
    Console = 4,
    /// <summary>Alertes, barre de raccourcis et barre de recherche.</summary>
    Alerts = 8,
    All = Widgets | Switch | Console | Alerts
}

/// <summary>Apparence de la barre de recherche (le moteur et les suggestions sont des préférences, pas de l'apparence).</summary>
public sealed class ProfileSearchBar
{
    public double BarOpacity { get; set; } = 0.85;
    public double BorderOpacity { get; set; } = 0.2;
    public double BarWidth { get; set; } = 420;
    public double BarHeight { get; set; } = 42;
    public double PopupOpacity { get; set; } = 0.96;
}

/// <summary>Alertes : ce qui est activé, les seuils, le son et la durée d'affichage (l'apparence est dans <see cref="ProfileSurfaces.Alerts"/>).</summary>
public sealed class ProfileAlerts
{
    public bool CpuEnabled { get; set; }
    public double CpuTemperature { get; set; } = 85;
    public bool GpuEnabled { get; set; }
    public double GpuTemperature { get; set; } = 83;
    public bool MouseEnabled { get; set; } = true;
    public double MousePercent { get; set; } = 20;
    public bool ClaudeSessionEnabled { get; set; } = true;
    public double ClaudeSessionPercent { get; set; } = 80;
    public bool ClaudeWeekEnabled { get; set; }
    public double ClaudeWeekPercent { get; set; } = 90;
    public bool AgendaEnabled { get; set; } = true;
    public bool SoundEnabled { get; set; } = true;
    public double DurationSeconds { get; set; } = 8;
}

/// <summary>Mode console : thème et affichages. Jamais la TV, l'audio, les raccourcis ni les clés (SteamGridDB, CheatSlips).</summary>
public sealed class ProfileConsole
{
    public string ThemeId { get; set; } = "nuit";
    public bool Covers3D { get; set; } = true;
    public bool ShowFps { get; set; }
    public bool UiSounds { get; set; } = true;
    public bool IntroEnabled { get; set; } = true;
}

/// <summary>
/// Pages de la Switch : disposition des éléments et apparence de chaque page, transitions. Les tuiles (applications, raccourcis) et les
/// affectations des Joy-Con sont des données de l'utilisateur : elles ne sont jamais enregistrées ni appliquées.
/// </summary>
public sealed class ProfileDeckExtras
{
    public DeckPageTransition PageTransition { get; set; } = DeckPageTransition.SlideFade;
    public int PageTransitionDuration { get; set; } = 240;
    public DeckTransitionEasing PageTransitionEasing { get; set; } = DeckTransitionEasing.Smooth;
    public List<DeckPage> Pages { get; set; } = new();
}

/// <summary>
/// Ce qu'un profil enregistre au-delà du thème, des modules, du dock et de l'écran Switch : réglages des modules (horloge, météo,
/// calendrier, Lune, Soleil, qualité de l'air, températures, réseau), barres de capteurs, barre de recherche, alertes, console et pages
/// de la Switch. Chaque bloc absent (profil d'une version plus ancienne) laisse le réglage correspondant inchangé.
///
/// JAMAIS dans un profil (données ou comptes) : jetons et mots de passe (OBS, Twitch, Voicemod, SteamGridDB, CheatSlips, Google TV),
/// agenda et abonnements aux agendas en ligne (adresses ICS secrètes), ville de la météo, prix de l'électricité, adresse du ping, tuiles et raccourcis, jeux, émulateurs, triches, plugins,
/// appareils audio, moteur de recherche, réglages de la TV et de la manette.
/// </summary>
public sealed class ProfileExtras
{
    public const int MaxListItems = 64, MaxPages = 32;

    public ExtraWidgetSettings? Widgets { get; set; }
    public SensorBarsSettings? SensorBars { get; set; }
    public ProfileSearchBar? SearchBar { get; set; }

    public ProfileAlerts? Alerts { get; set; }

    public ProfileConsole? Console { get; set; }
    public ProfileDeckExtras? Deck { get; set; }

    /// <summary>Adresse du ping par défaut : celle que le profil emporte (la vraie est propre à chaque PC).</summary>
    private static readonly string DefaultPingHost = new ExtraWidgetSettings().PingHost;

    /// <summary>Photographie la configuration (copie profonde, sans donnée personnelle).</summary>
    public static ProfileExtras Capture(AppConfig config)
    {
        var widgets = SettingsCopier.Clone(config.WidgetExtras);
        widgets.PingHost = DefaultPingHost;
        var deck = config.Deck;
        var pages = SettingsCopier.Clone(deck.Pages);
        foreach (var page in pages)
        {
            page.Apps = new();
            page.JoyCon = null;
        }
        return new ProfileExtras
        {
            Widgets = widgets,
            SensorBars = SettingsCopier.Clone(config.SensorBars),
            SearchBar = new ProfileSearchBar
            {
                BarOpacity = config.SearchBar.BarOpacity,
                BorderOpacity = config.SearchBar.BorderOpacity,
                BarWidth = config.SearchBar.BarWidth,
                BarHeight = config.SearchBar.BarHeight,
                PopupOpacity = config.SearchBar.PopupOpacity
            },
            Alerts = new ProfileAlerts
            {
                CpuEnabled = config.Alerts.CpuEnabled, CpuTemperature = config.Alerts.CpuTemperature,
                GpuEnabled = config.Alerts.GpuEnabled, GpuTemperature = config.Alerts.GpuTemperature,
                MouseEnabled = config.Alerts.MouseEnabled, MousePercent = config.Alerts.MousePercent,
                ClaudeSessionEnabled = config.Alerts.ClaudeSessionEnabled, ClaudeSessionPercent = config.Alerts.ClaudeSessionPercent,
                ClaudeWeekEnabled = config.Alerts.ClaudeWeekEnabled, ClaudeWeekPercent = config.Alerts.ClaudeWeekPercent,
                AgendaEnabled = config.Alerts.AgendaEnabled, SoundEnabled = config.Alerts.SoundEnabled,
                DurationSeconds = config.Alerts.DurationSeconds
            },
            Console = new ProfileConsole
            {
                ThemeId = config.Console.ThemeId,
                Covers3D = config.Console.Covers3D,
                ShowFps = config.Console.ShowFps,
                UiSounds = config.Console.UiSounds,
                IntroEnabled = config.Console.IntroEnabled
            },
            Deck = new ProfileDeckExtras
            {
                PageTransition = deck.PageTransition,
                PageTransitionDuration = deck.PageTransitionDuration,
                PageTransitionEasing = deck.PageTransitionEasing,
                Pages = pages
            }
        };
    }

    /// <summary>Remplace les valeurs absentes ou hors plage (fichier édité à la main, profil importé). Aucune donnée personnelle ne peut y entrer.</summary>
    public void Normalize()
    {
        if (Widgets is { } widgets)
        {
            widgets.PingHost = DefaultPingHost;
            widgets.TemperatureSeries ??= new();
            widgets.TemperatureSeries.RemoveAll(s => s is null || string.IsNullOrWhiteSpace(s.Source));
            if (widgets.TemperatureSeries.Count > MaxListItems) widgets.TemperatureSeries.RemoveRange(MaxListItems, widgets.TemperatureSeries.Count - MaxListItems);
            foreach (var serie in widgets.TemperatureSeries)
            {
                serie.Label ??= "";
                if (string.IsNullOrWhiteSpace(serie.Color)) serie.Color = "#FF00E0FF";
            }
            if (!double.IsFinite(widgets.TempLineThickness) || widgets.TempLineThickness <= 0) widgets.TempLineThickness = 2;
            if (!double.IsFinite(widgets.TempMin)) widgets.TempMin = 20;
            if (!double.IsFinite(widgets.TempMax)) widgets.TempMax = 100;
            if (widgets.TempMax <= widgets.TempMin) { widgets.TempMin = 20; widgets.TempMax = 100; }
        }

        if (SensorBars is { } bars)
        {
            bars.Items ??= new();
            bars.Items.RemoveAll(i => i is null);
            if (bars.Items.Count > MaxListItems) bars.Items.RemoveRange(MaxListItems, bars.Items.Count - MaxListItems);
            foreach (var item in bars.Items)
            {
                item.SensorId ??= "";
                item.Label ??= "";
                if (string.IsNullOrWhiteSpace(item.Color)) item.Color = "#FF00E0FF";
                if (!double.IsFinite(item.Max) || item.Max < 0) item.Max = 0;
            }
            if (bars.Style is not ("Solid" or "Segments" or "Gradient")) bars.Style = "Segments";
            if (bars.Orientation is not ("Horizontal" or "Vertical")) bars.Orientation = "Horizontal";
            if (string.IsNullOrWhiteSpace(bars.AlertColor)) bars.AlertColor = "#FFFF3B30";
        }

        if (SearchBar is { } search)
        {
            search.BarOpacity = Bounded(search.BarOpacity, 0, 1, 0.85);
            search.BorderOpacity = Bounded(search.BorderOpacity, 0, 1, 0.2);
            search.BarWidth = Bounded(search.BarWidth, 240, 1200, 420);
            search.BarHeight = Bounded(search.BarHeight, 28, 90, 42);
            search.PopupOpacity = Bounded(search.PopupOpacity, 0, 1, 0.96);
        }

        if (Alerts is { } alerts)
        {
            alerts.CpuTemperature = Bounded(alerts.CpuTemperature, 30, 130, 85);
            alerts.GpuTemperature = Bounded(alerts.GpuTemperature, 30, 130, 83);
            alerts.MousePercent = Bounded(alerts.MousePercent, 1, 100, 20);
            alerts.ClaudeSessionPercent = Bounded(alerts.ClaudeSessionPercent, 1, 100, 80);
            alerts.ClaudeWeekPercent = Bounded(alerts.ClaudeWeekPercent, 1, 100, 90);
            alerts.DurationSeconds = Bounded(alerts.DurationSeconds, 1, 60, 8);
        }

        if (Console is { } console)
            console.ThemeId = global::Oxyn.ConsoleMode.ConsoleThemes.Find(console.ThemeId).Id;

        if (Deck is { } deck)
        {
            if (!Enum.IsDefined(deck.PageTransition)) deck.PageTransition = DeckPageTransition.SlideFade;
            deck.PageTransitionDuration = Math.Clamp(deck.PageTransitionDuration, 100, 1000);
            if (!Enum.IsDefined(deck.PageTransitionEasing)) deck.PageTransitionEasing = DeckTransitionEasing.Smooth;
            deck.Pages ??= new();
            deck.Pages.RemoveAll(p => p is null);
            if (deck.Pages.Count > MaxPages) deck.Pages.RemoveRange(MaxPages, deck.Pages.Count - MaxPages);
            foreach (var page in deck.Pages)
            {
                // Données de l'utilisateur : jamais reprises d'un profil, même si un fichier modifié à la main en contient.
                page.Apps = new();
                page.JoyCon = null;
                page.Name = string.IsNullOrWhiteSpace(page.Name) ? "Page" : page.Name.Trim();
                if (page.Name.Length > 60) page.Name = page.Name[..60];
                page.Elements ??= new();
                page.Elements.RemoveAll(e => e is null || string.IsNullOrWhiteSpace(e.Id) || e.Id is "shortcuts" or "searchbar");
                if (page.Elements.Count > MaxListItems) page.Elements.RemoveRange(MaxListItems, page.Elements.Count - MaxListItems);
                foreach (var element in page.Elements)
                {
                    if (!double.IsFinite(element.X)) element.X = 0;
                    if (!double.IsFinite(element.Y)) element.Y = 0;
                    if (!double.IsFinite(element.Width) || element.Width <= 0) element.Width = 300;
                    if (!double.IsFinite(element.Height) || element.Height <= 0) element.Height = 180;
                    if (element.Scale is { } scale && (!double.IsFinite(scale) || scale <= 0)) element.Scale = null;
                }
                page.OwnLook = true;
                page.ClampLook();
            }
        }
    }

    private static double Bounded(double value, double min, double max, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    // ---------- Application ----------

    /// <summary>Applique les blocs de la partie <see cref="ProfileParts.Widgets"/> (sur place : les abonnés des instances restent prévenus).</summary>
    internal void ApplyWidgets(AppConfig config)
    {
        if (Widgets is { } widgets)
        {
            // Propres à ce PC : l'adresse mesurée par le ping, et la version de migration de l'horloge.
            var pingHost = config.WidgetExtras.PingHost;
            var clockVersion = config.WidgetExtras.ClockVersion;
            SettingsCopier.CopyInto(widgets, config.WidgetExtras);
            config.WidgetExtras.PingHost = pingHost;
            config.WidgetExtras.ClockVersion = clockVersion;
        }
        if (SensorBars is { } bars) SettingsCopier.CopyInto(bars, config.SensorBars);
    }

    /// <summary>Applique les blocs de la partie <see cref="ProfileParts.Alerts"/> : alertes et barre de recherche.</summary>
    internal void ApplyAlerts(AppConfig config)
    {
        if (SearchBar is { } search)
        {
            var target = config.SearchBar;
            target.BarOpacity = search.BarOpacity;
            target.BorderOpacity = search.BorderOpacity;
            target.BarWidth = search.BarWidth;
            target.BarHeight = search.BarHeight;
            target.PopupOpacity = search.PopupOpacity;
        }
        if (Alerts is { } a)
        {
            var t = config.Alerts;
            t.CpuEnabled = a.CpuEnabled; t.CpuTemperature = a.CpuTemperature;
            t.GpuEnabled = a.GpuEnabled; t.GpuTemperature = a.GpuTemperature;
            t.MouseEnabled = a.MouseEnabled; t.MousePercent = a.MousePercent;
            t.ClaudeSessionEnabled = a.ClaudeSessionEnabled; t.ClaudeSessionPercent = a.ClaudeSessionPercent;
            t.ClaudeWeekEnabled = a.ClaudeWeekEnabled; t.ClaudeWeekPercent = a.ClaudeWeekPercent;
            t.AgendaEnabled = a.AgendaEnabled; t.SoundEnabled = a.SoundEnabled;
            t.DurationSeconds = a.DurationSeconds;
        }
    }

    /// <summary>Applique le bloc de la partie <see cref="ProfileParts.Console"/>.</summary>
    internal void ApplyConsole(AppConfig config)
    {
        if (Console is not { } c) return;
        config.Console.ThemeId = c.ThemeId;
        config.Console.Covers3D = c.Covers3D;
        config.Console.ShowFps = c.ShowFps;
        config.Console.UiSounds = c.UiSounds;
        config.Console.IntroEnabled = c.IntroEnabled;
    }

    /// <summary>
    /// Applique le bloc de la partie <see cref="ProfileParts.Switch"/>. Les pages sont reprises dans l'ordre : une page existante garde son
    /// identifiant et ses tuiles, une page en plus est créée (sans tuile), une page de la configuration au-delà de celles du profil reste telle quelle.
    /// </summary>
    internal void ApplyDeck(AppConfig config)
    {
        if (Deck is not { } d) return;
        var deck = config.Deck;
        deck.PageTransition = d.PageTransition;
        deck.PageTransitionDuration = d.PageTransitionDuration;
        deck.PageTransitionEasing = d.PageTransitionEasing;
        for (var i = 0; i < d.Pages.Count; i++)
        {
            var source = d.Pages[i];
            DeckPage target;
            if (i < deck.Pages.Count) target = deck.Pages[i];
            else
            {
                target = new DeckPage();
                if (!string.IsNullOrWhiteSpace(source.Id) && deck.Pages.All(p => p.Id != source.Id)) target.Id = source.Id;
                deck.Pages.Add(target);
            }
            target.Name = source.Name;
            target.AppsColumns = source.AppsColumns;
            target.CopyLookFrom(source);
            target.OwnLook = true;
            target.Elements = SettingsCopier.Clone(source.Elements);
            target.ClampLook();
        }
        deck.CurrentPage = Math.Clamp(deck.CurrentPage, 0, Math.Max(0, deck.Pages.Count - 1));
    }
}
