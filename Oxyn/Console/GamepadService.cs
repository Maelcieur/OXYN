using System.Runtime.InteropServices;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using Oxyn.Services.ConsoleMode;

namespace Oxyn.ConsoleMode;

/// <summary>
/// Service UNIQUE des manettes (thread de fond) : Xbox via XInput, Switch Pro / Joy-Con et DualShock 4 / DualSense via
/// HID (HidSharp), USB ou Bluetooth. Deux usages, un seul sondage :
/// - interface TV (<see cref="AttachUi"/>) : ~60 Hz, évènements de navigation envoyés sur le Dispatcher fourni, batteries ;
/// - veille permanente : 20 Hz, seulement la combinaison de lancement du mode console (<see cref="ComboTriggered"/>) et
///   les crans de volume (<see cref="VolumeStep"/>), sans aucun évènement d'interface.
/// Ne plante jamais si une manette est prise par Steam.
/// </summary>
public sealed class GamepadService : IDisposable
{
    private const int RepeatDelayMs = 400, RepeatIntervalMs = 120, GuideLongMs = 1000;
    private const ushort BtnBack = 0x0020;
    private const PadButtons Directions = PadButtons.Up | PadButtons.Down | PadButtons.Left | PadButtons.Right;

    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private readonly Dictionary<string, IHidPad> _hidPads = new();
    private IReadOnlyList<ControllerInfo> _controllers = Array.Empty<ControllerInfo>();
    private volatile Thread? _thread;
    private volatile bool _running;

    private int _uiCount;

    public GamepadService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Combinaison de lancement du mode console (identifiant, voir <see cref="GamepadComboWatcher.Combos"/>) ; null ou « Off » = aucune.</summary>
    public Func<string>? ComboProvider { get; set; }

    /// <summary>Combinaison faite (levé sur le thread de sondage) ; une seule fois par appui, puis 3 s de pause.</summary>
    public event Action? ComboTriggered;

    /// <summary>View ⧉ + RT (+1) / View ⧉ + LT (-1) : volume, répété tant qu'on appuie (thread de sondage).</summary>
    public event Action<int>? VolumeStep;

    /// <summary>Active la combinaison de volume (mode console seulement).</summary>
    public volatile bool VolumeEnabled;

    /// <summary>L'île affiche la batterie des manettes : elle est lue même sans interface TV.</summary>
    public volatile bool BatteryWanted;

    /// <summary>
    /// Une interface (la fenêtre console) utilise le service : sondage rapide et évènements de navigation. À rappeler avec
    /// <see cref="DetachUi"/> quand elle se ferme (le service continue alors seulement la veille de la combinaison).
    /// </summary>
    public void AttachUi() => Interlocked.Increment(ref _uiCount);

    public void DetachUi()
    {
        if (Interlocked.Decrement(ref _uiCount) < 0) Interlocked.Exchange(ref _uiCount, 0);
    }

    /// <summary>Navigation : direction (avec répétition), A, B, X, Y, Menu, Guide (relâché court), onglets.</summary>
    public event Action<PadButtons>? ButtonPressed;
    /// <summary>Appui long (1 s) sur Guide / Home.</summary>
    public event Action? GuideLongPressed;
    /// <summary>La liste des manettes ou une batterie a changé.</summary>
    public event Action? ControllersChanged;

    public IReadOnlyList<ControllerInfo> Controllers { get { lock (_gate) return _controllers; } }

    private volatile bool _held;

