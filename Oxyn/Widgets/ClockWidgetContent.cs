using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Module Horloge unique : le style (à cases, ronde, numérique…) se choisit dans les réglages ; tous les styles partagent les mêmes options
/// (12 h ou 24 h, secondes, date et son format, trotteuse fluide, fuseau horaire, libellé). Couleur et police des chiffres passent par la
/// cascade de styles, comme pour tout texte (clés « digits », « time », « seconds », « period », « date », « label »).
/// </summary>
public sealed class ClockWidgetContent : UserControl, ITickingWidget
{
    private IClockStyle _style;
    private ClockOptions _options;
    private string _zone = "";
    private DateTime? _lastNow;

    public ClockWidgetContent() : this(new ExtraWidgetSettings()) { }

    public ClockWidgetContent(ExtraWidgetSettings settings)
    {
        _options = ClockOptions.From(settings);
        _zone = settings.ClockTimeZone;
        StyleId = ClockStyles.Normalize(settings.ClockStyle);
        _style = ClockStyleFactory.Create(StyleId);
        Content = _style.Root;
        _style.Apply(_options);
        Tick(DateTime.Now);
    }

    /// <summary>Style affiché (voir <see cref="ClockStyles"/>).</summary>
    public string StyleId { get; private set; }

    /// <summary>Cartes de l'horloge à volets (heures, minutes, secondes) ; vide pour les autres styles.</summary>
    public IReadOnlyList<FlipCard> FlipCards => (_style as FlipClockStyle)?.Cards ?? Array.Empty<FlipCard>();

    /// <summary>Texte de l'heure du style numérique (modèle des chiffres du mode nuit de la Switch) ; null pour les autres styles.</summary>
    public TextBlock? TimeText => _style.TimeText;

    /// <summary>Masque tous les textes sans changer la mise en page (image de nuit de la Switch).</summary>
    public void HideTexts(bool hidden) => _style.HideTexts(hidden);

    /// <summary>Reprend les réglages ; le contenu n'est reconstruit que si le style change.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        _options = ClockOptions.From(settings);
        _zone = settings.ClockTimeZone;
        var id = ClockStyles.Normalize(settings.ClockStyle);
        if (id != StyleId)
        {
            StyleId = id;
            _style = ClockStyleFactory.Create(id);
            Content = _style.Root;
            // Les éléments déplaçables et les textes ont changé : la carte les relit une fois le nouvel arbre construit.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => RaiseEvent(new RoutedEventArgs(Movable.ElementsChangedEvent)));
        }
        _style.Apply(_options);
        Refresh();
    }

    /// <param name="now">Heure de l'ordinateur ; l'heure du fuseau choisi en est déduite.</param>
    public void Tick(DateTime now)
    {
        _lastNow = now;
        Refresh();
    }

    private void Refresh()
    {
        if (_lastNow is not { } now) return;
        _style.Update(ClockFormat.ZoneTime(now, _zone), _options);
    }
}

/// <summary>Un style d'horloge : construit son contenu, applique les options communes et affiche l'heure reçue.</summary>
internal interface IClockStyle
{
    FrameworkElement Root { get; }
    TextBlock? TimeText { get; }
    void Apply(ClockOptions options);
    void Update(DateTime time, ClockOptions options);
    void HideTexts(bool hidden);
}

/// <summary>Création des styles : une entrée par style de <see cref="ClockStyles"/>.</summary>
internal static class ClockStyleFactory
{
    public static IClockStyle Create(string id) => id switch
    {
        ClockStyles.Round => new RoundClockStyle(),
        ClockStyles.Digital => new DigitalClockStyle(),
        ClockStyles.Flip => new FlipClockStyle(),
        _ => new TileClockStyle(),
    };
}

/// <summary>Libellé (ville) et date, communs à tous les styles.</summary>
internal abstract class ClockStyleBase : IClockStyle
{
    protected readonly TextBlock Label, Date;
    /// <summary>Conteneurs dont on règle la visibilité : celle d'un texte appartient à la carte (texte masqué par son style).</summary>
    protected readonly Grid LabelHost, DateHost;
    private readonly List<TextBlock> _texts = new();

    protected ClockStyleBase()
    {
        Label = Text("label", 12.5, sub: true, weight: FontWeights.SemiBold);
        Label.HorizontalAlignment = HorizontalAlignment.Center;
        LabelHost = new Grid { Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed, Children = { Label } };
        Date = Text("date", 13, sub: true, weight: FontWeights.SemiBold);
        Date.HorizontalAlignment = HorizontalAlignment.Center;
        DateHost = new Grid { Margin = new Thickness(0, 4, 0, 0), Children = { Date } };
    }

