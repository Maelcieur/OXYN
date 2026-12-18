using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Oxyn.Controls;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Jeu d'icônes des boutons du lecteur. NavFilled : précédent/suivant en formes pleines (sinon traits) ;
/// PlayFilled : lecture/pause/stop en formes pleines (sinon contours).
/// </summary>
public sealed record MediaIconSet(string Prev, string Next, string Play, string Pause, string Stop, bool NavFilled, bool PlayFilled, bool Neon = false);

/// <summary>
/// Apparence du lecteur : les réglages « media.* » du catalogue, lus dans l'apparence d'un module. Le module « Lecture en cours » (bureau et Switch)
/// lit ces réglages (disposition de la pochette, barre de temps, jeu d'icônes, fond des boutons, rotation, arrondi).
/// </summary>
public sealed record MediaLook(string IconSet, string Layout, string Progress, bool ButtonBackground, bool Spin = true, string CoverCorners = MediaCoverCorners.Auto)
{
    public static MediaLook From(ModuleAppearance a)
        => new(a.MediaIconSet, a.MediaLayout, a.MediaProgress, a.MediaButtonBackground, a.MediaSpin, a.MediaCoverCorners);

    public static MediaLook Default { get; } = new("Classic", "Compact", "Line", true);
}

/// <summary>Arrondi de la pochette carrée : « Auto » garde celui de la disposition, les autres sont une part de sa taille.</summary>
public static class MediaCoverCorners
{
    public const string Auto = "Auto", Square = "Square", Small = "Small", Medium = "Medium", Large = "Large", Round = "Round";

    public static readonly IReadOnlyList<string> All = new[] { Auto, Square, Small, Medium, Large, Round };

    public static string Normalize(string? value) => All.Contains(value) ? value! : Auto;

    /// <summary>Rayon d'une pochette de côté <paramref name="size"/> ; <paramref name="auto"/> : rayon de la disposition (réglage « Auto »).</summary>
    public static double RadiusOf(string? setting, double size, double auto) => Normalize(setting) switch
    {
        Square => 0,
        Small => size * 0.06,
        Medium => size * 0.14,
        Large => size * 0.24,
        Round => size / 2,
        _ => auto
    };
}

/// <summary>Icônes, gabarit du disque et mise en forme des boutons précédent / lecture / suivant, du module « Lecture en cours ».</summary>
public static class MediaIcons
{
    private const string BarsPause = "M2,1 L5.5,1 L5.5,13 L2,13 Z M8.5,1 L12,1 L12,13 L8.5,13 Z";
    private const string LinesPause = "M4,1 L4,13 M10,1 L10,13";
    private const string Square = "M1,1 L12,1 L12,12 L1,12 Z";
    public const string ShuffleIcon = "M1,3 L4,3 L10,11 L13,11 M11,9 L13,11 L11,13 M1,11 L4,11 L6,8.3 M8,5.7 L10,3 L13,3 M11,1 L13,3 L11,5";
    public const string RepeatIcon = "M2,8 L2,5.5 Q2,3 4.5,3 L12,3 M10,1 L12,3 L10,5 M12,6 L12,8.5 Q12,11 9.5,11 L2,11 M4,9 L2,11 L4,13";

