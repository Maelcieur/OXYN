using Oxyn.Infrastructure;

namespace Oxyn.Deck;

/// <summary>Veille de l'écran de la Switch après inactivité, recalibrage des sticks et alerte de batterie des Joy-Con.</summary>
public sealed partial class DeckController
{
    private long _lastActivity = Environment.TickCount64;
    private bool _screenAsleep;
    private bool _ignoreTouchUntilUp;
    private readonly JoyConBatteryAlert _leftBatteryAlert = new(), _rightBatteryAlert = new();

    /// <summary>Luminosité réellement demandée à la Switch : 0 pendant la veille, sinon le réglage.</summary>
    private int EffectiveBrightness => _screenAsleep ? 0 : _settings.Brightness;

    /// <summary>Un toucher ou une touche : l'écran se rallume s'il dormait. Renvoie vrai dans ce cas (ce premier contact n'agit pas).</summary>
    private bool NoteActivity()
    {
        _lastActivity = Environment.TickCount64;
        if (!_screenAsleep) return false;
        _screenAsleep = false;
        _link.Brightness = _settings.Brightness;
        WakeRender();
        return true;
    }

    /// <summary>Appelé toutes les 2 s : éteint l'écran après le délai d'inactivité choisi (0 = jamais).</summary>
    private void SleepTick()
    {
        var minutes = _settings.ScreenOffMinutes;
        if (minutes <= 0 || !_link.IsConnected || _textEntry is not null)
        {
            if (_screenAsleep) NoteActivity(); // réglage retiré ou Switch débranchée : on rallume
            return;
        }
        if (_screenAsleep || !IsIdleLongEnough(Environment.TickCount64 - _lastActivity, minutes)) return;
        _screenAsleep = true;
        _link.Brightness = 0; // commande de luminosité existante
    }

    /// <summary>Vrai si l'inactivité (ms) atteint le délai en minutes ; zéro ou négatif = jamais.</summary>
    internal static bool IsIdleLongEnough(long idleMs, int minutes) => minutes > 0 && idleMs >= minutes * 60_000L;

    /// <summary>Premier appui sur l'écran éteint : il rallume, sans lancer de tuile.</summary>
    private bool SwallowTouchForWake(DeckProtocol.TouchEvent e)
    {
        if (NoteActivity()) _ignoreTouchUntilUp = true;
        if (!_ignoreTouchUntilUp) return false;
        if (e.Type == DeckProtocol.TouchType.Up) _ignoreTouchUntilUp = false;
        return true;
    }

    /// <summary>Reprend le centre des deux sticks au prochain relevé : à lancer sticks au repos (Paramètres › Manettes).</summary>
    public void RecalibrateSticks()
    {
        _leftStick.Reset();
        _rightStick.Reset();
    }

    /// <summary>Un Joy-Con passe sous 25 % hors charge (une bulle de notification est déjà affichée, une seule par descente).</summary>
    public event Action<string, int>? JoyConBatteryLow;

    private void CheckJoyConBattery(DeckProtocol.JoyConState state, long now)
    {
        if (state.Lite) return; // pas de Joy-Con
        Check(_leftBatteryAlert, "gauche", state.LeftConnected, state.BatteryLeft);
        Check(_rightBatteryAlert, "droit", state.RightConnected, state.BatteryRight);

        void Check(JoyConBatteryAlert alert, string side, bool connected, byte raw)
        {
            var percent = DeckProtocol.JoyConState.BatteryPercent(raw, connected);
            if (!alert.Update(percent, DeckProtocol.JoyConState.BatteryCharging(raw), now)) return;
            Log.Info($"Joy-Con {side} : batterie à {percent} %");
            TrayIconService.ShowNotice($"Joy-Con {side} : batterie faible ({percent} %).");
            JoyConBatteryLow?.Invoke(side, percent);
        }
    }
}
