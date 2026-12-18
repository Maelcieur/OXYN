using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Course du soleil : arc pointillé du lever au coucher, partie déjà parcourue, soleil à sa place actuelle. Animé : le soleil rayonne
/// (halo qui bat, rayons qui tournent) et, à l'apparition ou après un grand saut de l'heure, avance jusqu'à sa place. L'animation suit
/// les mêmes règles que les icônes météo (option du module, animations du thème, session verrouillée).
/// </summary>
public sealed class SunArc : PhasedElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(SunArc),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(SunArc),
        new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Avancement de la journée : 0 au lever, 1 au coucher (en dehors : nuit).</summary>
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>Vrai pendant que le soleil avance vers sa place.</summary>
    public bool IsTransitioning { get; private set; }

    private double _target = double.NaN;
    private bool _introDone;

    public SunArc()
    {
        SetResourceReference(AccentProperty, "GaugeGradientBrush");
        ElementUses.SetFamilies(this, Oxyn.Services.Styling.ElementFamily.Accent);
    }

    protected override double CycleSeconds => 8;

    protected override int FrameRate => 24;

    /// <summary>Première apparition : le soleil monte du lever jusqu'à sa place (de jour seulement).</summary>
    protected override void OnShown()
    {
        if (_introDone) return;
        _introDone = true;
        if (CanAnimate && _target is >= 0 and <= 1) Glide(0, _target);
    }

    /// <summary>Place le soleil : tout de suite, ou en glissant si le saut est grand (plus de 4 % de la journée).</summary>
    public void ShowProgress(double progress)
    {
        _target = progress;
        if (IsTransitioning) return;
        if (_introDone && CanAnimate && progress is >= 0 and <= 1 && Progress is >= 0 and <= 1 && Math.Abs(progress - Progress) > 0.04)
        {
            Glide(Progress, progress);
            return;
        }
        Snap(ProgressProperty, progress);
    }

    private void Glide(double from, double to)
    {
        IsTransitioning = true;
        Transition(ProgressProperty, from, to, 1.6, _ => { IsTransitioning = false; SetValue(ProgressProperty, double.IsNaN(_target) ? to : _target); });
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        const double pad = 14;
        var horizon = h - 8;
        var cx = w / 2;
        var rx = w / 2 - pad;
        var ry = horizon - 16;

        var line = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1);
        dc.DrawLine(line, new Point(0, horizon), new Point(w, horizon));

        // Arc complet en pointillés.
        var dashed = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), 1.5) { DashStyle = new DashStyle(new[] { 3.0, 3.0 }, 0) };
        dc.DrawGeometry(null, dashed, Arc(cx, horizon, rx, ry, 0, 1));

        var p = Progress;
        var day = p is >= 0 and <= 1;
        if (day && p > 0.001)
        {
            // Partie parcourue, en couleur d'accent.
            dc.DrawGeometry(null, new Pen(Accent, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(cx, horizon, rx, ry, 0, p));
        }

        var t = Math.Clamp(p, 0, 1);
        var angle = Math.PI * (1 - t);
        var sun = new Point(cx + rx * Math.Cos(angle), horizon - ry * Math.Sin(angle));
        if (day)
        {
            // En mouvement, le halo bat doucement et huit rayons tournent autour du soleil.
            var pulse = Motion ? 1 + 0.18 * Math.Sin(Phase * 2 * Math.PI) : 1;
            var glow = new RadialGradientBrush(Color.FromArgb(0x90, 0xFF, 0xC4, 0x3D), Color.FromArgb(0, 0xFF, 0xC4, 0x3D));
            dc.DrawEllipse(glow, null, sun, 22 * pulse, 22 * pulse);
            if (Motion)
            {
                var ray = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xC8, 0x45)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                for (var i = 0; i < 8; i++)
                {
                    var a = (i / 8.0 + Phase / 4) * 2 * Math.PI;
                    var inner = 13.0;
                    var outer = 17.0 + 3 * Math.Sin((Phase * 2 + i / 8.0) * 2 * Math.PI);
                    dc.DrawLine(ray, new Point(sun.X + Math.Cos(a) * inner, sun.Y + Math.Sin(a) * inner), new Point(sun.X + Math.Cos(a) * outer, sun.Y + Math.Sin(a) * outer));
                }
            }
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x45)), null, sun, 9, 9);
        }
        else
        {
            // Nuit : soleil éteint, posé sur l'horizon du côté où il se lèvera ou s'est couché.
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xC8, 0x45)), null, sun, 7, 7);
        }
    }

    private static Geometry Arc(double cx, double horizon, double rx, double ry, double from, double to)
    {
        Point At(double t)
        {
            var a = Math.PI * (1 - t);
            return new Point(cx + rx * Math.Cos(a), horizon - ry * Math.Sin(a));
        }
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(from), false, false);
            var steps = Math.Max(2, (int)((to - from) * 60));
            for (var i = 1; i <= steps; i++) ctx.LineTo(At(from + (to - from) * i / steps), true, true);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>
