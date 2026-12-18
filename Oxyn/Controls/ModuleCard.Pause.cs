using System.Windows.Media;

namespace Oxyn.Controls;

// Pause des animations sans fin (respiration, pulsation, fond animé) : session verrouillée, PC en veille ou module masqué.
public partial class ModuleCard
{
    private bool _animationsPaused;
    private (ScaleTransform Scale, RotateTransform Rotate, TranslateTransform Move)? _artworkTransforms;

    /// <summary>
    /// Arrête (true) ou relance (false) les animations qui tournent indéfiniment : chaque image redessine toute la
    /// fenêtre transparente, inutile quand personne ne regarde.
    /// </summary>
    public void SetAnimationsPaused(bool paused)
    {
        if (_animationsPaused == paused) return;
        _animationsPaused = paused;

        if (paused)
        {
            _idleScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _idleScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _idleMove.BeginAnimation(TranslateTransform.YProperty, null);
            _pulseBrush?.BeginAnimation(Brush.OpacityProperty, null);
            if (_artworkTransforms is { } art)
            {
                art.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                art.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                art.Rotate.BeginAnimation(RotateTransform.AngleProperty, null);
                art.Move.BeginAnimation(TranslateTransform.XProperty, null);
                art.Move.BeginAnimation(TranslateTransform.YProperty, null);
            }
            return;
        }

        if (_appearance is not { } appearance) return;
        // Reprise : l'effet voulu est relancé (le garde « même effet » est levé) et le fond animé recréé.
        var theme = EffectiveTheme();
        var wanted = _idleEffect;
        _idleEffect = "";
        ApplyIdleEffect(wanted, theme);
        ApplyBackground();
    }
}