    /// <summary>Texte masqué ou affiché par le réglage du module, dans un conteneur à part.</summary>
    protected static Grid Host(TextBlock text, Thickness margin, VerticalAlignment vertical = VerticalAlignment.Stretch)
        => new() { Margin = margin, VerticalAlignment = vertical, Children = { text } };

    public abstract FrameworkElement Root { get; }
    public virtual TextBlock? TimeText => null;

    /// <summary>Texte du module : couleur du thème, clé de style (TextPart) et clé de déplacement (Movable) identiques.</summary>
    protected TextBlock Text(string key, double size, bool sub = false, bool number = false, FontWeight? weight = null)
    {
        var t = WidgetUi.Text(key, size, sub, number, weight);
        Movable.SetKey(t, key);
        _texts.Add(t);
        return t;
    }

    public virtual void Apply(ClockOptions o)
    {
        LabelHost.Visibility = o.Label.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Label.Text = o.Label;
        DateHost.Visibility = o.ShowDate ? Visibility.Visible : Visibility.Collapsed;
    }

    public virtual void Update(DateTime time, ClockOptions o)
    {
        if (o.ShowDate) Date.Text = ClockFormat.Date(time, o.DateFormat);
    }

    private readonly Dictionary<TextBlock, Visibility> _saved = new();

    public virtual void HideTexts(bool hidden)
    {
        if (hidden)
        {
            _saved.Clear();
            foreach (var t in _texts)
            {
                _saved[t] = t.Visibility;
                t.Visibility = Visibility.Hidden;
            }
            return;
        }
        foreach (var (t, visibility) in _saved) t.Visibility = visibility;
        _saved.Clear();
    }
}

// ---------------------------------------------------------------------------------------------------------

/// <summary>Chiffres blancs sur des cases colorées, séparées par « : ».</summary>
internal sealed class TileClockStyle : ClockStyleBase
{
    private readonly Border[] _tiles = new Border[3];
    private readonly TextBlock[] _digits = new TextBlock[3];
    private readonly UIElement _secondsColon;
    private readonly StackPanel _root = new() { MinWidth = 200 };

    public TileClockStyle()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Movable.SetKey(row, "digits");
        for (var i = 0; i < 3; i++)
        {
            if (i > 0)
            {
                var colon = new TextBlock
                {
                    Text = ":", FontSize = 50, FontWeight = FontWeights.Bold, Margin = new Thickness(5, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                colon.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                colon.SetResourceReference(TextBlock.FontFamilyProperty, "NumberFont");
                GlyphCentering.Attach(colon, ":");
                row.Children.Add(colon);
                if (i == 2) _secondsColon = colon;
            }
            _digits[i] = new TextBlock
            {
                Text = "00", FontSize = 54, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Bahnschrift SemiBold")
            };
            TextPart.SetKey(_digits[i], "digits");
            GlyphCentering.Attach(_digits[i]);
            _tiles[i] = new Border
            {
                Width = 92, Height = 92, CornerRadius = new CornerRadius(16), Child = _digits[i],
                // Léger reflet en haut de la case, comme une touche.
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(0, 1.5, 0, 0)
            };
            row.Children.Add(_tiles[i]);
        }
        _secondsColon ??= new TextBlock();
        _root.Children.Add(LabelHost);
        _root.Children.Add(row);
        _root.Children.Add(DateHost);
    }

    public override FrameworkElement Root => _root;

    public override void Apply(ClockOptions o)
    {
        base.Apply(o);
        var c = ThemeService.Parse(o.TileColor, Color.FromRgb(0xF7, 0x93, 0x1E));
        var fill = new LinearGradientBrush(Lighten(c, 0.12), c, 90);
        fill.Freeze();
        foreach (var tile in _tiles) tile.Background = fill;
        var seconds = o.Seconds ? Visibility.Visible : Visibility.Collapsed;
        _tiles[2].Visibility = seconds;
        _secondsColon.Visibility = seconds;
    }

    public override void Update(DateTime time, ClockOptions o)
    {
        base.Update(time, o);
        _digits[0].Text = ClockFormat.Hours(time, o.Hour12);
        _digits[1].Text = ClockFormat.Minutes(time);
        _digits[2].Text = ClockFormat.Seconds(time);
    }

    private static Color Lighten(Color c, double amount)
        => Color.FromArgb(c.A, (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));
}

// ---------------------------------------------------------------------------------------------------------

/// <summary>Heure en grands chiffres fins, secondes et AM/PM plus petits à droite, date dessous.</summary>
internal sealed class DigitalClockStyle : ClockStyleBase
{
    private readonly TextBlock _time, _seconds, _period;
    private readonly Grid _secondsHost, _periodHost;
    private readonly StackPanel _root = new() { MinWidth = 200, Margin = new Thickness(4, 2, 4, 4) };

