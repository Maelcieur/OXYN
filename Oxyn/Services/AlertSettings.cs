using System.ComponentModel;
using System.Text.Json.Serialization;
using Oxyn.Services.Styling;

namespace Oxyn.Services;

/// <summary>Alertes : chacune s'active à part, avec son seuil. Liées à la page Alertes des Paramètres.</summary>
public sealed class AlertSettings : ObservableSettings
{
    private bool _cpuEnabled;
    private double _cpuTemperature = 85;
    private bool _gpuEnabled;
    private double _gpuTemperature = 83;
    private bool _mouseEnabled = true;
    private double _mousePercent = 20;
    private bool _claudeSessionEnabled = true;
    private double _claudeSessionPercent = 80;
    private bool _claudeWeekEnabled;
    private double _claudeWeekPercent = 90;
    private bool _soundEnabled = true;
    private bool _agendaEnabled = true;
    private double _durationSeconds = 8;

    /// <summary>Température du processeur (°C) à partir de laquelle prévenir.</summary>
    public bool CpuEnabled { get => _cpuEnabled; set => Set(ref _cpuEnabled, value); }
    public double CpuTemperature { get => _cpuTemperature; set => Set(ref _cpuTemperature, value); }

    /// <summary>Température de la carte graphique (°C) à partir de laquelle prévenir.</summary>
    public bool GpuEnabled { get => _gpuEnabled; set => Set(ref _gpuEnabled, value); }
    public double GpuTemperature { get => _gpuTemperature; set => Set(ref _gpuTemperature, value); }

    /// <summary>Batterie de la souris (%) en dessous de laquelle prévenir (jamais pendant la charge).</summary>
    public bool MouseEnabled { get => _mouseEnabled; set => Set(ref _mouseEnabled, value); }
    public double MousePercent { get => _mousePercent; set => Set(ref _mousePercent, value); }

    /// <summary>Quota Claude de la session de 5 h (%) à partir duquel prévenir.</summary>
    public bool ClaudeSessionEnabled { get => _claudeSessionEnabled; set => Set(ref _claudeSessionEnabled, value); }
    public double ClaudeSessionPercent { get => _claudeSessionPercent; set => Set(ref _claudeSessionPercent, value); }

    /// <summary>Quota Claude de la semaine (%) à partir duquel prévenir.</summary>
    public bool ClaudeWeekEnabled { get => _claudeWeekEnabled; set => Set(ref _claudeWeekEnabled, value); }
    public double ClaudeWeekPercent { get => _claudeWeekPercent; set => Set(ref _claudeWeekPercent, value); }

    /// <summary>Rappels des événements de l'agenda (module Calendrier) : une alerte à l'heure choisie pour chaque rendez-vous qui en a un.</summary>
    public bool AgendaEnabled { get => _agendaEnabled; set => Set(ref _agendaEnabled, value); }

    public bool SoundEnabled { get => _soundEnabled; set => Set(ref _soundEnabled, value); }

    /// <summary>Durée d'affichage d'une alerte avant qu'elle disparaisse seule (secondes).</summary>
    public double DurationSeconds { get => _durationSeconds; set => Set(ref _durationSeconds, value); }

    public bool AnyClaude => ClaudeSessionEnabled || ClaudeWeekEnabled;

    // ---------- Apparence ----------

    private ModuleAppearance _look = new();

    /// <summary>
    /// Apparence des alertes, en cascade (thème, puis valeurs propres des alertes) : carte, accent, textes, arrondi, contour, halo,
    /// position et taille, par les clés <c>alert.*</c> du catalogue. Clairsemé : une clé absente suit le thème.
    /// </summary>
    public ModuleAppearance Look
    {
        get => _look;
        set
        {
            value ??= new ModuleAppearance();
            if (ReferenceEquals(_look, value)) return;
            _look.PropertyChanged -= OnLookChanged;
            _look = value;
            _look.PropertyChanged += OnLookChanged;
            Raise(nameof(Look));
        }
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e) => Raise(nameof(Look));

    public AlertSettings() => _look.PropertyChanged += OnLookChanged;

    /// <summary>Apparence effective des alertes d'après le thème global.</summary>
    public AlertLook ResolveLook(StyleValues theme) => AlertLook.Resolve(theme, Look);

    /// <summary>Apparence effective d'après le thème global lié par la configuration (<see cref="ThemeSource"/>).</summary>
    public AlertLook ResolveLook() => AlertLook.Resolve(ThemeSource, Look);

    private StyleValues? _themeSource;

    /// <summary>Thème global dont les alertes suivent les valeurs non modifiées ; posé par la configuration (celui de <c>AppConfig.Style</c>).</summary>
    [JsonIgnore]
    public StyleValues ThemeSource
    {
        get => _themeSource ??= StyleAdapters.CreateDefault();
        set => _themeSource = value;
    }

