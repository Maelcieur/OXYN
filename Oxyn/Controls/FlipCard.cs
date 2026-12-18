using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Controls;

/// <summary>
/// Volet d'horloge à palettes (flip, split-flap) : une carte coupée en deux par une charnière centrale. Au changement de texte, le volet
/// supérieur (ancien texte) se rabat vers le bas (ScaleY 1 à 0 autour de la charnière) puis le volet inférieur (nouveau texte) se déplie
/// (ScaleY 0 à 1). Seules des transformations sont animées : le texte n'est pas redessiné image par image.
/// L'animation est coupée (changement instantané) quand l'échelle d'animation du thème vaut 0 (ressource AnimationScale), que le volet est
/// masqué ou hors de l'arbre visuel, ou que la session est verrouillée (comme <see cref="PhasedElement"/>).
/// </summary>
public sealed class FlipCard : Grid
{
    /// <summary>Échelle d'animation du thème effectif (ressource AnimationScale) : 0 = animations désactivées, plus grand = plus lent.</summary>
    public static readonly DependencyProperty AnimationScaleProperty = DependencyProperty.Register(nameof(AnimationScale), typeof(double),
        typeof(FlipCard), new PropertyMetadata(1.0, (d, _) => { if (((FlipCard)d).AnimationScale <= 0) ((FlipCard)d).Finish(); }));

    private const double FoldSeconds = 0.15, UnfoldSeconds = 0.22;

    private sealed class Half
    {
        public Border Root = null!;
        public TextBlock Text = null!;
        public Border Fold = null!;
        public ScaleTransform Scale = new(1, 1);
    }

    private readonly Half _top, _bottom, _topFlap, _bottomFlap;
    private readonly Brush _topShade, _bottomShade;
    private string _text = "";
    private int _generation;
    private bool _subscribed;

    public FlipCard(double width, double height, double fontSize)
    {
        Width = width;
        Height = height;
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition());
        // Légère ombre interne près de la charnière (bas du volet supérieur, haut du volet inférieur).
        _topShade = Gradient((Color.FromArgb(0x00, 0, 0, 0), 0.5), (Color.FromArgb(0x40, 0, 0, 0), 1));
        _bottomShade = Gradient((Color.FromArgb(0x4A, 0, 0, 0), 0), (Color.FromArgb(0x00, 0, 0, 0), 0.5));

        _top = Make(upper: true, fontSize, width, height);
        _bottom = Make(upper: false, fontSize, width, height);
        _topFlap = Make(upper: true, fontSize, width, height);
        _bottomFlap = Make(upper: false, fontSize, width, height);
        _topFlap.Scale.ScaleY = 1;
        _bottomFlap.Scale.ScaleY = 0;
        _topFlap.Root.RenderTransformOrigin = new Point(0.5, 1);    // charnière : bord bas du volet supérieur
        _bottomFlap.Root.RenderTransformOrigin = new Point(0.5, 0); // charnière : bord haut du volet inférieur
        _topFlap.Root.RenderTransform = _topFlap.Scale;
        _bottomFlap.Root.RenderTransform = _bottomFlap.Scale;
        _topFlap.Root.Visibility = _bottomFlap.Root.Visibility = Visibility.Collapsed;
        foreach (var half in new[] { _top, _bottom, _topFlap, _bottomFlap }) Children.Add(half.Root);
        SetRow(_bottom.Root, 1);
        SetRow(_bottomFlap.Root, 1);

