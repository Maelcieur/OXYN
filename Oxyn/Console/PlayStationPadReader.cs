using HidSharp;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode;

/// <summary>Manette lue en HID sur un thread de fond (Switch, PlayStation) : dernier état décodé, prête à être fermée.</summary>
internal interface IHidPad
{
    string Path { get; }
    string Name { get; }
    ControllerKind Kind { get; }
    /// <summary>Faux : la manette annonce une batterie fixe ou absente (affichée comme inconnue).</summary>
    bool RealBattery { get; }
    GamepadDecoder.SwitchInput? Latest { get; }
    /// <summary>Mêmes boutons au format XInput (combinaisons de lancement et de volume).</summary>
    GamepadDecoder.XInputLike? LatestXInput { get; }
    bool Dead { get; }
    void Close();
}

/// <summary>
/// Lecture d'une manette PlayStation (DualShock 4, DualSense) par HID, en USB ou en Bluetooth : le rapport d'entrée est
/// décodé par <see cref="GamepadDecoder.ParsePlayStation"/>. Aucune commande n'est envoyée à la manette (pas de
/// vibration ni de barre lumineuse) : OXYN ne fait que lire. Une manette prise en exclusivité (Steam, DS4Windows) est
/// signalée une fois dans le journal puis ignorée.
/// </summary>
internal sealed class PlayStationPadReader : IHidPad
{
    private static readonly (int Vid, int Pid, ControllerKind Kind, string Name)[] Models =
    {
        (0x054C, 0x05C4, ControllerKind.DualShock4, "Manette DualShock 4"),
        (0x054C, 0x09CC, ControllerKind.DualShock4, "Manette DualShock 4"),
        (0x054C, 0x0BA0, ControllerKind.DualShock4, "Manette DualShock 4"),   // adaptateur USB sans fil Sony
        (0x054C, 0x0CE6, ControllerKind.DualSense, "Manette DualSense"),
        (0x054C, 0x0DF2, ControllerKind.DualSense, "Manette DualSense Edge"),
    };

    /// <summary>Ouvre les manettes PlayStation branchées qui ne sont pas encore dans <paramref name="pads"/> (appelant : verrou pris).</summary>
    public static void Scan(Dictionary<string, IHidPad> pads)
    {
        try
        {
            foreach (var (vid, pid, kind, name) in Models)
            {
                foreach (var dev in DeviceList.Local.GetHidDevices(vid, pid))
                {
                    var path = dev.DevicePath;
                    if (pads.ContainsKey(path)) continue;
                    if (!dev.TryOpen(out HidStream stream))
                    {
                        Log.WarnOnce("gamepad-hid-" + path, $"{name} : ouverture impossible (utilisée par Steam ou DS4Windows ?)");
                        continue;
                    }
                    var pad = new PlayStationPadReader(path, name, kind, stream);
                    pads[path] = pad;
                    pad.Start();
                    Log.Info($"Mode console : {name} détectée (HID, USB ou Bluetooth).");
                }
            }
        }
        catch (Exception ex)
        {
            Log.WarnOnce("gamepad-scan-ps", "Recherche des manettes PlayStation impossible", ex);
        }
    }

    // ---------- Une manette ----------

    private readonly HidStream _stream;
    private volatile bool _closed;
    private volatile GamepadDecoder.SwitchInput? _latest;
    private volatile GamepadDecoder.XInputLike? _latestXInput;
    private volatile bool _dead;

    public string Path { get; }
    public string Name { get; }
    public ControllerKind Kind { get; }
    public bool RealBattery => true;
    public GamepadDecoder.SwitchInput? Latest => _latest;
    public GamepadDecoder.XInputLike? LatestXInput => _latestXInput;
    public bool Dead => _dead;

    private PlayStationPadReader(string path, string name, ControllerKind kind, HidStream stream)
    {
        Path = path; Name = name; Kind = kind; _stream = stream;
        _stream.ReadTimeout = 500;
    }

    private void Start() => new Thread(Read) { IsBackground = true, Name = "Oxyn.PlayStationPad" }.Start();

    public void Close()
    {
        _closed = true;
        try { _stream.Dispose(); } catch { /* attendu : ressource déjà libérée ou fermée */ }
    }

    private void Read()
    {
        try
        {
            var buf = new byte[Math.Max(_stream.Device.GetMaxInputReportLength(), 78)];
            while (!_closed)
            {
                int n;
                try { n = _stream.Read(buf, 0, buf.Length); }
                catch (TimeoutException) { continue; }
                if (n <= 0) continue;
                if (GamepadDecoder.ParsePlayStation(buf, n, Kind) is not { } input) continue;
                _latest = input.Input;
                _latestXInput = input.XInput;
            }
        }
        catch (Exception ex)
        {
            if (!_closed) Log.WarnOnce("gamepad-read-" + Path, $"{Name} : lecture interrompue", ex);
        }
        _dead = true;
    }
}