    public static readonly IReadOnlyDictionary<string, MediaIconSet> Sets = new Dictionary<string, MediaIconSet>
    {
        ["Classic"] = new("M9,2 L2,7 L9,12 M2,2 L2,12", "M2,2 L9,7 L2,12 M9,2 L9,12",
            "M2,1 L11,7 L2,13 Z", "M2,1 L5,1 L5,13 L2,13 Z M8,1 L11,1 L11,13 L8,13 Z", Square, NavFilled: false, PlayFilled: true),
        ["Solid"] = new("M1,1 L3.5,1 L3.5,13 L1,13 Z M13,1 L13,13 L4.5,7 Z", "M13,1 L10.5,1 L10.5,13 L13,13 Z M1,1 L1,13 L9.5,7 Z",
            "M2,1 L12,7 L2,13 Z", BarsPause, Square, NavFilled: true, PlayFilled: true),
        ["Double"] = new("M7,1 L7,13 L0,7 Z M14,1 L14,13 L7,7 Z", "M0,1 L7,7 L0,13 Z M7,1 L14,7 L7,13 Z",
            "M2,1 L12,7 L2,13 Z", BarsPause, Square, NavFilled: true, PlayFilled: true),
        ["Chevron"] = new("M9,1 L3,7 L9,13", "M4,1 L10,7 L4,13",
            "M3,1 L12,7 L3,13 Z", LinesPause, "M2,2 L12,2 L12,12 L2,12 Z", NavFilled: false, PlayFilled: false),
        ["Neon"] = new("M12,2 L5,7 L12,12 Z M2,2 L2,12", "M2,2 L9,7 L2,12 Z M12,2 L12,12",
            "M3,1 L12,7 L3,13 Z", LinesPause, "M2,2 L12,2 L12,12 L2,12 Z", NavFilled: false, PlayFilled: false, Neon: true),
    };

    public static MediaIconSet Get(string? name) => Sets.GetValueOrDefault(name ?? "", Sets["Classic"]);

    private const string PlayTemplateXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:c="clr-namespace:Oxyn.Controls;assembly=Oxyn" TargetType="Button">
            <Grid Background="Transparent">
                <Ellipse x:Name="Bg" Fill="{DynamicResource GaugeGradientBrush}"/>
                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Grid>
            <ControlTemplate.Triggers>
                <!-- Fond choisi pour le disque (ButtonPart.DiscBrush) : il remplace le dégradé d'accent sans le détourner. -->
                <Trigger Property="c:ButtonPart.HasDiscBrush" Value="True">
                    <Setter TargetName="Bg" Property="Fill" Value="{Binding Path=(c:ButtonPart.DiscBrush), RelativeSource={RelativeSource TemplatedParent}}"/>
                </Trigger>
                <Trigger Property="Tag" Value="Outline">
                    <Setter TargetName="Bg" Property="Fill" Value="Transparent"/>
                    <Setter TargetName="Bg" Property="Stroke" Value="{DynamicResource GaugeGradientBrush}"/>
                    <Setter TargetName="Bg" Property="StrokeThickness" Value="2"/>
                </Trigger>
                <MultiTrigger>
                    <MultiTrigger.Conditions>
                        <Condition Property="Tag" Value="Outline"/>
                        <Condition Property="c:ButtonPart.HasDiscBrush" Value="True"/>
                    </MultiTrigger.Conditions>
                    <Setter TargetName="Bg" Property="Stroke" Value="{Binding Path=(c:ButtonPart.DiscBrush), RelativeSource={RelativeSource TemplatedParent}}"/>
                </MultiTrigger>
                <Trigger Property="Tag" Value="None">
                    <Setter TargetName="Bg" Property="Fill" Value="Transparent"/>
                </Trigger>
                <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="Bg" Property="Opacity" Value="0.8"/>
                </Trigger>
            </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private static ControlTemplate? _playTemplate;

    /// <summary>Gabarit du disque « lecture / pause » (disque au dégradé d'accent, anneau en style Néon, sans fond selon le réglage).</summary>
    public static ControlTemplate PlayTemplate() => _playTemplate ??= (ControlTemplate)XamlReader.Parse(PlayTemplateXaml);

    private static readonly Dictionary<string, Geometry> GeometryCache = new();

    public static Geometry Geometry(string data)
    {
        if (!GeometryCache.TryGetValue(data, out var geometry))
        {
            geometry = System.Windows.Media.Geometry.Parse(data);
            geometry.Freeze();
            GeometryCache[data] = geometry;
        }
        return geometry;
    }

    public static Path NewIcon() => new()
    {
        StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Width = 12, Height = 12
    };

    /// <summary>
    /// Ressource des icônes « allumées » d'un bouton : l'accent résolu pour lui (dégradé de l'élément, du module ou du thème), ou la couleur
    /// de texte choisie pour ce bouton. L'accent n'est plus détourné par le réglage de couleur du bouton (voir <see cref="ButtonPart"/>).
    /// </summary>
    public static string AccentKey(Button button) => ButtonPart.GetIconBrush(button) is null ? "GaugeGradientBrush" : "TextBrush";

