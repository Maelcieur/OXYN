using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Oxyn.Services;

namespace Oxyn.Controls;

/// <summary>
/// Icône météo dessinée (soleil, lune, nuages, pluie, neige, orage, brouillard), sans police ni image.
/// Animée : le soleil rayonne, les nuages défilent, la pluie et la neige tombent, l'éclair de l'orage claque. Une seule animation
/// (<see cref="Phase"/> de 0 à 1 en boucle) pilote le dessin ; elle s'arrête quand l'animation est coupée (réglage « Animations » du thème
/// ou du module, ressource AnimationScale à 0, ou option <see cref="Animated"/>), quand l'icône est masquée ou la session verrouillée.
/// À l'arrêt, le dessin est celui d'origine (immobile).
/// </summary>
public sealed class WeatherIcon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(WeatherKind),
        typeof(WeatherIcon), new FrameworkPropertyMetadata(WeatherKind.Clear, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((WeatherIcon)d).UpdateMotion()));

    public static readonly DependencyProperty IsDayProperty = DependencyProperty.Register(nameof(IsDay), typeof(bool),
        typeof(WeatherIcon), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Position dans le cycle d'animation (0 à 1) ; animée par l'icône elle-même, réglable à la main pour dessiner une image précise.</summary>
    public static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(nameof(Phase), typeof(double),
        typeof(WeatherIcon), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Vrai tant que le dessin suit <see cref="Phase"/> (animation en cours) ; faux : dessin d'origine, immobile.</summary>
    public static readonly DependencyProperty MotionProperty = DependencyProperty.Register(nameof(Motion), typeof(bool),
        typeof(WeatherIcon), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Option du module : icône animée (en plus du réglage d'animation du thème).</summary>
    public static readonly DependencyProperty AnimatedProperty = DependencyProperty.Register(nameof(Animated), typeof(bool),
        typeof(WeatherIcon), new PropertyMetadata(true, (d, _) => ((WeatherIcon)d).UpdateMotion()));

    /// <summary>Échelle d'animation du thème effectif (ressource AnimationScale) : 0 = animations désactivées, plus grand = plus lent.</summary>
    public static readonly DependencyProperty AnimationScaleProperty = DependencyProperty.Register(nameof(AnimationScale), typeof(double),
        typeof(WeatherIcon), new PropertyMetadata(1.0, (d, _) => ((WeatherIcon)d).UpdateMotion()));

    public WeatherKind Kind { get => (WeatherKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public bool IsDay { get => (bool)GetValue(IsDayProperty); set => SetValue(IsDayProperty, value); }
    public double Phase { get => (double)GetValue(PhaseProperty); set => SetValue(PhaseProperty, value); }
    public bool Motion { get => (bool)GetValue(MotionProperty); set => SetValue(MotionProperty, value); }
    public bool Animated { get => (bool)GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }
    public double AnimationScale { get => (double)GetValue(AnimationScaleProperty); set => SetValue(AnimationScaleProperty, value); }

    private bool _running;
    private WeatherKind _runningKind;
    private double _runningScale;

    public WeatherIcon()
    {
        SetResourceReference(AnimationScaleProperty, "AnimationScale");
        Loaded += (_, _) =>
        {
            SessionActivity.PausedChanged += OnSessionPaused;
            UpdateMotion();
        };
        Unloaded += (_, _) =>
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            StopMotion();
        };
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    private void OnSessionPaused(bool paused)
    {
        // L'événement est statique : une icône dont le fil d'interface est terminé se désabonne au lieu de lever une erreur.
        if (Dispatcher.HasShutdownStarted)
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            return;
        }
        if (Dispatcher.CheckAccess()) UpdateMotion();
        else Dispatcher.BeginInvoke(UpdateMotion);
    }

    /// <summary>Durée d'un cycle, en secondes, avant l'échelle d'animation du thème.</summary>
    public static double CycleSeconds(WeatherKind kind) => kind switch
    {
        WeatherKind.Clear or WeatherKind.PartlyCloudy => 9,
        WeatherKind.Cloudy => 12,
        WeatherKind.Fog => 6,
        WeatherKind.Drizzle => 1.6,
        WeatherKind.Rain => 1.1,
        WeatherKind.Snow => 3.6,
        WeatherKind.Storm => 3,
        _ => 6
    };

    /// <summary>Cadence (images par seconde) d'une petite icône : une trentaine d'icônes peuvent bouger à la fois (7 jours et 24 heures).</summary>
    public const int SmallFrameRate = 10;

    private void UpdateMotion()
    {
        var on = Animated && AnimationScale > 0 && IsLoaded && IsVisible && !SessionActivity.IsPaused;
        if (!on)
        {
            StopMotion();
            return;
        }
        var scale = Math.Clamp(AnimationScale, 0.3, 3);
        if (_running && _runningKind == Kind && Math.Abs(_runningScale - scale) < 1e-9) return;
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(CycleSeconds(Kind) * scale)) { RepeatBehavior = RepeatBehavior.Forever };
        // Image par image à cadence réduite : plusieurs icônes à l'écran, le dessin est refait à chaque image.
        Timeline.SetDesiredFrameRate(animation, Math.Min(ActualWidth, ActualHeight) >= 40 ? 30 : SmallFrameRate);
        BeginAnimation(PhaseProperty, animation);
        Motion = true;
        _running = true;
        _runningKind = Kind;
        _runningScale = scale;
    }

    private void StopMotion()
    {
        if (!_running && !Motion) return;
        BeginAnimation(PhaseProperty, null);
        Phase = 0;
        Motion = false;
        _running = false;
    }

    private static readonly Brush Sun = Frozen(Color.FromRgb(0xFF, 0xC4, 0x3D));
    private static readonly Brush Moon = Frozen(Color.FromRgb(0xDD, 0xE3, 0xF0));
    private static readonly Brush CloudLight = Frozen(Color.FromRgb(0xE9, 0xEC, 0xF2));
    private static readonly Brush CloudDark = Frozen(Color.FromRgb(0x9A, 0xA3, 0xB5));
    private static readonly Brush Water = Frozen(Color.FromRgb(0x4F, 0xA8, 0xFF));
    private static readonly Brush Bolt = Frozen(Color.FromRgb(0xFF, 0xD2, 0x3F));

    private static readonly double[] RainX = { 13, 19, 25, 31, 36 };
    private static readonly double[] RainOffset = { 0.00, 0.37, 0.71, 0.18, 0.52 };
    private static readonly double[] SnowX = { 14, 21, 28, 34, 18, 31 };
    private static readonly double[] SnowOffset = { 0.00, 0.33, 0.66, 0.15, 0.50, 0.83 };

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        // t < 0 : dessin d'origine (immobile) ; sinon, position dans le cycle d'animation.
        var t = Motion ? Math.Clamp(Phase, 0, 1) : -1.0;
        // Dessin dans un carré de 48 unités, centré.
        dc.PushTransform(new TranslateTransform((ActualWidth - size) / 2, (ActualHeight - size) / 2));
        dc.PushTransform(new ScaleTransform(size / 48, size / 48));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, 48, 48)));
        switch (Kind)
        {
            case WeatherKind.Clear:
                Celestial(dc, 24, 24, 11, t);
                break;
            case WeatherKind.PartlyCloudy:
                Celestial(dc, 17, 17, 8, t);
                Cloud(dc, 26 + Drift(t, 1.6, 0), 30, 1, CloudLight);
                break;
            case WeatherKind.Cloudy:
                if (t < 0) Cloud(dc, 30, 22, 0.75, CloudDark);
                else
                {
                    // Le nuage du fond traverse l'icône de gauche à droite et se fond aux bords.
                    var edge = Math.Min(1, Math.Min(t, 1 - t) / 0.2);
                    dc.PushOpacity(edge);
                    Cloud(dc, -10 + 68 * t, 20, 0.75, CloudDark);
                    dc.Pop();
                }
                Cloud(dc, 22 + Drift(t, 2.2, 0.25), 29, 1, CloudLight);
                break;
            case WeatherKind.Fog:
                Cloud(dc, 24 + Drift(t, 1.2, 0), 20, 0.9, CloudDark);
                for (var i = 0; i < 2; i++)
                {
                    var half = i == 0 ? 16.0 : 12.0;
                    var y = i == 0 ? 32.0 : 38.0;
                    var dx = Drift(t, 3, 0.33 * (i + 1));
                    if (t >= 0) dc.PushOpacity(0.65 + 0.35 * Math.Sin(2 * Math.PI * (t + 0.4 * i)));
                    var fog = new Pen(CloudLight, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    dc.DrawLine(fog, new Point(24 - half + dx, y), new Point(24 + half + dx, y));
                    if (t >= 0) dc.Pop();
                }
                break;
            case WeatherKind.Drizzle:
            case WeatherKind.Rain:
                Cloud(dc, 24, 21, 1, CloudLight);
                Rain(dc, t, Kind == WeatherKind.Rain);
                break;
            case WeatherKind.Snow:
                Cloud(dc, 24, 21, 1, CloudLight);
                Snow(dc, t);
                break;
            case WeatherKind.Storm:
                Storm(dc, t);
                break;
        }
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    /// <summary>Déplacement en va-et-vient (sinusoïde) ; nul quand l'icône est immobile.</summary>
    private static double Drift(double t, double amplitude, double offset)
        => t < 0 ? 0 : amplitude * Math.Sin(2 * Math.PI * (t + offset));

    /// <summary>Opacité d'une goutte ou d'un flocon qui tombe : apparaît sous le nuage, s'efface en bas.</summary>
    private static double Fall(double u) => u < 0.15 ? u / 0.15 : u > 0.72 ? Math.Max(0, (1 - u) / 0.28) : 1;

    private static void Rain(DrawingContext dc, double t, bool heavy)
    {
        var pen = new Pen(Water, heavy ? 2.6 : 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (t < 0)
        {
            var drops = heavy ? new[] { 15.0, 23, 31 } : new[] { 18.0, 28 };
            foreach (var x in drops) dc.DrawLine(pen, new Point(x + 2, 33), new Point(x - 1, 41));
            return;
        }
        var count = heavy ? RainX.Length : 3;
        var length = heavy ? 8.0 : 5.5;
        for (var i = 0; i < count; i++)
        {
            var x = count == 3 ? RainX[i * 2 % RainX.Length] : RainX[i];
            var u = (t + RainOffset[i]) % 1;
            var y = 31 + u * 15;
            dc.PushOpacity(Fall(u));
            dc.DrawLine(pen, new Point(x + 2 * length / 8, y), new Point(x - length / 8 * 1.0, y + length));
            dc.Pop();
        }
    }

    private static void Snow(DrawingContext dc, double t)
    {
        if (t < 0)
        {
            foreach (var (x, y) in new[] { (15.0, 35.0), (24, 40), (33, 35), (19, 43), (29, 44) })
                dc.DrawEllipse(Moon, null, new Point(x, y), 2, 2);
            return;
        }
        for (var i = 0; i < SnowX.Length; i++)
        {
            var u = (t + SnowOffset[i]) % 1;
            var x = SnowX[i] + 1.8 * Math.Sin(2 * Math.PI * (u * 1.5 + SnowOffset[i]));
            dc.PushOpacity(Fall(u));
            dc.DrawEllipse(Moon, null, new Point(x, 32 + u * 15), 1.9, 1.9);
            dc.Pop();
        }
    }

    /// <summary>Nuage sombre, deux éclairs rapprochés puis un temps calme ; les gouttes tombent en continu.</summary>
    private static void Storm(DrawingContext dc, double t)
    {
        var flash = t < 0 ? 1.0 : Math.Max(Pulse(t, 0.10, 0.07), Pulse(t, 0.22, 0.05));
        Cloud(dc, 24, 20, 1, CloudDark);
        if (t >= 0 && flash > 0.01)
        {
            dc.PushOpacity(0.45 * flash);
            Cloud(dc, 24, 20, 1, CloudLight);
            dc.Pop();
        }
        if (t >= 0)
        {
            var pen = new Pen(Water, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (var i = 0; i < 2; i++)
            {
                var x = i == 0 ? 12.0 : 38.0;
                var u = (t * 2 + i * 0.5) % 1;
                dc.PushOpacity(Fall(u) * 0.9);
                dc.DrawLine(pen, new Point(x + 1.5, 31 + u * 14), new Point(x - 1, 36 + u * 14));
                dc.Pop();
            }
        }
        var bolt = new StreamGeometry();
        using (var g = bolt.Open())
        {
            g.BeginFigure(new Point(26, 27), true, true);
            g.PolyLineTo(new[] { new Point(18, 38), new Point(23, 38), new Point(20, 46), new Point(30, 34), new Point(25, 34), new Point(28, 27) }, true, true);
        }
        bolt.Freeze();
        if (t >= 0) dc.PushOpacity(0.2 + 0.8 * flash);
        dc.DrawGeometry(Bolt, null, bolt);
        if (t >= 0) dc.Pop();
    }

    /// <summary>Impulsion triangulaire centrée sur <paramref name="center"/>, de largeur <paramref name="width"/> de chaque côté.</summary>
    private static double Pulse(double t, double center, double width) => Math.Max(0, 1 - Math.Abs(t - center) / width);

    /// <summary>Soleil (disque qui respire, rayons qui tournent) le jour, croissant de lune (étoiles qui scintillent) la nuit.</summary>
    private void Celestial(DrawingContext dc, double cx, double cy, double r, double t)
    {
        if (IsDay)
        {
            var live = t >= 0;
            var breathe = live ? 1 + 0.06 * Math.Sin(2 * Math.PI * t * 2) : 1;
            dc.DrawEllipse(Sun, null, new Point(cx, cy), r * 0.62 * breathe, r * 0.62 * breathe);
            var ray = new Pen(Sun, r * 0.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            // Huit rayons : un tour de 45° ramène le même dessin, la boucle est donc sans à-coup.
            if (live) dc.PushTransform(new RotateTransform(t * 45, cx, cy));
            var reach = live ? 1.15 + 0.1 * Math.Sin(2 * Math.PI * t * 4) : 1.15;
            for (var i = 0; i < 8; i++)
            {
                var a = i * Math.PI / 4;
                dc.DrawLine(ray, new Point(cx + Math.Cos(a) * r * 0.85, cy + Math.Sin(a) * r * 0.85),
                    new Point(cx + Math.Cos(a) * r * reach, cy + Math.Sin(a) * r * reach));
            }
            if (live) dc.Pop();
            return;
        }
        var moon = new CombinedGeometry(GeometryCombineMode.Exclude,
            new EllipseGeometry(new Point(cx, cy), r * 0.9, r * 0.9),
            new EllipseGeometry(new Point(cx + r * 0.5, cy - r * 0.35), r * 0.75, r * 0.75));
        dc.DrawGeometry(Moon, null, moon);
        if (t < 0) return;
        for (var i = 0; i < 3; i++)
        {
            var star = new Point(cx + r * (0.95 + 0.25 * i), cy - r * (0.9 - 0.55 * i));
            dc.PushOpacity(0.25 + 0.75 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * (t * 2 + i / 3.0))));
            dc.DrawEllipse(Moon, null, star, r * 0.1, r * 0.1);
            dc.Pop();
        }
    }

    /// <summary>Nuage (trois bosses sur une base arrondie), centré en (cx, cy).</summary>
    private static void Cloud(DrawingContext dc, double cx, double cy, double scale, Brush fill)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        g.Children.Add(new EllipseGeometry(new Point(cx - 8 * scale, cy + 1 * scale), 7 * scale, 7 * scale));
        g.Children.Add(new EllipseGeometry(new Point(cx + 1 * scale, cy - 3 * scale), 9.5 * scale, 9.5 * scale));
        g.Children.Add(new EllipseGeometry(new Point(cx + 10 * scale, cy + 2 * scale), 6.5 * scale, 6.5 * scale));
        g.Children.Add(new RectangleGeometry(new Rect(cx - 14 * scale, cy + 1 * scale, 30 * scale, 7.5 * scale), 3.7 * scale, 3.7 * scale));
        dc.DrawGeometry(fill, null, g);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