    /// <summary>Une touche, une gâchette ou un stick est enfoncé sur une manette (dernier sondage).</summary>
    public bool AnyHeld => _held;

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Oxyn.Gamepad", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(500);
        _thread = null;
        CloseHidPads();
    }

    private void CloseHidPads()
    {
        lock (_gate)
        {
            foreach (var p in _hidPads.Values) p.Close();
            _hidPads.Clear();
        }
    }

    public void Dispose() => Stop();

    // ---------- Vibration ----------

    private volatile int _activeSlot = -1;
    private int _rumbleGen;

    /// <summary>
    /// Vibration de la manette Xbox utilisée : moteurs gauche (grave) et droit (aigu) de 0 à 1, pendant <paramref name="ms"/>.
    /// Sans effet sur les manettes Switch.
    /// </summary>
    public void Rumble(double low, double high, int ms)
    {
        var slot = _activeSlot;
        if (slot < 0 || !XInput.Available) return;
        var gen = Interlocked.Increment(ref _rumbleGen);
        XInput.SetVibration((uint)slot, low, high);
        _ = Task.Delay(ms).ContinueWith(_ =>
        {
            if (gen == Volatile.Read(ref _rumbleGen)) XInput.SetVibration((uint)slot, 0, 0);
        });
    }

    // ---------- Boucle ----------

    private void Loop()
    {
        var xinput = new bool[4];
        var xinputCheck = new long[4];
        var xinputBattery = new (int Percent, bool Wired)[4];
        var xinputBatteryAt = new long[4];
        var prev = PadButtons.None;
        var wasCombo = false;
        long comboPauseUntil = 0, comboVolNext = 0;
        var comboVolPrev = 0;
        long nextRepeat = 0, guideSince = 0, volRepeat = 0;
        var guideLongDone = false;
        long lastScan = -10000, lastBt = -60000;
        var btXbox = new List<int>();          // batteries Bluetooth des manettes Xbox (ordre d'énumération)
        Task<List<int>>? btRead = null;        // lecture SetupAPI lente : hors du thread de sondage
        string? activeId = null;
        var xinputOk = XInput.Available;
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var me = Thread.CurrentThread;
        while (_running && _thread == me)   // un Stop() suivi d'un Start() rapide ne laisse pas deux boucles
        {
            try
            {
                var now = sw.ElapsedMilliseconds;
                var ui = Volatile.Read(ref _uiCount) > 0;
                var comboMask = GamepadComboWatcher.MaskOf(ComboProvider?.Invoke());
                if (!ui && comboMask == 0 && !VolumeEnabled && !BatteryWanted)
                {
                    // Rien à surveiller : les lecteurs HID sont libérés, on se réveille une fois par seconde.
                    CloseHidPads();
                    Thread.Sleep(1000);
                    continue;
                }
                var combined = PadButtons.None;
                var list = new List<ControllerInfo>();
                var comboDown = false;
                var comboVol = 0;

                if ((ui || BatteryWanted) && xinputOk && btRead == null && now - lastBt >= 30000)
                {
                    lastBt = now;
                    btRead = Task.Run(() => BluetoothBattery.Read().Where(e => BluetoothBattery.IsXboxName(e.Name)).Select(e => e.Percent).ToList());
                }
                if (btRead is { IsCompleted: true })
                {
                    if (btRead.Status == TaskStatus.RanToCompletion) btXbox = btRead.Result;
                    else Log.WarnOnce("gamepad-bt", "Batterie Bluetooth des manettes", btRead.Exception);
                    btRead = null;
                }

                if (xinputOk)
                {
                    var xboxIndex = 0;
                    for (uint i = 0; i < 4; i++)
                    {
                        if (!xinput[i] && now - xinputCheck[i] < 2000) continue;   // les emplacements vides coûtent cher
                        xinputCheck[i] = now;
                        if (!XInput.TryGetState(i, out var st))
                        {
                            xinput[i] = false;
                            continue;
                        }
                        if (!xinput[i]) Log.Info($"Mode console : manette Xbox détectée (emplacement {i + 1}, Guide {(XInput.HasGuide ? "lu" : "non lu")}).");
                        xinput[i] = true;
                        // Combinaison de lancement et volume : boutons XInput bruts (View = Back, Menu = Start).
                        if (comboMask != 0 && (st.Buttons & comboMask) == comboMask) comboDown = true;
                        if ((st.Buttons & BtnBack) != 0) comboVol = st.RT > 160 ? 1 : st.LT > 160 ? -1 : comboVol;
                        var pad = GamepadDecoder.FromXInput(st.Buttons, st.LX, st.LY, st.LT, st.RT);
                        combined |= pad;
                        if (pad != PadButtons.None) activeId = $"xinput{i}";
                        if (now - xinputBatteryAt[i] > 5000 || xinputBatteryAt[i] == 0)
                        {
                            xinputBatteryAt[i] = Math.Max(now, 1);
                            xinputBattery[i] = XInput.ReadBattery(i);
                        }
                        var (pct, wired) = xinputBattery[i];
                        // Bluetooth : XInput ne connaît pas la batterie, Windows si (même valeur que les Paramètres).
                        if (pct < 0 && !wired && xboxIndex < btXbox.Count) pct = btXbox[xboxIndex];
                        xboxIndex++;
                        list.Add(new ControllerInfo($"xinput{i}", "Manette Xbox", ControllerKind.Xbox, pct, false, wired));
                    }
                }

                if (now - lastScan >= 3000) { lastScan = now; ScanHid(); }
                lock (_gate)
                {
                    foreach (var p in _hidPads.Values.ToList())
                    {
                        if (p.Dead) { p.Close(); _hidPads.Remove(p.Path); continue; }
                        if (p.LatestXInput is { } x)
                        {
                            if (comboMask != 0 && (x.Buttons & comboMask) == comboMask) comboDown = true;
                            if ((x.Buttons & BtnBack) != 0) comboVol = x.RT > 160 ? 1 : x.LT > 160 ? -1 : comboVol;
                        }
                        var inp = p.Latest;
                        if (inp == null) continue;
                        combined |= inp.Buttons;
                        if (inp.Buttons != PadButtons.None) activeId = p.Path;
                        list.Add(new ControllerInfo(p.Path, p.Name, p.Kind, p.RealBattery ? inp.BatteryPercent : -1, p.RealBattery && inp.Charging, inp.Wired));
                    }
                }
                // Manette active : la dernière qui a servi, sinon la première connectée.
                if (activeId == null || !list.Any(c => c.Id == activeId)) activeId = list.FirstOrDefault()?.Id;
                _activeSlot = activeId != null && activeId.StartsWith("xinput") && int.TryParse(activeId[6..], out var slotNo) ? slotNo
                    : list.FirstOrDefault(c => c.Id.StartsWith("xinput")) is { } firstPad && int.TryParse(firstPad.Id[6..], out var s2) ? s2 : -1;
                for (var k = 0; k < list.Count; k++)
                    if (list[k].Id == activeId) list[k] = list[k] with { Active = true };
                UpdateControllers(list, ui);
                _held = combined != PadButtons.None;

                // Combinaison de lancement : un seul déclenchement par appui, puis 3 s de pause.
                // Volume : 1er cran tout de suite, puis un cran toutes les 150 ms après 400 ms.
                if (!VolumeEnabled) comboVol = 0;
                if (comboVol != 0 && (comboVol != comboVolPrev || now >= comboVolNext))
                {
                    comboVolNext = now + (comboVol != comboVolPrev ? 400 : 150);
                    VolumeStep?.Invoke(comboVol);
                }
                comboVolPrev = comboVol;
                if (comboDown && !wasCombo && now >= comboPauseUntil)
                {
                    comboPauseUntil = now + 3000;
                    Log.Info("Mode console : combinaison de la manette détectée.");
                    ComboTriggered?.Invoke();
                }
                wasCombo = comboDown;

                // Guide : court = évènement au relâchement, long = évènement à 1 s.
                var guideDown = (combined & PadButtons.Guide) != 0;
                if (guideDown && (prev & PadButtons.Guide) == 0) { guideSince = now; guideLongDone = false; }
                if (guideDown && !guideLongDone && now - guideSince >= GuideLongMs)
                {
                    guideLongDone = true;
                    if (ui) Post(() => GuideLongPressed?.Invoke());
                }
                if (!guideDown && (prev & PadButtons.Guide) != 0 && !guideLongDone)
                    if (ui) Post(() => ButtonPressed?.Invoke(PadButtons.Guide));

                var pressed = combined & ~prev & ~PadButtons.Guide;
                foreach (var b in new[] { PadButtons.A, PadButtons.B, PadButtons.X, PadButtons.Y, PadButtons.Menu, PadButtons.PrevTab, PadButtons.NextTab })
                    if ((pressed & b) != 0) { var bb = b; if (ui) Post(() => ButtonPressed?.Invoke(bb)); }

                // Directions avec répétition (une seule direction à la fois : priorité haut, bas, gauche, droite).
                var dir = PadButtons.None;
                foreach (var d in new[] { PadButtons.Up, PadButtons.Down, PadButtons.Left, PadButtons.Right })
                    if ((combined & d) != 0) { dir = d; break; }
                var prevDir = PadButtons.None;
                foreach (var d in new[] { PadButtons.Up, PadButtons.Down, PadButtons.Left, PadButtons.Right })
                    if ((prev & d) != 0) { prevDir = d; break; }
                if (dir != PadButtons.None)
                {
                    if (dir != prevDir) { nextRepeat = now + RepeatDelayMs; var dd = dir; if (ui) Post(() => ButtonPressed?.Invoke(dd)); }
                    else if (now >= nextRepeat) { nextRepeat = now + RepeatIntervalMs; var dd = dir; if (ui) Post(() => ButtonPressed?.Invoke(dd)); }
                }
                // Volume (gâchettes) : répété tant qu'on appuie.
                var vol = (combined & PadButtons.VolumeUp) != 0 ? PadButtons.VolumeUp : (combined & PadButtons.VolumeDown) != 0 ? PadButtons.VolumeDown : PadButtons.None;
                var prevVol = prev & (PadButtons.VolumeUp | PadButtons.VolumeDown);
                if (vol != PadButtons.None)
                {
                    if (vol != prevVol) { volRepeat = now + RepeatDelayMs; var vv = vol; if (ui) Post(() => ButtonPressed?.Invoke(vv)); }
                    else if (now >= volRepeat) { volRepeat = now + 150; var vv = vol; if (ui) Post(() => ButtonPressed?.Invoke(vv)); }
                }
                prev = combined & (Directions | PadButtons.Guide | PadButtons.A | PadButtons.B | PadButtons.X | PadButtons.Y
                    | PadButtons.Menu | PadButtons.PrevTab | PadButtons.NextTab | PadButtons.VolumeUp | PadButtons.VolumeDown);
            }
            catch (Exception ex)
            {
                Log.WarnOnce("gamepad-loop", "Erreur du sondage des manettes", ex);
            }
            // Batterie seule à lire : une fois par seconde suffit.
            var idle = !VolumeEnabled && GamepadComboWatcher.MaskOf(ComboProvider?.Invoke()) == 0;
            Thread.Sleep(Volatile.Read(ref _uiCount) > 0 ? 16 : idle ? 1000 : 50);
        }
        // Stop() n'attend que 500 ms : une manette ajoutée par un scan encore en cours est fermée ici.
        lock (_gate)
        {
            if (_thread != null) return;
            foreach (var p in _hidPads.Values) p.Close();
            _hidPads.Clear();
        }
    }

    private void Post(Action a)
    {
        try { _dispatcher.BeginInvoke(a); } catch { /* attendu : application en cours de fermeture */ }
    }

    private void UpdateControllers(List<ControllerInfo> list, bool ui)
    {
        bool changed;
        lock (_gate)
        {
            changed = !_controllers.SequenceEqual(list);
            if (changed) _controllers = list;
        }
        if (changed && ui) Post(() => ControllersChanged?.Invoke());
    }

    // ---------- Switch et PlayStation (HID) ----------

    private void ScanHid()
    {
        lock (_gate)
        {
            SwitchPadReader.Scan(_hidPads);
            PlayStationPadReader.Scan(_hidPads);
        }
    }

    // ---------- XInput ----------

    private static class XInput
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct State
        {
            public uint Packet;
            public ushort Buttons;
            public byte LT, RT;
            public short LX, LY, RX, RY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Battery { public byte Type; public byte Level; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint GetState(uint user, out State state);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
        private static extern uint GetBattery(uint user, byte devType, out Battery info);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string name);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetProcAddress(IntPtr module, IntPtr ordinal);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint GetStateExDelegate(uint user, out State state);

        private static readonly GetStateExDelegate? GetStateEx = LoadEx();
        public static bool Available { get; private set; } = Probe();
        public static bool HasGuide => GetStateEx != null;

        private static GetStateExDelegate? LoadEx()
        {
            try
            {
                var h = LoadLibrary("xinput1_4.dll");
                if (h == IntPtr.Zero) return null;
                var p = GetProcAddress(h, (IntPtr)100);
                return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<GetStateExDelegate>(p);
            }
            catch { return null; }
        }

        private static bool Probe()
        {
            try { GetState(0, out _); return true; }
            catch { return false; }
        }

        public static bool TryGetState(uint user, out State state)
        {
            state = default;
            try
            {
                var rc = GetStateEx != null ? GetStateEx(user, out state) : GetState(user, out state);
                return rc == 0;
            }
            catch { Available = false; return false; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Vibration { public ushort Left, Right; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        private static extern uint SetState(uint user, ref Vibration vibration);

        public static void SetVibration(uint user, double low, double high)
        {
            try
            {
                var v = new Vibration { Left = (ushort)(Math.Clamp(low, 0, 1) * 65535), Right = (ushort)(Math.Clamp(high, 0, 1) * 65535) };
                SetState(user, ref v);
            }
            catch (Exception ex) { Log.WarnOnce("xinput-vibration", "Vibration de la manette impossible", ex); }
        }

        public static (int Percent, bool Wired) ReadBattery(uint user)
        {
            try
            {
                if (GetBattery(user, 0, out var b) != 0) return (-1, false);
                return GamepadDecoder.FromXInputBattery(b.Type, b.Level);
            }
            catch { return (-1, false); }
        }
    }
}