    public static void StyleIcon(Path path, MediaIconSet icons, string data, string brushKey, bool filled)
    {
        path.Data = Geometry(data);
        path.StrokeThickness = icons.Neon ? 1.9 : 1.6;
        if (filled)
        {
            path.SetResourceReference(Shape.FillProperty, brushKey);
            path.Stroke = null;
        }
        else
        {
            path.SetResourceReference(Shape.StrokeProperty, brushKey);
            path.Fill = null;
        }
    }

    /// <summary>
    /// Icônes de précédent, lecture et suivant : forme du jeu choisi, couleur de texte (ou accent en Néon), disque plein, anneau (Néon) ou sans fond.
    /// La clé du bouton de lecture suit l'état (« play » ou « pause »).
    /// </summary>
    public static void ApplyTransport(MediaIconSet icons, bool buttonBackground, bool isPlaying, Button prev, Path prevIcon, Button play, Path playIcon, Button next, Path nextIcon, Brush? defaultInk = null)
    {
        StyleIcon(prevIcon, icons, icons.Prev, icons.Neon ? AccentKey(prev) : "TextBrush", icons.NavFilled);
        StyleIcon(nextIcon, icons, icons.Next, icons.Neon ? AccentKey(next) : "TextBrush", icons.NavFilled);
        var accentKey = icons.Neon ? AccentKey(play) : "TextBrush";

        // Disque plein au dégradé (icône blanche), anneau (Néon) ou sans fond (icône de la couleur du texte).
        play.Tag = icons.Neon ? "Outline" : buttonBackground ? null : "None";
        var playData = isPlaying ? icons.Pause : icons.Play;
        var ink = ButtonPart.GetIconBrush(play);
        if (icons.Neon || !buttonBackground)
        {
            StyleIcon(playIcon, icons, playData, accentKey, icons.PlayFilled);
            if (ink is not null)
            {
                if (icons.PlayFilled) playIcon.Fill = ink; else playIcon.Stroke = ink;
            }
        }
        else
        {
            playIcon.Data = Geometry(playData);
            playIcon.Fill = icons.PlayFilled ? ink ?? defaultInk ?? Brushes.White : null;
            playIcon.Stroke = icons.PlayFilled ? null : ink ?? defaultInk ?? Brushes.White;
        }
        ButtonPart.SetKey(play, isPlaying ? "pause" : "play");
    }
}

/// <summary>Rotation d'un disque pendant la lecture : tourne ou s'arrête à son angle (et repart de là).</summary>
public sealed class SpinDisc
{
    private RotateTransform? _spin;
    private bool _spinning;

    /// <summary>Durée d'un tour, en secondes.</summary>
    public double Seconds { get; set; } = 6;

    /// <summary>Le disque dont l'angle varie (null : pochette fixe).</summary>
    public RotateTransform? Transform => _spin;

    public void Attach(RotateTransform? transform, double seconds)
    {
        Stop();
        _spin = transform;
        Seconds = seconds;
    }

    public void Update(bool on)
    {
        if (_spin is null) return;
        if (on && !_spinning)
        {
            var from = _spin.Angle % 360;
            _spin.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(Seconds)) { RepeatBehavior = RepeatBehavior.Forever });
            _spinning = true;
        }
        else if (!on && _spinning) Stop();
    }

    public void Stop()
    {
        if (_spin is null || !_spinning) return;
        // Pause : le disque garde son angle et repart de là.
        var angle = _spin.Angle;
        _spin.BeginAnimation(RotateTransform.AngleProperty, null);
        _spin.Angle = angle;
        _spinning = false;
    }
}

/// <summary>Pochettes du lecteur : petit disque, carré arrondi, vinyle et pochette avec son disque.</summary>
public static class MediaCovers
{
    /// <summary>Largeur des dispositions Pochette et disque : la pochette, plus la part du disque qui en sort.</summary>
    public static double SleeveWidth(double coverSize, double vinylSize, double vinylOffset) => Math.Max(coverSize, vinylOffset + vinylSize);

