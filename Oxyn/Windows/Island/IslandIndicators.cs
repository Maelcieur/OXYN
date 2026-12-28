using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Services;
using Oxyn.Widgets;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

/// <summary>Un indicateur de l'île repliée : icône et valeur courte, remis à jour à chaque mesure ; caché quand il n'a rien à dire.</summary>
internal sealed class IslandIndicator : StackPanel
{
    private const int LowBattery = 15;

    private readonly string _id;
    private readonly IIslandHost _host;
    private readonly IslandTimer _timer;
    private readonly TextBlock _text;
    private readonly TextBlock? _glyph;
    private readonly WeatherIcon? _weather;
    private readonly IslandCover? _cover;
    private readonly IslandSpectrum? _spectrum;
    /// <summary>Texte invisible le plus large attendu : il garde la place, l'île ne bouge pas quand une valeur change de longueur.</summary>
    private readonly TextBlock _reserve;
    private readonly Grid _value = new() { VerticalAlignment = VerticalAlignment.Center };

    public IslandIndicator(string id, IIslandHost host, IslandTimer timer, double height)
    {
        (_id, _host, _timer) = (id, host, timer);
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        // Données : toutes petites, comme les icônes d'outils ; heure, titre et date un peu plus grands.
        var main = id is "time" or "date" or "media" or "event";
        var size = Math.Clamp(height * (main ? 0.38 : 0.32) * (id == "time" ? 1 : host.Config.DynamicIsland.IndicatorScale), 9, 24);
        _text = new TextBlock
        {
            FontSize = id == "time" ? size + 1 : size, VerticalAlignment = VerticalAlignment.Center, FontWeight = id == "time" ? FontWeights.SemiBold : FontWeights.Medium,
            MaxWidth = id is "media" or "event" or "output" ? 170 : 260, TextTrimming = TextTrimming.CharacterEllipsis
        };
        // Chiffres de même largeur : l'île ne tremble pas à chaque seconde.
        System.Windows.Documents.Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        // Titre : place fixe, la barre ne change pas de largeur à chaque morceau.
        if (id == "media") _text.Width = Math.Min(170, size * 11);
        _reserve = new TextBlock { FontSize = _text.FontSize, FontWeight = _text.FontWeight, Height = 0, Visibility = Visibility.Hidden, IsHitTestVisible = false };
        System.Windows.Documents.Typography.SetNumeralAlignment(_reserve, FontNumeralAlignment.Tabular);
        _value.Children.Add(_reserve);
        _value.Children.Add(_text);
        _text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        if (id is "media" or "cover") Children.Add(_cover = new IslandCover(host, height - 12));
        else if (id == "visualizer") Children.Add(_spectrum = new IslandSpectrum(host, height));
        else if (id == "weather") Children.Add(_weather = new WeatherIcon { Width = size * 1.6, Height = size * 1.6, Animated = false, VerticalAlignment = VerticalAlignment.Center });
        else if (id is not ("time" or "date"))
        {
            _glyph = IslandUi.Glyph(IslandCatalog.Indicators.FirstOrDefault(i => i.Id == id)?.Glyph ?? "\uE9D9", size);
            Children.Add(_glyph);
        }
        if (id is not ("cover" or "visualizer"))
        {
            if (Children.Count > 0) _value.Margin = new Thickness(main ? 6 : 4, 0, 0, 0);
            Children.Add(_value);
        }
        ToolTip = IslandCatalog.Indicators.FirstOrDefault(i => i.Id == id)?.Label;
        Refresh();
    }

    private bool _low;

    /// <summary>Batterie presque vide : icône et valeur en orange.</summary>
    private void MarkLow(bool low)
    {
        if (_low == low) return;
        _low = low;
        foreach (var part in new[] { _text, _glyph })
        {
            if (part is null) continue;
            if (low) part.Foreground = Brushes.Orange; else part.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        }
    }