    public DigitalClockStyle()
    {
        _time = Text("time", 54, number: true, weight: FontWeights.Light);
        _seconds = Text("seconds", 20, sub: true, number: true);
        _secondsHost = Host(_seconds, new Thickness(6, 0, 0, 10), VerticalAlignment.Bottom);
        _period = Text("period", 14, sub: true, weight: FontWeights.SemiBold);
        _periodHost = Host(_period, new Thickness(6, 0, 0, 12), VerticalAlignment.Bottom);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _time, _secondsHost, _periodHost } };
        _root.Children.Add(LabelHost);
        _root.Children.Add(row);
        _root.Children.Add(DateHost);
    }

    public override FrameworkElement Root => _root;
    public override TextBlock? TimeText => _time;

    public override void Apply(ClockOptions o)
    {
        base.Apply(o);
        _secondsHost.Visibility = o.Seconds ? Visibility.Visible : Visibility.Collapsed;
        _periodHost.Visibility = o.Hour12 ? Visibility.Visible : Visibility.Collapsed;
    }

    public override void Update(DateTime time, ClockOptions o)
    {
        base.Update(time, o);
        _time.Text = ClockFormat.HoursAndMinutes(time, o.Hour12);
        _seconds.Text = ClockFormat.Seconds(time);
        _period.Text = ClockFormat.Period(time);
    }
}

// ---------------------------------------------------------------------------------------------------------

/// <summary>
/// Horloge à volets (flip) : une carte par paire HH, MM (et SS), qui bascule au changement de chiffre ; seules les cartes dont le texte
/// change s'animent. Les cartes prennent la couleur des cases (« clock.tileColor »), les chiffres la clé de texte « digits ».
/// </summary>
internal sealed class FlipClockStyle : ClockStyleBase
{
    private readonly FlipCard[] _cards = new FlipCard[3];
    private readonly UIElement _secondsColon;
    private readonly TextBlock _period;
    private readonly Grid _periodHost;
    private readonly StackPanel _root = new() { MinWidth = 200 };

    public FlipClockStyle()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Movable.SetKey(row, "digits");
        for (var i = 0; i < 3; i++)
        {
            if (i > 0)
            {
                var colon = new TextBlock
                {
                    Text = ":", FontSize = 44, FontWeight = FontWeights.Bold, Margin = new Thickness(5, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                colon.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                colon.SetResourceReference(TextBlock.FontFamilyProperty, "NumberFont");
                GlyphCentering.Attach(colon, ":");
                row.Children.Add(colon);
                if (i == 2) _secondsColon = colon;
            }
            _cards[i] = new FlipCard(84, 104, 60);
            row.Children.Add(_cards[i]);
        }
        _secondsColon ??= new TextBlock();
        _period = Text("period", 14, sub: true, weight: FontWeights.SemiBold);
        _periodHost = Host(_period, new Thickness(6, 0, 0, 6), VerticalAlignment.Bottom);
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { row, _periodHost } };
        _root.Children.Add(LabelHost);
        _root.Children.Add(line);
        _root.Children.Add(DateHost);
    }

    public override FrameworkElement Root => _root;

    /// <summary>Cartes affichées (heures, minutes, secondes), pour les tests.</summary>
    public IReadOnlyList<FlipCard> Cards => _cards;

    public override void Apply(ClockOptions o)
    {
        base.Apply(o);
        var color = ThemeService.Parse(o.TileColor, Color.FromRgb(0xF7, 0x93, 0x1E));
        foreach (var card in _cards) card.ApplyColor(color);
        var seconds = o.Seconds ? Visibility.Visible : Visibility.Collapsed;
        _cards[2].Visibility = seconds;
        _secondsColon.Visibility = seconds;
        _periodHost.Visibility = o.Hour12 ? Visibility.Visible : Visibility.Collapsed;
    }

    public override void Update(DateTime time, ClockOptions o)
    {
        base.Update(time, o);
        _cards[0].SetText(ClockFormat.Hours(time, o.Hour12));
        _cards[1].SetText(ClockFormat.Minutes(time));
        _cards[2].SetText(ClockFormat.Seconds(time));
        _period.Text = ClockFormat.Period(time);
    }

    public override void HideTexts(bool hidden)
    {
        base.HideTexts(hidden);
        foreach (var card in _cards) card.SetTextsVisible(!hidden);
    }
}

// ---------------------------------------------------------------------------------------------------------

/// <summary>Cadran gradué avec aiguilles (heures, minutes) et trotteuse de la couleur d'accent ; cadran, aiguilles et trotteuse se déplacent séparément.</summary>
internal sealed class RoundClockStyle : ClockStyleBase
{
    private const double D = 170, C = D / 2;
    private readonly RotateTransform _hour = new(0, C, C), _minute = new(0, C, C), _second = new(0, C, C);
    private readonly Canvas _secondLayer;
    private readonly StackPanel _root = new() { Width = 180 };
    private bool _smooth;