    // Anciens réglages d'apparence (séparés du thème) : lus une dernière fois par la migration, qui les range dans Look, puis vidés.
    [JsonPropertyName("BackgroundColor"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LegacyBackgroundColor { get; set; }
    [JsonPropertyName("BackgroundOpacity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LegacyBackgroundOpacity { get; set; }
    [JsonPropertyName("CornerRadius"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LegacyCornerRadius { get; set; }
    [JsonPropertyName("AutoAccent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? LegacyAutoAccent { get; set; }
    [JsonPropertyName("AccentColor"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LegacyAccentColor { get; set; }
    [JsonPropertyName("ShowBorder"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? LegacyShowBorder { get; set; }
    [JsonPropertyName("ShowGlow"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? LegacyShowGlow { get; set; }
    [JsonPropertyName("Position"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LegacyPosition { get; set; }
    [JsonPropertyName("Scale"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LegacyScale { get; set; }

    /// <summary>
    /// Range les anciens réglages d'apparence dans <see cref="Look"/> en gardant exactement le rendu d'avant : les valeurs qui suivent
    /// désormais le thème sont figées, les textes aussi (ils étaient en dur). Renvoie vrai si quelque chose a été migré.
    /// </summary>
    public bool MigrateLook()
    {
        var any = LegacyBackgroundColor is not null || LegacyBackgroundOpacity is not null || LegacyCornerRadius is not null
                  || LegacyAutoAccent is not null || LegacyAccentColor is not null || LegacyShowBorder is not null
                  || LegacyShowGlow is not null || LegacyPosition is not null || LegacyScale is not null;
        if (!any) return false;
        var style = Look.Style;
        void Pin(string key, object? value)
        {
            if (value is not null) style.Set(key, value);
        }
        // Valeurs qui suivent le thème : figées pour ne pas changer d'aspect. Les anciens défauts sont rétablis si le champ manquait.
        Pin("alert.color", LegacyBackgroundColor ?? "#FF1A1C27");
        Pin("alert.cornerRadius", Math.Clamp(LegacyCornerRadius ?? 18, 0, 36));
        Pin("alert.accent", LegacyAccentColor ?? "#FF00E0FF");
        Pin("alert.text", "#FFF2F3F7");
        Pin("alert.subText", "#FF9A9DB2");
        if (LegacyBackgroundOpacity is { } opacity) Pin("alert.opacity", double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : 0.96);
        if (LegacyAutoAccent is { } auto) Pin("alert.autoAccent", auto);
        if (LegacyShowBorder is { } border) Pin("alert.border", border);
        if (LegacyShowGlow is { } glow) Pin("alert.glow", glow);
        if (LegacyPosition is "BottomRight" or "TopRight" or "BottomLeft" or "TopLeft") Pin("alert.position", LegacyPosition);
        if (LegacyScale is { } scale) Pin("alert.scale", double.IsFinite(scale) ? Math.Clamp(scale, 0.7, 1.5) : 1);
        LegacyBackgroundColor = LegacyAccentColor = LegacyPosition = null;
        LegacyBackgroundOpacity = LegacyCornerRadius = LegacyScale = null;
        LegacyAutoAccent = LegacyShowBorder = LegacyShowGlow = null;
        return true;
    }

    /// <summary>Remet l'apparence d'origine : les alertes suivent entièrement le thème.</summary>
    public void ResetLook() => Look.Style.ClearAll();
}

/// <summary>Apparence effective des alertes (thème, puis valeurs propres des alertes) : ce que lit <c>AlertToast</c>.</summary>
public sealed record AlertLook(string Color, double Opacity, double CornerRadius, bool AutoAccent, string Accent, string Text, string SubText,
    bool Border, bool Glow, string Position, double Scale)
{
    public static AlertLook Resolve(StyleValues theme, ModuleAppearance? look)
    {
        var r = new StyleResolver(theme);
        return new AlertLook(
            r.Get<string>("alert.color", look), r.Get<double>("alert.opacity", look), r.Get<double>("alert.cornerRadius", look),
            r.Get<bool>("alert.autoAccent", look), r.Get<string>("alert.accent", look), r.Get<string>("alert.text", look),
            r.Get<string>("alert.subText", look), r.Get<bool>("alert.border", look), r.Get<bool>("alert.glow", look),
            r.Get<string>("alert.position", look), r.Get<double>("alert.scale", look));
    }
}

/// <summary>Couleur d'accent et symbole d'une alerte : celles de la bulle.</summary>
public static class AlertAccent
{
    /// <summary>Couleurs selon le type d'alerte (rouge dès qu'elle est critique), ou couleur choisie dans les réglages.</summary>
    public static (System.Windows.Media.Color Start, System.Windows.Media.Color End) Of(Alert alert, AlertLook look)
    {
        System.Windows.Media.Color Rgb(byte r, byte g, byte b) => System.Windows.Media.Color.FromRgb(r, g, b);
        if (!look.AutoAccent)
        {
            var c = ThemeService.Parse(look.Accent, Rgb(0x00, 0xE0, 0xFF));
            return (c, Rgb((byte)Math.Min(255, c.R + 60), (byte)Math.Min(255, c.G + 60), (byte)Math.Min(255, c.B + 60)));
        }
        if (alert.Critical) return (Rgb(0xFF, 0x3B, 0x5C), Rgb(0xFF, 0x8A, 0x3D));
        return alert.Kind switch
        {
            AlertKind.CpuTemperature or AlertKind.GpuTemperature => (Rgb(0xFF, 0x8A, 0x00), Rgb(0xFF, 0xC8, 0x3D)),
            AlertKind.MouseBattery => (Rgb(0xFF, 0xB0, 0x20), Rgb(0xF5, 0xE0, 0x4C)),
            AlertKind.Agenda => (Rgb(0x5B, 0x8D, 0xEF), Rgb(0x4C, 0xC9, 0xF0)),
            _ => (Rgb(0xA7, 0x7B, 0xFF), Rgb(0x5C, 0xC8, 0xFF))
        };
    }

    public static string GlyphOf(AlertKind kind) => kind switch
    {
        AlertKind.CpuTemperature or AlertKind.GpuTemperature => "\uE9CA", // thermomètre
        AlertKind.MouseBattery => "\uE850", // batterie vide
        AlertKind.Agenda => "\uE787", // calendrier
        _ => "\uE7BA" // avertissement
    };
}