/// Module Soleil : lever, coucher, course du soleil, durée du jour et prochain événement, avec en option les crépuscules (civil, nautique,
/// astronomique), l'heure dorée et le midi solaire. Tout est calculé localement (<see cref="SunCalc"/>) à la position de la ville de la météo ou, sans ville,
/// du PC. Les heures sont celles de la ville (ou du PC si l'option est cochée) : les événements restent en UTC et ne sont convertis qu'à l'affichage,
/// ce qui rend l'affichage juste pour une ville située dans un autre fuseau que le PC.
/// </summary>
public sealed class SunWidgetContent : UserControl, ITickingWidget
{
    private readonly TextBlock _title, _sunrise, _sunset, _noon, _twilight, _golden, _details, _zone, _message;
    private readonly SunArc _arc = new() { Height = 104, Margin = new Thickness(0, 6, 0, 4) };
    private readonly FrameworkElement _body;
    private SunOptions _options;
    private AstroPlace? _place;
    private WeatherSnapshot? _weather;
    private SunDay? _today, _tomorrow;
    private (DateTime Date, AstroPlace Place)? _daysFor;
    private DateTime _shownAt;
    private bool _dirty = true;

    public SunWidgetContent() : this(new ExtraWidgetSettings()) { }

    public SunWidgetContent(ExtraWidgetSettings settings)
    {
        _options = SunOptions.From(settings);
        Width = 320;
        _title = WidgetUi.Caption("SOLEIL", "title");
        Movable.SetKey(_title, "title");
        _sunrise = WidgetUi.Text("times", 22, number: true);
        _sunset = WidgetUi.Text("times", 22, number: true);
        _sunset.HorizontalAlignment = HorizontalAlignment.Right;
        _details = WidgetUi.Text("details", 12, sub: true);
        _details.HorizontalAlignment = HorizontalAlignment.Center;
        _details.Margin = new Thickness(0, 8, 0, 0);
        _noon = Extra("noon");
        _twilight = Extra("twilight");
        _golden = Extra("golden");
        _zone = WidgetUi.Text("zone", 10.5, sub: true);
        _zone.HorizontalAlignment = HorizontalAlignment.Center;
        _zone.Margin = new Thickness(0, 4, 0, 0);
        _zone.Visibility = Visibility.Collapsed;
        _message = WidgetUi.Text("message", 12, sub: true);
        _message.TextWrapping = TextWrapping.Wrap;
        _message.Margin = new Thickness(0, 8, 0, 0);
        Movable.SetKey(_arc, "arc");
        Movable.SetKey(_details, "sundetails");
        Movable.SetKey(_zone, "zone");

        var riseLabel = WidgetUi.Text("details", 11, sub: true);
        riseLabel.Text = "↑ Lever";
        var setLabel = WidgetUi.Text("details", 11, sub: true);
        setLabel.Text = "Coucher ↓";
        setLabel.HorizontalAlignment = HorizontalAlignment.Right;
        var left = new StackPanel { Children = { riseLabel, _sunrise } };
        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { setLabel, _sunset } };
        Movable.SetKey(left, "rise");
        Movable.SetKey(right, "set");
        var times = new Grid { Children = { left, right } };
        _body = new StackPanel { Children = { _arc, times, _noon, _twilight, _golden, _details, _zone } };
        Content = new StackPanel { Children = { _title, _body, _message } };
        Layout();
        Update(null, "Recherche des heures du soleil…");
    }

    private static TextBlock Extra(string key)
    {
        var t = WidgetUi.Text(key, 11.5, sub: true);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.Margin = new Thickness(0, 4, 0, 0);
        t.Visibility = Visibility.Collapsed;
        Movable.SetKey(t, key);
        return t;
    }

    /// <summary>Dernier jour calculé (null avant le premier affichage), pour les tests.</summary>
    public SunDay? Today => _today;

    /// <summary>Arc du module (pour les tests).</summary>
    public SunArc Arc => _arc;

    /// <summary>Reprend les réglages et redessine avec les derniers calculs.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        _options = SunOptions.From(settings);
        Layout();
        _dirty = true;
        ShowAt(DateTime.UtcNow);
    }

    private void Layout()
    {
        _arc.Visibility = _options.Arc ? Visibility.Visible : Visibility.Collapsed;
        _arc.Animated = _options.Animate;
    }

    /// <summary>Lieu des calculs (ville de la météo, ou position estimée du PC) ; null tant que la ville n'est pas localisée.</summary>
    public void SetPlace(AstroPlace? place)
    {
        if (place == _place) return;
        _place = place;
        _dirty = true;
        ShowAt(DateTime.UtcNow);
    }

    /// <summary>Dernière lecture de la météo (nom de la ville, message d'erreur tant que la ville n'est pas trouvée).</summary>
    public void Update(WeatherSnapshot? weather, string? error)
    {
        _weather = weather;
        _message.Text = error ?? "Recherche des heures du soleil…";
        _dirty = true;
        ShowAt(DateTime.UtcNow);
    }

    public void Tick(DateTime now) => ShowAt(AstroTime.AsUtc(now));

    /// <summary>Affiche l'état du soleil à l'instant UTC donné ; les textes ne sont refaits que toutes les 30 secondes (ou sur changement).</summary>
    public void ShowAt(DateTime utc)
    {
        if (!_dirty && utc >= _shownAt && utc - _shownAt < TimeSpan.FromSeconds(30)) return;
        _dirty = false;
        _shownAt = utc;
        var ready = _place is not null;
        _body.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        _message.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        if (_place is not { } place) return;

        var name = string.IsNullOrWhiteSpace(_weather?.Place) ? place.Name : _weather!.Place;
        _title.Text = string.IsNullOrWhiteSpace(name) || place.IsPc ? "SOLEIL" : "SOLEIL · " + name.ToUpper(WidgetUi.Fr);

        // Jours de la ville : calculés une fois par jour local et par lieu.
        var date = place.ToLocal(utc).Date;
        if (_daysFor != (date, place) || _today is null)
        {
            _today = SunCalc.Day(date, place);
            _tomorrow = SunCalc.Day(date.AddDays(1), place);
            _daysFor = (date, place);
        }
        var today = _today;
        var tomorrow = _tomorrow!;
        var o = _options;

        _sunrise.Text = SunModel.Time(today.Sunrise, place, o.PcTime);
        _sunset.Text = SunModel.Time(today.Sunset, place, o.PcTime);
        _arc.ShowProgress(SunModel.Progress(today, utc));

        Set(_noon, o.Noon ? SunModel.NoonLine(today, place, o.PcTime) : null);
        var twilights = SunModel.TwilightLines(today, place, o);
        Set(_twilight, twilights.Count == 0 ? null : string.Join("\n", twilights));
        Set(_golden, o.Golden ? SunModel.GoldenLine(today, place, o.PcTime) : null);
        Set(_details, SunModel.DetailsLine(today, tomorrow, utc, place, o));
        Set(_zone, SunModel.ZoneNote(place, utc, o.PcTime));
    }

    private static void Set(TextBlock block, string? text)
    {
        var visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (block.Visibility != visibility) block.Visibility = visibility;
        if (text is not null && block.Text != text) block.Text = text;
    }
}