    public void Refresh()
    {
        var text = Text();
        Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is not null && _text.Text != text)
        {
            _text.Text = text;
            _value.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var widest = Widest(text);
            if (_reserve.Text != widest) _reserve.Text = widest;
        }
        _cover?.Refresh();
        _spectrum?.Refresh();
    }

    /// <summary>Textes les plus larges que cette valeur peut prendre (un par ligne) ; vide : la place suit le texte.</summary>
    private string Widest(string text)
    {
        var charging = text.EndsWith('+') ? " +" : "";
        switch (_id)
        {
            case "time" or "date" or "media" or "event" or "output" or "mic": return "";
            case "weather": return "00°";
            case "volume": return "100 %\nMuet";
            case "mouse" or "battery": return "100 %" + charging;
            case "pad": return string.Join(" · ", text.Split(" · ").Select(p => p.EndsWith('+') ? "100 % +" : "100 %"));
            case "timer": return text.Length > 5 ? "0:00:00" : "00:00";
        }
        if (IslandCatalog.SensorOf(_id) is not { } sensor || !_host.Sensors.TryGetValue(sensor, out var reading)) return "";
        return reading.Unit switch
        {
            "%" => "100 %",
            "°C" => "100°",
            "Mo/s" => "000 Mo/s",
            "MHz" or "tr/min" => $"0000 {reading.Unit}",
            "W" or "FPS" or "ms" => $"000 {reading.Unit}",
            _ => $"0000,0 {reading.Unit}"
        };
    }

    /// <summary>Valeur affichée ; vide : icône seule ; null : indicateur caché.</summary>
    private string? Text()
    {
        var system = _host.System;
        switch (_id)
        {
            case "time": return DateTime.Now.ToString("HH:mm", AgendaFormat.Fr);
            case "date": return DateTime.Now.ToString("ddd d MMM", AgendaFormat.Fr);
            case "media": return _host.Playing is { HasSession: true } playing ? playing.Title : null;
            case "cover" or "visualizer": return _host.Playing is { HasSession: true } ? "" : null;
            case "weather":
                if (_host.CurrentWeather is not { } weather || _weather is null) return null;
                _weather.Kind = WeatherService.Kind(weather.Code);
                _weather.IsDay = weather.IsDay;
                return $"{Math.Round(weather.Temperature)}°";
            case "mouse":
                if (_host.MouseBattery is not { } mouse) return null;
                MarkLow(!mouse.Charging && mouse.Percent <= LowBattery);
                return $"{mouse.Percent} %{(mouse.Charging ? " +" : "")}";
            case "pad":
                // Icône seule : manette branchée en USB ou qui n'annonce pas sa batterie.
                if (_host.Pads is not { Count: > 0 } pads) return null;
                var known = pads.Where(p => p.BatteryPercent >= 0).ToList();
                MarkLow(known.Any(p => !p.Charging && !p.Wired && p.BatteryPercent <= LowBattery));
                return string.Join(" · ", known.Select(p => $"{p.BatteryPercent} %{(p.Charging ? " +" : "")}"));
            case "battery":
                var power = global::System.Windows.Forms.SystemInformation.PowerStatus;
                if (power.BatteryLifePercent > 1 || power.BatteryChargeStatus.HasFlag(global::System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)) return null;
                return $"{Math.Round(power.BatteryLifePercent * 100)} %{(power.PowerLineStatus == global::System.Windows.Forms.PowerLineStatus.Online ? " +" : "")}";
            case "volume":
                if (system.Volume is not { } volume) return null;
                _glyph!.Text = IslandUi.VolumeGlyph(volume, system.Muted);
                return system.Muted ? "Muet" : $"{volume} %";
            case "output": return system.OutputName.Length > 0 ? IslandUi.ShortDevice(_host.Config, system.OutputName) : null;
            case "wifi": return OnOff(system.WifiOn);
            case "bluetooth": return OnOff(system.BluetoothOn);
            case "mic": return system.MicMuted is { } muted ? (muted ? "Coupé" : "") : null;
            case "event": return _host.NextEvent is { } next ? $"{AgendaFormat.UpcomingWhen(next, DateTime.Today)} {next.Title}" : null;
            case "timer": return _timer.Active ? _timer.Text : null;
            default:
                return IslandCatalog.SensorOf(_id) is { } sensor && _host.Sensors.TryGetValue(sensor, out var reading) ? IslandUi.Reading(reading) : null;
        }

        string? OnOff(bool? on)
        {
            if (on is null) return null;
            _glyph!.Opacity = on.Value ? 1 : 0.4;
            return "";
        }
    }

    /// <summary>Indicateur réellement montré ou non : le disque et le visualiseur ne tournent que s'ils se voient.</summary>
    public void SetSpinning(bool on)
    {
        _cover?.SetSpinning(on);
        _spectrum?.SetRunning(on);
    }
}

/// <summary>Petit visualiseur en miroir : écoute la sortie audio seulement quand il est visible et qu'un morceau joue.</summary>
internal sealed class IslandSpectrum : Border
{
    private const int BarCount = 12;

