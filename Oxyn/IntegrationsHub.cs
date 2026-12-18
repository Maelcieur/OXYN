using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Services d'intégration (OBS, Twitch, Voicemod) du gestionnaire de modules. La construction n'a aucun effet de bord :
/// <see cref="Start"/> branche les services sur les tuiles (<see cref="TileRuntime"/>) et abonne les changements d'état.
/// </summary>
internal sealed class IntegrationsHub : IDisposable
{
    public ObsService Obs { get; } = new();
    public TwitchService Twitch { get; } = new();
    public VoicemodService Voicemod { get; } = new(VoicemodService.LoadEmbeddedKey());

    private bool _started;

    /// <summary>Branche les services sur les tuiles et abonne les rappels d'état (une seule fois).</summary>
    public void Start(Action onObsChanged, Action onTwitchChanged, Action onVoicemodChanged)
    {
        if (_started) return;
        _started = true;
        TileRuntime.Attach(Obs, Twitch, Voicemod);
        Obs.StateChanged += onObsChanged;
        Twitch.StateChanged += onTwitchChanged;
        Voicemod.StateChanged += onVoicemodChanged;
    }

    public void Dispose()
    {
        TileRuntime.Attach(null, null, null);
        Obs.Dispose();
        Twitch.Dispose();
        Voicemod.Dispose();
    }
}