    /// <summary>Petit disque : pochette découpée en rond, anneau au dégradé, trou central (disposition Compact).</summary>
    public static FrameworkElement RoundDisc(double size, Func<ImageBrush> brush, out RotateTransform spin)
    {
        var turning = new Grid { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5) };
        turning.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x27)) });
        turning.Children.Add(new Ellipse { Fill = brush() });
        var ring = new Ellipse { StrokeThickness = 2 };
        ring.SetResourceReference(Shape.StrokeProperty, "GaugeGradientBrush");
        turning.Children.Add(ring);
        var hole = new Ellipse { Width = size / 4, Height = size / 4, StrokeThickness = 1 };
        hole.SetResourceReference(Shape.FillProperty, "BgBrush");
        hole.SetResourceReference(Shape.StrokeProperty, "AccentBrush2");
        turning.Children.Add(hole);
        var dot = new Ellipse { Width = 4, Height = 4 };
        dot.SetResourceReference(Shape.FillProperty, "AccentBrush2");
        turning.Children.Add(dot);
        turning.RenderTransform = spin = new RotateTransform();
        return new Grid { Width = size, Height = size, Children = { turning } };
    }

    /// <summary>Pochette carrée aux coins arrondis.</summary>
    public static Border SquareCover(double size, double radius, Func<ImageBrush> brush) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(radius),
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x20, 0x27)),
        Child = new Border { CornerRadius = new CornerRadius(radius), Background = brush() }
    };

    /// <summary>Vinyle noir à sillons, pochette en étiquette au centre ; un reflet fixe passe dessus pendant qu'il tourne.</summary>
    public static FrameworkElement Vinyl(double size, Func<ImageBrush> brush, out RotateTransform spin)
    {
        var disc = new Grid { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5) };
        disc.Children.Add(new Ellipse
        {
            Fill = new RadialGradientBrush(Color.FromRgb(0x1C, 0x1C, 0x1E), Color.FromRgb(0x08, 0x08, 0x09)),
            Stroke = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1
        });
        var groove = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
        foreach (var f in new[] { 0.92, 0.84, 0.76, 0.68, 0.6, 0.52 })
            disc.Children.Add(new Ellipse { Width = size * f, Height = size * f, Stroke = groove, StrokeThickness = 1 });
        disc.Children.Add(new Ellipse { Width = size * 0.4, Height = size * 0.4, Fill = new SolidColorBrush(Color.FromRgb(0xE8, 0xE4, 0xDA)) });
        disc.Children.Add(new Ellipse { Width = size * 0.4, Height = size * 0.4, Fill = brush() });
        disc.Children.Add(new Ellipse { Width = size * 0.05, Height = size * 0.05, Fill = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)) });
        disc.RenderTransform = spin = new RotateTransform();

        var sheen = new Ellipse
        {
            Width = size, Height = size, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.3),
                new(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), 0.5),
                new(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.7)
            }, new Point(0, 0), new Point(1, 1))
        };
        return new Grid { Width = size, Height = size, Children = { disc, sheen } };
    }

    /// <summary>Pochette carrée posée sur un vinyle dont une part sort vers la droite.</summary>
    public static FrameworkElement Sleeve(double coverSize, double vinylSize, double vinylOffset, double radius, Func<ImageBrush> brush, out RotateTransform spin)
    {
        var vinyl = Vinyl(vinylSize, brush, out spin);
        vinyl.Margin = new Thickness(vinylOffset, 0, 0, 0);
        vinyl.HorizontalAlignment = HorizontalAlignment.Left;
        vinyl.VerticalAlignment = VerticalAlignment.Center;
        var cover = SquareCover(coverSize, radius, brush);
        cover.HorizontalAlignment = HorizontalAlignment.Left;
        cover.VerticalAlignment = VerticalAlignment.Center;
        cover.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 300, Opacity = 0.55 };
        return new Grid { Height = Math.Max(coverSize, vinylSize), Width = SleeveWidth(coverSize, vinylSize, vinylOffset), HorizontalAlignment = HorizontalAlignment.Left, Children = { vinyl, cover } };
    }
}