        // Charnière : fine ligne sombre au milieu, avec deux petits ergots sur les bords.
        var line = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0)), IsHitTestVisible = false };
        Children.Add(line);
        SetRowSpan(line, 2);
        foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
        {
            var pin = new Border
            {
                Width = 5, Height = 14, CornerRadius = new CornerRadius(2), HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0xC8, 0, 0, 0)), IsHitTestVisible = false
            };
            Children.Add(pin);
            SetRowSpan(pin, 2);
        }

        SetResourceReference(AnimationScaleProperty, "AnimationScale");
        Loaded += (_, _) =>
        {
            if (!_subscribed) { SessionActivity.PausedChanged += OnSessionPaused; _subscribed = true; }
        };
        Unloaded += (_, _) =>
        {
            if (_subscribed) { SessionActivity.PausedChanged -= OnSessionPaused; _subscribed = false; }
            Finish();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Finish(); };
        ApplyColor(Color.FromRgb(0x2B, 0x2F, 0x3A));
    }

    public double AnimationScale { get => (double)GetValue(AnimationScaleProperty); set => SetValue(AnimationScaleProperty, value); }

    /// <summary>Texte affiché (la valeur cible si une bascule est en cours).</summary>
    public string Text => _text;

    /// <summary>Vrai pendant une bascule.</summary>
    public bool IsFlipping { get; private set; }

    /// <summary>Nombre de bascules animées démarrées depuis la création (utile aux tests).</summary>
    public int FlipsStarted { get; private set; }

    /// <summary>Vrai si une bascule peut être animée : animations du thème actives, volet affiché, session ouverte.</summary>
    public bool CanAnimate => AnimationScale > 0 && IsLoaded && IsVisible && !SessionActivity.IsPaused;

    /// <summary>Couleur de la carte : moitié haute un peu plus claire que la basse.</summary>
    public void ApplyColor(Color c)
    {
        var top = Gradient((Shade(c, 0.16), 0), (Shade(c, 0.05), 1));
        var bottom = Gradient((Shade(c, -0.05), 0), (Shade(c, -0.18), 1));
        _top.Root.Background = _topFlap.Root.Background = top;
        _bottom.Root.Background = _bottomFlap.Root.Background = bottom;
    }

    /// <summary>Affiche le texte ; si le volet est visible et les animations permises, bascule avec animation, sinon instantanément.</summary>
    public void SetText(string text)
    {
        if (text == _text) return;
        var old = _text;
        _text = text;
        if (IsFlipping) Snap(old);
        if (!CanAnimate)
        {
            Snap(text);
            return;
        }
        StartFlip(old, text);
    }

    /// <summary>Masque ou réaffiche les chiffres sans changer la mise en page.</summary>
    public void SetTextsVisible(bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Hidden;
        _top.Text.Visibility = _bottom.Text.Visibility = _topFlap.Text.Visibility = _bottomFlap.Text.Visibility = v;
    }

    // ---------- Animation ----------

    private double Seconds(double baseSeconds) => baseSeconds * Math.Clamp(AnimationScale, 0.3, 3);

    private void StartFlip(string old, string text)
    {
        var generation = ++_generation;
        IsFlipping = true;
        FlipsStarted++;
        _top.Text.Text = text;           // dessous du volet qui tombe : le nouveau haut
        _bottom.Text.Text = old;         // dessous du volet qui se déplie : l'ancien bas
        _topFlap.Text.Text = old;
        _bottomFlap.Text.Text = text;
        _topFlap.Scale.ScaleY = 1;
        _bottomFlap.Scale.ScaleY = 0;
        _topFlap.Fold.Opacity = 0;
        _bottomFlap.Fold.Opacity = 0.5;
        _topFlap.Root.Visibility = Visibility.Visible;

        var fold = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(Seconds(FoldSeconds)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }, // accélération à la chute
            FillBehavior = FillBehavior.Stop
        };
        fold.Completed += (_, _) =>
        {
            if (generation != _generation) return;
            _topFlap.Root.Visibility = Visibility.Collapsed;
            _topFlap.Scale.ScaleY = 1;
            _bottomFlap.Root.Visibility = Visibility.Visible;
            var unfold = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(Seconds(UnfoldSeconds)))
            {
                EasingFunction = new BounceEase { EasingMode = EasingMode.EaseOut, Bounces = 1, Bounciness = 5 }, // petit rebond à l'arrivée
                FillBehavior = FillBehavior.Stop
            };
            unfold.Completed += (_, _) =>
            {
                if (generation != _generation) return;
                Snap(text);
            };
            _bottomFlap.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, unfold);
            _bottomFlap.Fold.BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, 0, TimeSpan.FromSeconds(Seconds(UnfoldSeconds))) { FillBehavior = FillBehavior.Stop });
        };
        _topFlap.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, fold);
        _topFlap.Fold.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.55, TimeSpan.FromSeconds(Seconds(FoldSeconds))) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Arrête toute bascule et pose le texte immédiatement.</summary>
    private void Snap(string text)
    {
        _generation++;
        _topFlap.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _bottomFlap.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _topFlap.Fold.BeginAnimation(OpacityProperty, null);
        _bottomFlap.Fold.BeginAnimation(OpacityProperty, null);
        _topFlap.Scale.ScaleY = 1;
        _bottomFlap.Scale.ScaleY = 0;
        _topFlap.Root.Visibility = _bottomFlap.Root.Visibility = Visibility.Collapsed;
        _top.Text.Text = _bottom.Text.Text = _topFlap.Text.Text = _bottomFlap.Text.Text = text;
        IsFlipping = false;
    }

    /// <summary>Termine tout de suite une bascule en cours (animations coupées, volet masqué, session verrouillée).</summary>
    private void Finish()
    {
        if (IsFlipping) Snap(_text);
    }

    private void OnSessionPaused(bool paused)
    {
        // L'événement est statique : un volet dont le fil d'interface est terminé se désabonne au lieu de lever une erreur.
        if (Dispatcher.HasShutdownStarted)
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            _subscribed = false;
            return;
        }
        if (!paused) return;
        if (Dispatcher.CheckAccess()) Finish();
        else Dispatcher.BeginInvoke(Finish);
    }

    // ---------- Construction ----------

    private Half Make(bool upper, double fontSize, double width, double height)
    {
        var half = new Half();
        var radius = new CornerRadius(upper ? 12 : 0, upper ? 12 : 0, upper ? 0 : 12, upper ? 0 : 12);
        half.Text = new TextBlock
        {
            Text = "", FontSize = fontSize, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            FontFamily = new FontFamily("Bahnschrift SemiBold"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        TextPart.SetKey(half.Text, "digits");
        GlyphCentering.Attach(half.Text); // chiffres centrés sur leur dessin, pas sur la hauteur de ligne de la police
        // Le texte occupe toute la carte ; seule sa moitié (haute ou basse) est visible dans ce volet.
        var full = new Grid { Width = width, Height = height, VerticalAlignment = upper ? VerticalAlignment.Top : VerticalAlignment.Bottom, Children = { half.Text } };
        var clip = new Grid { ClipToBounds = true, Children = { full } };
        var shade = new Border { Background = upper ? _topShade : _bottomShade, CornerRadius = radius, IsHitTestVisible = false };
        half.Fold = new Border { Background = Brushes.Black, Opacity = 0, CornerRadius = radius, IsHitTestVisible = false };
        half.Root = new Border
        {
            CornerRadius = radius,
            BorderBrush = upper ? new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)) : null,
            BorderThickness = upper ? new Thickness(0, 1.5, 0, 0) : new Thickness(0),
            Child = new Grid { Children = { shade, clip, half.Fold } }
        };
        return half;
    }

    private static Brush Gradient(params (Color Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(s.Color, s.Offset))), new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Éclaircit (amount positif) ou assombrit (négatif) une couleur.</summary>
    private static Color Shade(Color c, double amount)
    {
        byte Channel(byte v) => (byte)Math.Clamp(amount >= 0 ? v + (255 - v) * amount : v * (1 + amount), 0, 255);
        return Color.FromArgb(c.A, Channel(c.R), Channel(c.G), Channel(c.B));
    }
}
