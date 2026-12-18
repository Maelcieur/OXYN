using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Oxyn.Services;

namespace Oxyn.Controls;

/// <summary>
/// Base des graphes d'historique (courbe réseau, températures). Le fond (repères) est dessiné par l'élément ; les courbes le sont dans un
/// visuel enfant, redessiné seulement à l'arrivée d'une mesure et décalé par une simple translation entre deux mesures : la courbe glisse
/// sans sauter (environ 30 images par seconde). Le glissement s'arrête, et le rendu redevient statique, quand les animations sont coupées
/// (ressource AnimationScale à 0), que l'élément est masqué ou hors de l'arbre visuel, ou que la session est verrouillée.
/// </summary>
public abstract class CurveElement : FrameworkElement
{
    /// <summary>Cadence maximale du glissement (images par seconde).</summary>
    public const int FrameRate = 30;

    /// <summary>Échelle d'animation du thème effectif (ressource AnimationScale) : 0 = animations désactivées.</summary>
    public static readonly DependencyProperty AnimationScaleProperty = DependencyProperty.Register(nameof(AnimationScale), typeof(double),
        typeof(CurveElement), new PropertyMetadata(1.0, (d, _) => ((CurveElement)d).UpdateScroll()));

    /// <summary>Lissage des courbes (ressource « GraphSmoothing » : None, Light ou Strong).</summary>
    public static readonly DependencyProperty SmoothingProperty = DependencyProperty.Register(nameof(Smoothing), typeof(string),
        typeof(CurveElement), new FrameworkPropertyMetadata("Light", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Opacité du haut du dégradé sous la courbe (ressource « GraphFillOpacity »).</summary>
    public static readonly DependencyProperty FillOpacityProperty = DependencyProperty.Register(nameof(FillOpacity), typeof(double),
        typeof(CurveElement), new FrameworkPropertyMetadata(0.35, FrameworkPropertyMetadataOptions.AffectsRender));

    public double AnimationScale { get => (double)GetValue(AnimationScaleProperty); set => SetValue(AnimationScaleProperty, value); }
    public string Smoothing { get => (string)GetValue(SmoothingProperty); set => SetValue(SmoothingProperty, value); }
    public double FillOpacity { get => (double)GetValue(FillOpacityProperty); set => SetValue(FillOpacityProperty, value); }

    private readonly ContainerVisual _host = new();
    private readonly DrawingVisual _curves = new();
    private readonly DrawingVisual _live = new();
    private readonly TranslateTransform _shift = new();
    private readonly CurveScroll _motion = new();
    private CurveScroll.Frame _frame;
    private Size _size;
    private DispatcherTimer? _timer;
    private bool _subscribed;

    protected CurveElement()
    {
        _curves.Transform = _shift;
        _host.Children.Add(_curves);
        AddVisualChild(_host);
        SetResourceReference(AnimationScaleProperty, "AnimationScale");
        SetResourceReference(SmoothingProperty, "GraphSmoothing");
        SetResourceReference(FillOpacityProperty, "GraphFillOpacity");
        Loaded += (_, _) =>
        {
            if (!_subscribed) { SessionActivity.PausedChanged += OnSessionPaused; _subscribed = true; }
            UpdateScroll();
        };
        Unloaded += (_, _) =>
        {
            if (_subscribed) { SessionActivity.PausedChanged -= OnSessionPaused; _subscribed = false; }
            StopScroll();
        };
        IsVisibleChanged += (_, _) => UpdateScroll();
    }

    /// <summary>Horloge en secondes ; remplaçable pour les tests.</summary>
    public Func<double> Clock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Vrai tant que le minuteur du glissement tourne.</summary>
    public bool IsScrolling => _timer is { IsEnabled: true };

    /// <summary>Vrai si l'élément est abonné à l'état de la session (de son chargement à son déchargement).</summary>
    public bool IsSubscribed => _subscribed;

    /// <summary>Décalage actuel de la courbe en pixels (négatif : vers la gauche ; la géométrie est tracée avec la dernière mesure à droite du bord).</summary>
    public double ScrollShift => _shift.X;

    /// <summary>Intervalle moyen mesuré entre deux mesures, en secondes (0 tant qu'il n'y en a pas deux).</summary>
    public double SampleInterval => _motion.Interval;

    /// <summary>Avance de la dernière mesure sur le bord droit au dernier dessin, en unités (secondes ou mesures).</summary>
    public double ScrollLead => _frame.Lead;

    /// <summary>Avance utilisée pour tracer la géométrie courante (à lire dans <see cref="DrawCurves"/>).</summary>
    protected double Lead => _frame.Lead;

    /// <summary>Vrai si le glissement peut tourner : animations du thème actives, élément chargé et visible, session ouverte.</summary>
    public bool CanScroll => AnimationScale > 0 && IsLoaded && IsVisible && !SessionActivity.IsPaused;

    // ---------- À fournir ----------

    /// <summary>Repères et graduations, derrière les courbes.</summary>
    protected abstract void DrawBackdrop(DrawingContext dc, double width, double height);

    /// <summary>
    /// Courbes ; rien n'est dessiné s'il y a moins de deux mesures. La dernière mesure est posée <see cref="Lead"/> unités à droite du bord
    /// droit de la zone (abscisse = bord + (Lead - ancienneté) × <see cref="PixelsPerUnit"/>) ; la mesure précédant la fenêtre est incluse.
    /// </summary>
    protected abstract void DrawCurves(DrawingContext dc, double width, double height);

    /// <summary>Zone où les courbes sont visibles (le reste est rogné pendant le glissement).</summary>
    protected abstract Rect PlotRect(double width, double height);

    /// <summary>Largeur en pixels d'une unité (seconde d'une courbe à durée réglée, mesure d'une courbe à nombre de mesures fixe).</summary>
    protected abstract double PixelsPerUnit(double width, double height);

    /// <summary>Unités parcourues pendant un intervalle moyen de <paramref name="intervalSeconds"/> secondes (cette durée, ou 1 mesure).</summary>
    protected abstract double UnitsPerInterval(double intervalSeconds);

    /// <summary>Écart en unités entre les deux dernières mesures (0 s'il y en a moins de deux).</summary>
    protected abstract double LatestSpacing();

    /// <summary>Vrai si <see cref="DrawLive"/> a quelque chose à dessiner (point au bord droit).</summary>
    protected virtual bool HasLive => false;

    /// <summary>Point « vivant » au bord droit, hors du visuel glissant : redessiné à chaque image. <paramref name="advancePx"/> : glissement en pixels.</summary>
    protected virtual void DrawLive(DrawingContext dc, double width, double height, double advancePx) { }

    /// <summary>Largeur en pixels d'un intervalle entre deux mesures de <paramref name="intervalSeconds"/> secondes.</summary>
    protected double ScrollStep(double width, double height, double intervalSeconds)
        => PixelsPerUnit(width, height) * UnitsPerInterval(intervalSeconds);

    /// <summary>Oublie le rythme des mesures (historique remplacé, période modifiée) ; le rendu devient statique jusqu'à deux nouvelles mesures.</summary>
    protected void ResetScroll()
    {
        _motion.Reset();
        InvalidateVisual();
        UpdateScroll();
    }

    /// <summary>Fondu d'apparition au début d'un historique incomplet : largeur conseillée pour la zone de tracé <paramref name="plotWidth"/>.</summary>
    protected static double FadeWidth(double plotWidth) => Math.Clamp(plotWidth * 0.12, 12, 48);

    // ---------- Dessin ----------

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index)
        => index switch { 0 => _host, 1 => _live, _ => throw new ArgumentOutOfRangeException(nameof(index)) };

    protected sealed override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        _frame = _motion.Current;
        _size = new Size(w, h);
        if (w <= 0 || h <= 0)
        {
            using (_curves.RenderOpen()) { }
            using (_live.RenderOpen()) { }
            return;
        }
        DrawBackdrop(dc, w, h);
        var clip = new RectangleGeometry(PlotRect(w, h));
        clip.Freeze();
        _host.Clip = clip;
        using (var curves = _curves.RenderOpen()) DrawCurves(curves, w, h);
        ApplyShift(force: true);
    }

