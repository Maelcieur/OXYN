namespace Oxyn.Controls;

/// <summary>
/// Modèle du défilement continu d'une courbe, indépendant de l'interface (testable sans fenêtre). Les abscisses sont comptées en « unités »
/// (secondes d'une courbe à durée réglée, mesures d'une courbe à nombre de mesures fixe).
///
/// La courbe affichée a toujours un peu de retard sur la mesure la plus récente : la <see cref="Frame.Lead"/> est l'avance, en unités, de
/// la dernière mesure sur le bord droit au moment du dessin ; la géométrie est tracée avec la dernière mesure à droite du bord (hors cadre)
/// et glissée vers la gauche au rythme du temps. Le bord droit est donc toujours couvert par le tracé (interpolé jusqu'à la mesure), et
/// l'arrivée d'une mesure ne déplace rien : la nouvelle dernière mesure est posée à l'endroit exact où l'ancienne l'aurait été plus
/// l'écart réel entre les deux, quels que soient la gigue de l'intervalle et le moment d'arrivée.
/// </summary>
public sealed class CurveScroll
{
    /// <summary>Avance visée juste après une mesure, en intervalles : laisse de la marge si la mesure suivante est en retard.</summary>
    public const double TargetLead = 1.75;

    /// <summary>Avance maximale, en intervalles (au-delà : reprise après une pause ou un trou dans les mesures).</summary>
    public const double MaxLead = 3.0;

    /// <summary>Force du rappel vers l'avance visée (la vitesse varie doucement, jamais la position).</summary>
    private const double Gain = 0.3;

    /// <summary>Image figée de l'état au moment d'un dessin : géométrie et décalage restent cohérents tant qu'un nouveau dessin n'a pas eu lieu.</summary>
    public readonly record struct Frame(double Lead, double Origin, double Rate)
    {
        /// <summary>Unités dont la courbe a glissé vers la gauche à l'instant <paramref name="now"/> (toute l'avance si le rendu est statique).</summary>
        public double Advance(double now, bool animated)
        {
            if (!animated) return Lead;
            var advanced = (now - Origin) * Rate;
            return double.IsFinite(advanced) ? Math.Clamp(advanced, 0, Lead) : 0;
        }

        /// <summary>Vrai quand il n'y a plus rien à animer avant la mesure suivante (la dernière mesure est au bord droit).</summary>
        public bool IsSettled(double now, bool animated) => Advance(now, animated) >= Lead - 1e-9;
    }

    private double _origin;
    private double _last = double.NegativeInfinity;
    private double _rate;

    /// <summary>Avance actuelle de la dernière mesure sur le bord droit, en unités, à l'instant de la dernière mesure.</summary>
    public double Lead { get; private set; }

    /// <summary>Intervalle moyen lissé entre deux mesures, en secondes (0 tant qu'il n'y en a pas deux).</summary>
    public double Interval { get; private set; }

    /// <summary>État à reprendre pour dessiner.</summary>
    public Frame Current => new(Lead, _origin, _rate);

    /// <summary>Oublie tout (historique remplacé, changement de période).</summary>
    public void Reset()
    {
        Lead = 0;
        Interval = 0;
        _origin = 0;
        _last = double.NegativeInfinity;
        _rate = 0;
    }

    /// <summary>
    /// Enregistre l'arrivée d'une mesure à l'instant <paramref name="now"/> (secondes). <paramref name="spacing"/> : écart en unités avec la
    /// mesure précédente ; <paramref name="unitsPerInterval"/> : unités parcourues pendant un intervalle moyen (en secondes) ;
    /// <paramref name="animated"/> : faux si le rendu est statique (rien n'a glissé).
    /// </summary>
    public void Note(double now, double spacing, Func<double, double> unitsPerInterval, bool animated)
    {
        var advanced = Current.Advance(now, animated);
        if (double.IsFinite(_last)) Interval = CurveGeometry.SmoothInterval(Interval, now - _last);
        _last = now;
        var nominal = Interval > 0 ? unitsPerInterval(Interval) : 0;
        var lead = Lead - advanced + (double.IsFinite(spacing) ? Math.Max(0, spacing) : 0);
        if (nominal > 0) lead = Math.Min(lead, MaxLead * nominal);
        Lead = lead;
        _origin = now;
        // Vitesse nominale (une mesure par intervalle moyen), un peu ralentie si l'avance est sous la cible et accélérée si elle la dépasse :
        // l'avance reste bornée sans jamais déplacer la courbe d'un coup.
        _rate = nominal > 0
            ? nominal / Interval * Math.Clamp(1 + Gain * (Lead / nominal - TargetLead), 0.6, 1.5)
            : 0;
    }
}