    public RoundClockStyle()
    {
        var dial = new Canvas { Width = D, Height = D };
        var face = new Ellipse { Width = D, Height = D, StrokeThickness = 1.5 };
        face.SetResourceReference(Shape.FillProperty, "TileBrush");
        face.SetResourceReference(Shape.StrokeProperty, "TileStrongBrush");
        dial.Children.Add(face);
        for (var i = 0; i < 60; i++)
        {
            var major = i % 5 == 0;
            var a = i * Math.PI / 30;
            var outer = C - 6;
            var inner = outer - (major ? 11 : 4);
            var tick = new Line
            {
                X1 = C + Math.Sin(a) * inner, Y1 = C - Math.Cos(a) * inner, X2 = C + Math.Sin(a) * outer, Y2 = C - Math.Cos(a) * outer,
                StrokeThickness = major ? 2.6 : 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            tick.SetResourceReference(Shape.StrokeProperty, major ? "TextBrush" : "SubTextBrush");
            dial.Children.Add(tick);
        }
        Movable.SetKey(dial, "dial");

        var hands = Layer("hands");
        hands.Children.Add(Hand(46, 6, "TextBrush", _hour));
        hands.Children.Add(Hand(66, 4, "TextBrush", _minute));

        _secondLayer = Layer("secondHand");
        ElementUses.SetFamilies(_secondLayer, Oxyn.Services.Styling.ElementFamily.Accent | Oxyn.Services.Styling.ElementFamily.Animated); // trotteuse : dégradé d'accent, mouvement continu
        _secondLayer.Children.Add(Hand(72, 2, "GaugeGradientBrush", _second, tail: 14));
        var hub = new Ellipse { Width = 10, Height = 10 };
        hub.SetResourceReference(Shape.FillProperty, "GaugeGradientBrush");
        Canvas.SetLeft(hub, C - 5);
        Canvas.SetTop(hub, C - 5);
        _secondLayer.Children.Add(hub);

        var face3 = new Grid { Width = D, Height = D, HorizontalAlignment = HorizontalAlignment.Center, Children = { dial, hands, _secondLayer } };
        DateHost.Margin = new Thickness(0, 8, 0, 0);
        _root.Children.Add(LabelHost);
        _root.Children.Add(face3);
        _root.Children.Add(DateHost);
    }

    public override FrameworkElement Root => _root;

    /// <summary>Couche transparente de la taille du cadran (boîte stable pour le cadre d'édition, quelle que soit la rotation).</summary>
    private static Canvas Layer(string key)
    {
        var layer = new Canvas { Width = D, Height = D };
        layer.Children.Add(new Ellipse { Width = D, Height = D, Fill = Brushes.Transparent });
        Movable.SetKey(layer, key);
        return layer;
    }

    private static Line Hand(double length, double thickness, string brush, RotateTransform rotation, double tail = 0)
    {
        var hand = new Line
        {
            X1 = C, Y1 = C + tail, X2 = C, Y2 = C - length, StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = rotation
        };
        hand.SetResourceReference(Shape.StrokeProperty, brush);
        return hand;
    }

    public override void Apply(ClockOptions o)
    {
        base.Apply(o);
        _secondLayer.Visibility = o.Seconds ? Visibility.Visible : Visibility.Collapsed;
        if (_smooth != o.Smooth)
        {
            _smooth = o.Smooth;
            _second.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }

    /// <summary>La trotteuse fluide est une animation : elle suit le réglage « Animations » (élément, module ou thème : ressource AnimationScale).</summary>
    private bool CanAnimate() => !(_root.TryFindResource("AnimationScale") is double scale && scale <= 0);

    public override void Update(DateTime time, ClockOptions o)
    {
        base.Update(time, o);
        var (hour, minute, second) = ClockFormat.Angles(time, smooth: false);
        _hour.Angle = hour;
        _minute.Angle = minute;
        if (o.Smooth && o.Seconds && CanAnimate())
        {
            // Une animation linéaire jusqu'à la prochaine seconde : la trotteuse glisse sans redessiner l'horloge à chaque image.
            var from = ClockFormat.Angles(time, smooth: true).Second;
            var remaining = Math.Max(50, 1000 - time.Millisecond);
            _second.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(from, second + 6, new Duration(TimeSpan.FromMilliseconds(remaining))) { FillBehavior = FillBehavior.HoldEnd });
        }
        else
        {
            _second.BeginAnimation(RotateTransform.AngleProperty, null);
            _second.Angle = second;
        }
    }
}