    private readonly IIslandHost _host;
    private readonly SpectrumVisualizer _bars = new() { Mode = "Mirror", GlowEnabled = false, PeaksEnabled = false };
    private readonly System.Windows.Threading.DispatcherTimer _frames = new(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly double[] _silence = new double[BarCount];
    private AudioSpectrumService? _audio;
    private bool _running, _capturing;
    private DateTime _deviceCheckAt;

    public IslandSpectrum(IIslandHost host, double height)
    {
        _host = host;
        Child = _bars;
        VerticalAlignment = VerticalAlignment.Center;
        (Width, Height) = (BarCount * 4, Math.Max(12, height - 14));
        _bars.SetResourceReference(SpectrumVisualizer.StartColorProperty, "GaugeStartColor");
        _bars.SetResourceReference(SpectrumVisualizer.EndColorProperty, "GaugeEndColor");
        _bars.Push(_silence);
        _frames.Tick += (_, _) => OnFrame();
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => { Capture(false); _frames.Stop(); };
    }

    public void SetRunning(bool on)
    {
        _running = on;
        Refresh();
    }

    public void Refresh()
    {
        Capture(_running && IsLoaded && _host.Playing is { IsPlaying: true });
        if (!_running || !IsLoaded) _frames.Stop();
    }

    private void Capture(bool on)
    {
        if (on == _capturing) return;
        _capturing = on;
        if (on)
        {
            (_audio ??= new AudioSpectrumService()).Start();
            _deviceCheckAt = DateTime.UtcNow.AddSeconds(3);
            _frames.Start();
        }
        else _audio?.Stop(); // les images continuent le temps que les barres retombent
    }

    private void OnFrame()
    {
        if (_capturing && DateTime.UtcNow >= _deviceCheckAt)
        {
            _deviceCheckAt = DateTime.UtcNow.AddSeconds(3);
            _audio!.FollowDefaultDevice();
        }
        var bands = _capturing ? _audio!.ComputeBands(BarCount, 1) : _silence;
        if (_bars.IsActive || bands.Any(b => b > 0.002)) _bars.Push(bands);
        else if (!_capturing) _frames.Stop();
    }
}

/// <summary>Petite pochette de l'île repliée, dans les formes du module « Lecture en cours » (disque, carré, vinyle, pochette et disque).</summary>
internal sealed class IslandCover : Grid
{
    private readonly IIslandHost _host;
    private readonly double _size;
    private readonly SpinDisc _disc = new();
    private string _layout = "", _corners = "";
    private bool _visible = true;
    private BitmapImage? _image;

    public IslandCover(IIslandHost host, double size)
    {
        (_host, _size) = (host, Math.Max(12, size));
        VerticalAlignment = VerticalAlignment.Center;
        Unloaded += (_, _) => _disc.Stop();
    }

    public void SetSpinning(bool on)
    {
        _visible = on;
        Refresh();
    }

    public void Refresh()
    {
        var look = _host.Config.Modules.TryGetValue("media", out var media) ? MediaLook.From(media) : MediaLook.From(new ModuleAppearance());
        var layout = _host.Config.DynamicIsland.CoverStyle is var style && style == IslandSettings.SameAsWidget ? look.Layout : style;
        var image = _host.Playing?.Thumbnail;
        if (layout != _layout || look.CoverCorners != _corners || !ReferenceEquals(image, _image))
        {
            (_layout, _corners, _image) = (layout, look.CoverCorners, image);
            Build();
        }
        _disc.Update(_visible && look.Spin && _host.Playing is { IsPlaying: true } && _host.Config.Theme.AnimationsEnabled);
    }

    private void Build()
    {
        Children.Clear();
        ImageBrush Brush() => _image is null ? new ImageBrush() : new ImageBrush(_image) { Stretch = Stretch.UniformToFill };
        var radius = MediaCoverCorners.RadiusOf(_corners, _size, _size * 0.22);
        RotateTransform? spin = null;
        var cover = _layout switch
        {
            "Banner" => MediaCovers.SquareCover(_size, radius, Brush),
            "Vinyl" => MediaCovers.Vinyl(_size, Brush, out spin),
            "Sleeve" => MediaCovers.Sleeve(_size, _size * 0.9, _size * 0.45, radius, Brush, out spin),
            _ => MediaCovers.RoundDisc(_size, Brush, out spin)
        };
        // L'ombre de « Pochette et disque » est prévue pour un grand format : ici elle salirait le bord.
        if (cover is Grid { Children: [_, Border shadowed] }) shadowed.Effect = null;
        _disc.Attach(spin, 6);
        Children.Add(cover);
    }
}

/// <summary>Petites pièces communes de l'île.</summary>
internal static class IslandUi
{
    private static readonly FontFamily Symbols = new(ShortcutIcons.SymbolFont);