    /// <summary>Enregistre l'arrivée d'une mesure : replace la dernière mesure, redessine, et lance le glissement si possible.</summary>
    protected void NoteSample()
    {
        _motion.Note(Clock(), LatestSpacing(), UnitsPerInterval, CanScroll);
        InvalidateVisual();
        UpdateScroll();
    }

    // ---------- Glissement ----------

    /// <summary>Glissement en pixels à cet instant (toute l'avance quand le rendu est statique : la dernière mesure est au bord).</summary>
    private double AdvancePixels()
    {
        // Dernière taille dessinée : un élément masqué n'a plus de taille, mais son décalage doit rester celui de sa géométrie.
        double w = _size.Width, h = _size.Height;
        if (w <= 0 || h <= 0) return 0;
        return _frame.Advance(Clock(), CanScroll) * PixelsPerUnit(w, h);
    }

    private void ApplyShift(bool force = false)
    {
        var advance = AdvancePixels();
        var shift = -advance;
        if (!force && !(Math.Abs(shift - _shift.X) > 0.02) && !(shift == 0 && _shift.X != 0)) return;
        _shift.X = shift;
        using var live = _live.RenderOpen();
        if (HasLive && _size.Width > 0 && _size.Height > 0) DrawLive(live, _size.Width, _size.Height, advance);
    }

    /// <summary>Vrai quand la dernière mesure est au bord droit (dessinée et à venir) : rien à animer avant la mesure suivante.</summary>
    private bool Settled => _frame.IsSettled(Clock(), CanScroll) && _motion.Current.IsSettled(Clock(), CanScroll);

    /// <summary>Image du glissement ; arrête le minuteur une fois la dernière mesure arrivée au bord.</summary>
    public void TickScroll()
    {
        ApplyShift();
        if (Settled) _timer?.Stop();
    }

    protected void UpdateScroll()
    {
        if (!CanScroll || !(_motion.Interval > 0))
        {
            StopScroll();
            return;
        }
        ApplyShift();
        if (Settled) return;
        _timer ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / FrameRate) };
        if (_timer.IsEnabled) return;
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e) => TickScroll();

    private void StopScroll()
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }
        ApplyShift();
    }

    private void OnSessionPaused(bool paused)
    {
        // L'événement est statique : un élément dont le fil d'interface est terminé se désabonne au lieu de lever une erreur.
        if (Dispatcher.HasShutdownStarted)
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            _subscribed = false;
            return;
        }
        if (Dispatcher.CheckAccess()) UpdateScroll();
        else Dispatcher.BeginInvoke(UpdateScroll);
    }
}
