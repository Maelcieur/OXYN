using System.Windows;
using System.Windows.Media.Animation;
using Oxyn.Services;

namespace Oxyn.Controls;

/// <summary>
/// Base des éléments dessinés (Lune, soleil, anneau de la qualité de l'air) qui s'animent comme <see cref="WeatherIcon"/> : une seule
/// animation (<see cref="Phase"/> de 0 à 1 en boucle) pilote le dessin, et elle s'arrête quand l'option du module est décochée, que le
/// réglage d'animation du thème ou du module est coupé (ressource AnimationScale à 0), que l'élément est masqué ou que la session est verrouillée.
/// Les transitions ponctuelles (<see cref="Transition"/>) suivent les mêmes règles : sans animation possible, la valeur est posée directement.
/// </summary>
public abstract class PhasedElement : FrameworkElement
{
    public static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(nameof(Phase), typeof(double),
        typeof(PhasedElement), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Vrai tant que le dessin suit <see cref="Phase"/> ; faux : dessin d'origine, immobile.</summary>
    public static readonly DependencyProperty MotionProperty = DependencyProperty.Register(nameof(Motion), typeof(bool),
        typeof(PhasedElement), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Option du module : animation permise (en plus du réglage du thème).</summary>
    public static readonly DependencyProperty AnimatedProperty = DependencyProperty.Register(nameof(Animated), typeof(bool),
        typeof(PhasedElement), new PropertyMetadata(true, (d, _) => ((PhasedElement)d).UpdateMotion()));

    /// <summary>Échelle d'animation du thème effectif (ressource AnimationScale) : 0 = animations désactivées, plus grand = plus lent.</summary>
    public static readonly DependencyProperty AnimationScaleProperty = DependencyProperty.Register(nameof(AnimationScale), typeof(double),
        typeof(PhasedElement), new PropertyMetadata(1.0, (d, _) => ((PhasedElement)d).UpdateMotion()));

    public double Phase { get => (double)GetValue(PhaseProperty); set => SetValue(PhaseProperty, value); }
    public bool Motion { get => (bool)GetValue(MotionProperty); set => SetValue(MotionProperty, value); }
    public bool Animated { get => (bool)GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }
    public double AnimationScale { get => (double)GetValue(AnimationScaleProperty); set => SetValue(AnimationScaleProperty, value); }

    private bool _running;
    private double _runningScale;

    protected PhasedElement()
    {
        SetResourceReference(AnimationScaleProperty, "AnimationScale");
        Loaded += (_, _) =>
        {
            SessionActivity.PausedChanged += OnSessionPaused;
            UpdateMotion();
            OnShown();
        };
        Unloaded += (_, _) =>
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            StopMotion();
        };
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    /// <summary>Durée d'un cycle de <see cref="Phase"/>, en secondes, avant l'échelle d'animation ; 0 ou moins : pas de mouvement continu.</summary>
    protected abstract double CycleSeconds { get; }

    /// <summary>Cadence de l'animation continue (images par seconde).</summary>
    protected virtual int FrameRate => 24;

    /// <summary>Appelé une fois l'élément affiché (animation d'entrée éventuelle).</summary>
    protected virtual void OnShown() { }

    /// <summary>Appelé quand le mouvement continu s'arrête : l'élément reprend son dessin d'origine.</summary>
    protected virtual void OnMotionStopped() { }

    /// <summary>Vrai si une animation peut tourner : option cochée, animations du thème actives, élément affiché, session ouverte.</summary>
    public bool CanAnimate => Animated && AnimationScale > 0 && IsLoaded && IsVisible && !SessionActivity.IsPaused;

    private void OnSessionPaused(bool paused)
    {
        // L'événement est statique : un élément dont le fil d'interface est terminé se désabonne au lieu de lever une erreur.
        if (Dispatcher.HasShutdownStarted)
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            return;
        }
        if (Dispatcher.CheckAccess()) UpdateMotion();
        else Dispatcher.BeginInvoke(UpdateMotion);
    }

    /// <summary>Relance ou arrête le mouvement continu selon les conditions courantes.</summary>
    protected void UpdateMotion()
    {
        if (!CanAnimate || CycleSeconds <= 0)
        {
            StopMotion();
            return;
        }
        var scale = Math.Clamp(AnimationScale, 0.3, 3);
        if (_running && Math.Abs(_runningScale - scale) < 1e-9) return;
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(CycleSeconds * scale)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(animation, FrameRate);
        BeginAnimation(PhaseProperty, animation);
        Motion = true;
        _running = true;
        _runningScale = scale;
    }

    private void StopMotion()
    {
        if (!_running && !Motion) return;
        BeginAnimation(PhaseProperty, null);
        Phase = 0;
        Motion = false;
        _running = false;
        OnMotionStopped();
    }

    /// <summary>
    /// Fait glisser une propriété de <paramref name="from"/> à <paramref name="to"/> avec une courbe douce (durée avant échelle du thème).
    /// Si l'animation n'est pas permise, la valeur finale est posée tout de suite. Renvoie vrai si une animation a démarré.
    /// </summary>
    protected bool Transition(DependencyProperty property, double from, double to, double seconds, Action<double>? done = null)
    {
        if (!CanAnimate || Math.Abs(to - from) < 1e-9)
        {
            BeginAnimation(property, null);
            SetValue(property, to);
            done?.Invoke(to);
            return false;
        }
        var animation = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds * Math.Clamp(AnimationScale, 0.3, 3)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        animation.Completed += (_, _) =>
        {
            SetValue(property, to); // FillBehavior.Stop : la valeur de base reprend la valeur finale
            done?.Invoke(to);
        };
        SetValue(property, from);
        BeginAnimation(property, animation);
        return true;
    }

    /// <summary>Arrête une transition en cours et pose la valeur.</summary>
    protected void Snap(DependencyProperty property, double value)
    {
        BeginAnimation(property, null);
        SetValue(property, value);
    }
}