    public static TextBlock Glyph(string glyph, double size, string brush = "TextBrush")
    {
        var text = new TextBlock
        {
            Text = glyph, FontFamily = Symbols, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return text;
    }

    public static TextBlock Label(string text, double size, bool sub = false, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, sub ? "SubTextBrush" : "TextBrush");
        return block;
    }

    /// <summary>Zone cliquable arrondie, éclairée au survol.</summary>
    public static Border Pressable(UIElement child, double radius, string tip, Action click, bool filled = false)
    {
        var border = new Border { Child = child, CornerRadius = new CornerRadius(radius), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip };
        void Rest()
        {
            if (filled) border.SetResourceReference(Border.BackgroundProperty, "ButtonBrush");
            else border.Background = Brushes.Transparent;
        }
        Rest();
        border.MouseEnter += (_, _) => { if (filled) border.Opacity = 0.8; else border.SetResourceReference(Border.BackgroundProperty, "ButtonBrush"); };
        border.MouseLeave += (_, _) => { border.Opacity = 1; Rest(); };
        border.MouseLeftButtonDown += (_, e) => e.Handled = true;
        border.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return border;
    }

    /// <summary>Grille d'icônes sous <paramref name="target"/> pour l'onglet d'une page.</summary>
    public static System.Windows.Controls.Primitives.Popup PickIcon(UIElement target, string? current, Action<IslandCatalog.PageIcon> chosen)
    {
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4, AllowsTransparency = true
        };
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 8 };
        foreach (var icon in IslandCatalog.PageIcons)
        {
            var glyph = new TextBlock { Text = icon.Glyph, FontFamily = Symbols, FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var rest = new SolidColorBrush(Color.FromArgb((byte)(icon.Glyph == current ? 0x40 : 0), 0x5B, 0x8D, 0xEF));
            var cell = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Background = rest, Child = glyph, ToolTip = icon.Name, Cursor = System.Windows.Input.Cursors.Hand };
            System.Windows.Automation.AutomationProperties.SetName(cell, icon.Name);
            cell.MouseEnter += (_, _) => cell.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            cell.MouseLeave += (_, _) => cell.Background = rest;
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                popup.IsOpen = false;
                ClosePanel();
                chosen(icon);
            };
            grid.Children.Add(cell);
        }
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x26)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3B, 0x45)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Child = grid
        };
        return ShowPanel(popup);
    }

    /// <summary>
    /// Panneau d'éléments rangés par catégorie sous <paramref name="target"/> : un clic ajoute ou retire (coche), le panneau reste ouvert.
    /// <paramref name="zones"/> : choix facultatif, en haut, de la liste modifiée.
    /// </summary>
    public static System.Windows.Controls.Primitives.Popup PickItems(UIElement target, Func<IEnumerable<(string Title, IEnumerable<IslandItem> Items)>> sections,
        Func<string, bool> selected, Action<IslandItem> toggle, IReadOnlyList<string>? zones = null, Action<int>? zoneChosen = null,
        (string Text, Func<bool> IsOn, Action Click)? option = null)
    {
        static SolidColorBrush Tint(byte alpha) => new(Color.FromArgb(alpha, 0x5B, 0x8D, 0xEF));
        var muted = new SolidColorBrush(Color.FromRgb(0x9A, 0x9D, 0xAC));
        var list = new StackPanel();
        var refreshers = new List<Action>();

        Border Cell(string text, string? glyph, Func<bool> isOn, Action click)
        {
            var label = new TextBlock { Text = text, FontSize = 12.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var row = new DockPanel { Margin = new Thickness(9, 0, 9, 0) };
            var check = new TextBlock { Text = "\uE73E", FontFamily = Symbols, FontSize = 11, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            if (glyph is not null)
            {
                DockPanel.SetDock(check, Dock.Right);
                row.Children.Add(check);
                row.Children.Add(new TextBlock { Text = glyph, FontFamily = Symbols, FontSize = 14, Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) });
            }
            row.Children.Add(label);
            var cell = new Border { Height = 32, CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Child = row, ToolTip = text, Cursor = System.Windows.Input.Cursors.Hand };
            System.Windows.Automation.AutomationProperties.SetName(cell, text);
            void Rest()
            {
                var on = isOn();
                check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                cell.Background = on ? Tint(0x55) : new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
            }
            Rest();
            refreshers.Add(Rest);
            cell.MouseEnter += (_, _) => cell.Background = isOn() ? Tint(0x77) : new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
            cell.MouseLeave += (_, _) => Rest();
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                click();
                foreach (var refresh in refreshers) refresh();
            };
            return cell;
        }

        foreach (var (title, items) in sections())
        {
            list.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = muted, Margin = new Thickness(4, 8, 0, 4) });
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var item in items) grid.Children.Add(Cell(item.Label, item.Glyph, () => selected(item.Id), () => toggle(item)));
            list.Children.Add(grid);
        }

        var body = new DockPanel { Width = 420 };
        if (zones is not null)
        {
            var current = 0;
            var tabs = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 4) };
            for (var i = 0; i < zones.Count; i++)
            {
                var index = i;
                tabs.Children.Add(Cell(zones[i], null, () => current == index, () => { current = index; zoneChosen?.Invoke(index); }));
            }
            DockPanel.SetDock(tabs, Dock.Top);
            body.Children.Add(tabs);
        }
        if (option is { } extra)
        {
            var line = Cell(extra.Text, "\uE7B3", extra.IsOn, extra.Click);
            DockPanel.SetDock(line, Dock.Top);
            body.Children.Add(line);
        }
        var scroll = new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        if (ThinScrollBar.Value is { } thin) scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = thin;
        body.Children.Add(scroll);
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4, AllowsTransparency = true, Tag = zones is null ? "items" : "zones",
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x26)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3B, 0x45)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(10), Child = body
            }
        };
        return ShowPanel(popup);
    }

    /// <summary>Barre de défilement fine et sombre des Paramètres.</summary>
    private static readonly Lazy<Style?> ThinScrollBar = new(() =>
        new ResourceDictionary { Source = new Uri("pack://application:,,,/Oxyn;component/Themes/SettingsStyles.xaml") }[typeof(System.Windows.Controls.Primitives.ScrollBar)] as Style);

    private static System.Windows.Controls.Primitives.Popup? _panel;

    /// <summary>
    /// Ouvre un panneau (un seul à la fois ; le même bouton le referme). Dans l'île, dont la fenêtre ne prend jamais le premier plan, il ne se ferme pas
    /// tout seul au clic ailleurs : c'est l'île qui le ferme (voir <see cref="ClosePanel"/>).
    /// </summary>
    private static System.Windows.Controls.Primitives.Popup ShowPanel(System.Windows.Controls.Primitives.Popup popup)
    {
        var again = _panel is { IsOpen: true } open && ReferenceEquals(open.PlacementTarget, popup.PlacementTarget) && Equals(open.Tag, popup.Tag);
        ClosePanel();
        if (again) return popup;
        popup.StaysOpen = popup.PlacementTarget is { } target && Window.GetWindow(target) is IslandWindow;
        _panel = popup;
        popup.IsOpen = true;
        return popup;
    }

    public static void ClosePanel()
    {
        if (_panel is { } panel) panel.IsOpen = false;
        _panel = null;
    }

    /// <summary>La souris est sur un panneau ouvert : l'île ne se replie pas.</summary>
    public static bool PanelHovered => _panel is { IsOpen: true, Child.IsMouseOver: true };

    public static string VolumeGlyph(int volume, bool muted) => muted ? "\uE74F" : volume == 0 ? "\uE992" : volume < 34 ? "\uE993" : volume < 67 ? "\uE994" : "\uE995";

    /// <summary>« 54 % », « 61° », « 12,4 Mo/s », « 4850 MHz ».</summary>
    public static string Reading(SensorReading r) => r.Unit switch
    {
        "°C" => $"{Math.Round(r.Value)}°",
        "Mo/s" => $"{r.Value.ToString(r.Value < 10 ? "0.0" : "0", AgendaFormat.Fr)} Mo/s",
        "%" or "MHz" or "W" or "tr/min" or "FPS" or "ms" => $"{Math.Round(r.Value)} {r.Unit}",
        _ => $"{r.Value.ToString("0.#", AgendaFormat.Fr)} {r.Unit}"
    };

    /// <summary>Nom court choisi dans le module Sortie audio, sinon le nom de Windows sans la parenthèse du pilote.</summary>
    public static string ShortDevice(AppConfig config, string name)
    {
        if (config.AudioDevices.Values.FirstOrDefault(d => d.OriginalName == name)?.Name is { Length: > 0 } chosen) return chosen;
        return CutDriver(name);
    }

    public static string ShortDevice(AudioDeviceInfo device) => string.IsNullOrWhiteSpace(device.ShortName) ? CutDriver(device.Name) : device.DisplayName;

    /// <summary>Matériel entre parenthèses dans le nom de Windows ; un nom choisi par l'utilisateur est gardé.</summary>
    public static string DeviceHardware(AudioDeviceInfo device)
    {
        var (open, close) = (device.Name.IndexOf('('), device.Name.LastIndexOf(')'));
        return string.IsNullOrWhiteSpace(device.ShortName) && open >= 0 && close > open + 1 ? device.Name[(open + 1)..close] : ShortDevice(device);
    }

    private static string CutDriver(string name)
    {
        var cut = name.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? name[..cut] : name;
    }

    /// <summary>Styles de barres, chacun dessiné comme dans l'île ; un clic l'applique.</summary>
    public static void PickBarStyle(UIElement target, string current, Action<string> chosen)
    {
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4, AllowsTransparency = true, Tag = "bars"
        };
        var list = new StackPanel { Width = 300 };
        list.Children.Add(new TextBlock { Text = "Style des barres", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(10, 2, 6, 6) });
        foreach (var (id, text) in VolumeControl.HorizontalShapes)
        {
            var sample = new VolumeControl { Shape = id, Value = 65, Height = 26, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
            sample.SetResourceReference(VolumeControl.StartColorProperty, "GaugeStartColor");
            sample.SetResourceReference(VolumeControl.EndColorProperty, "GaugeEndColor");
            var row = new DockPanel { Margin = new Thickness(10, 0, 8, 0) };
            row.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Width = 96, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(sample);
            var rest = new SolidColorBrush(Color.FromArgb((byte)(id == current ? 0x55 : 0), 0x5B, 0x8D, 0xEF));
            var cell = new Border { Height = 36, CornerRadius = new CornerRadius(8), Background = rest, Child = row, Cursor = System.Windows.Input.Cursors.Hand };
            System.Windows.Automation.AutomationProperties.SetName(cell, text);
            cell.MouseEnter += (_, _) => cell.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            cell.MouseLeave += (_, _) => cell.Background = rest;
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ClosePanel();
                chosen(id);
            };
            list.Children.Add(cell);
        }
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x26)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3B, 0x45)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Child = list
        };
        ShowPanel(popup);
    }

    /// <summary>Panneau d'un bouton de sortie audio : icônes en un clic, choix complet, nom, masquer.</summary>
    public static void PickOutputIcon(UIElement target, string name, string current, Action<string> chosen, Action more, Action hide, Action settings)
    {
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4, AllowsTransparency = true, Tag = "output"
        };
        Border Cell(UIElement child, string tip, bool selected, Action click)
        {
            var rest = new SolidColorBrush(Color.FromArgb((byte)(selected ? 0x55 : 0), 0x5B, 0x8D, 0xEF));
            var cell = new Border { Height = 36, CornerRadius = new CornerRadius(8), Background = rest, Child = child, ToolTip = tip, Cursor = System.Windows.Input.Cursors.Hand };
            System.Windows.Automation.AutomationProperties.SetName(cell, tip);
            cell.MouseEnter += (_, _) => cell.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            cell.MouseLeave += (_, _) => cell.Background = rest;
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ClosePanel();
                click();
            };
            return cell;
        }
        TextBlock Symbol(string glyph, double size) => new()
        {
            Text = glyph, FontFamily = Symbols, FontSize = size, Foreground = Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var list = new StackPanel { Width = 250 };
        list.Children.Add(new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(6, 2, 6, 6), TextTrimming = TextTrimming.CharacterEllipsis });
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (glyph, label) in AudioDeviceInfo.OutputGlyphs) grid.Children.Add(Cell(Symbol(glyph, 17), label, glyph == current, () => chosen(glyph)));
        list.Children.Add(grid);
        foreach (var (glyph, text, action) in new[] { ("\uE790", "Autre icône, image ou couleur…", more), ("\uE70F", "Renommer dans les Paramètres…", settings), ("\uED1A", "Masquer cette sortie", hide) })
        {
            var symbol = Symbol(glyph, 13);
            symbol.Margin = new Thickness(10, 0, 10, 0);
            list.Children.Add(Cell(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { symbol, new TextBlock { Text = text, FontSize = 12.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center } }
            }, text, false, action));
        }
        popup.Child = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x26)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3B, 0x45)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Child = list
        };
        ShowPanel(popup);
    }
}
