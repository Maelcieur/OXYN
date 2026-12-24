using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Oxyn.Infrastructure;
using Windows.Devices.Radios;

namespace Oxyn.Services;

/// <summary>
/// Commandes de Windows de l'île : volume général et micro, sortie audio, Wi-Fi, Bluetooth, luminosité, veille. Les lectures et écritures
/// (COM, WinRT, DDC/CI) se font hors du fil de l'interface ; les propriétés et évènements appartiennent à ce fil.
/// </summary>
public sealed class IslandSystem : IMMNotificationClient, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly object _audioLock = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private bool _disposed;
    private DateTime _ownVolumeUntil;

    public IslandSystem(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        Task.Run(StartAudio).Forget("île : suivi du volume");
    }

    // ---------- État (fil de l'interface) ----------

    /// <summary>Volume général en % ; null si aucune sortie audio.</summary>
    public int? Volume { get; private set; }
    public bool Muted { get; private set; }
    public string OutputName { get; private set; } = "";
    /// <summary>null : aucun micro.</summary>
    public bool? MicMuted { get; private set; }
    /// <summary>null : pas de carte (ou état illisible).</summary>
    public bool? WifiOn { get; private set; }
    public bool? BluetoothOn { get; private set; }
    /// <summary>Luminosité en % ; null si aucun écran ne se laisse régler.</summary>
    public int? Brightness { get; private set; }
    public bool DarkMode { get; private set; } = ReadDarkMode();

    /// <summary>Un état a changé : l'affichage est à relire.</summary>
    public event Action? Changed;
    /// <summary>Volume changé ailleurs que dans l'île (clavier, casque, autre application).</summary>
    public event Action? VolumeChangedOutside;
    /// <summary>La sortie audio par défaut vient de changer.</summary>
    public event Action? OutputChanged;

    private void Publish(Action change) => _dispatcher.BeginInvoke(() =>
    {
        if (_disposed) return;
        change();
        Changed?.Invoke();
    });

    // ---------- Volume général ----------

    private void StartAudio()
    {
        lock (_audioLock)
        {
            if (_disposed) return;
            _enumerator = new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
        }
        AttachDefaultDevice(announce: false);
    }

    /// <summary>S'abonne au volume de la sortie par défaut du moment.</summary>
    private void AttachDefaultDevice(bool announce)
    {
        int? volume = null;
        var muted = false;
        var name = "";
        lock (_audioLock)
        {
            if (_disposed || _enumerator is null) return;
            ReleaseDevice();
            try
            {
                _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var endpoint = _device.AudioEndpointVolume;
                endpoint.OnVolumeNotification += OnVolumeNotification;
                volume = (int)Math.Round(endpoint.MasterVolumeLevelScalar * 100);
                muted = endpoint.Mute;
                name = _device.FriendlyName;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                ReleaseDevice(); // aucune sortie audio branchée
            }
        }
        Publish(() =>
        {
            var changed = OutputName.Length > 0 && name.Length > 0 && name != OutputName;
            (Volume, Muted, OutputName) = (volume, muted, name);
            if (announce && changed) OutputChanged?.Invoke();
        });
    }

    private void ReleaseDevice()
    {
        if (_device is null) return;
        try
        {
            _device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
            _device.Dispose();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { /* périphérique débranché */ }
        _device = null;
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        var volume = (int)Math.Round(data.MasterVolume * 100);
        var muted = data.Muted;
        Publish(() =>
        {
            if (Volume == volume && Muted == muted) return;
            (Volume, Muted) = (volume, muted);
            if (DateTime.UtcNow > _ownVolumeUntil) VolumeChangedOutside?.Invoke();
        });
    }

    /// <summary>Règle le volume général depuis l'île (sans déclencher l'affichage « volume changé »).</summary>
    public void SetVolume(int percent, bool announce = false)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (!announce) _ownVolumeUntil = DateTime.UtcNow.AddMilliseconds(600);
        Volume = percent;
        Changed?.Invoke();
        if (announce) VolumeChangedOutside?.Invoke();
        _volumeWriter.Post(percent, value => WithEndpoint(e =>
        {
            e.MasterVolumeLevelScalar = value / 100f;
            if (value > 0 && e.Mute) e.Mute = false;
        }));
    }

    public void ToggleMute()
    {
        _ownVolumeUntil = DateTime.UtcNow.AddMilliseconds(600);
        Task.Run(() => WithEndpoint(e => e.Mute = !e.Mute)).Forget("île : muet");
    }

    private void WithEndpoint(Action<AudioEndpointVolume> action)
    {
        lock (_audioLock)
        {
            if (_disposed || _device is null) return;
            try { action(_device.AudioEndpointVolume); }
            catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.WarnOnce("island:volume", "Île : volume général inaccessible", ex); }
        }
    }

    public void ToggleMic() => Task.Run(() =>
    {
        var muted = AudioMuteService.Toggle(null, DataFlow.Capture);
        Publish(() => MicMuted = muted);
    }).Forget("île : micro");

    // Notifications de Windows (fil COM) : rien n'est lu ici, un autre fil s'en charge.
    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) Task.Run(() => AttachDefaultDevice(announce: true)).Forget("île : sortie audio");
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    // ---------- Lecture des autres états ----------

    /// <summary>Relit micro, radios et mode sombre ; la luminosité (lente sur un écran externe) seulement si elle est affichée.</summary>
    public async Task RefreshAsync(bool brightness)
    {
        if (_disposed) return;
        var mic = await Task.Run(() => AudioMuteService.IsMuted(null, DataFlow.Capture));
        bool? wifi = null, bluetooth = null;
        try
        {
            foreach (var radio in await Radio.GetRadiosAsync())
            {
                if (radio.Kind == RadioKind.WiFi) wifi = (wifi ?? false) || radio.State == RadioState.On;
                if (radio.Kind == RadioKind.Bluetooth) bluetooth = (bluetooth ?? false) || radio.State == RadioState.On;
            }
        }
        catch (Exception ex)
        {
            Log.WarnOnce("island:radios", "Île : état du Wi-Fi et du Bluetooth illisible", ex);
        }
        if (_disposed) return;
        (MicMuted, WifiOn, BluetoothOn, DarkMode) = (mic, wifi, bluetooth, ReadDarkMode());
        Changed?.Invoke();
        if (!brightness) return;
        var level = await Task.Run(BrightnessControl.Read);
        if (_disposed || _brightnessWriter.Busy) return;
        Brightness = level;
        Changed?.Invoke();
    }

    /// <summary>Allume ou coupe le Wi-Fi ou le Bluetooth ; si Windows refuse, ouvre sa page de réglages.</summary>
    public async Task ToggleRadioAsync(bool wifi)
    {
        var settingsPage = wifi ? "ms-settings:network-wifi" : "ms-settings:bluetooth";
        try
        {
            var kind = wifi ? RadioKind.WiFi : RadioKind.Bluetooth;
            var radios = (await Radio.GetRadiosAsync()).Where(r => r.Kind == kind).ToList();
            if (radios.Count == 0 || await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed)
            {
                PowerActions.Open(settingsPage);
                return;
            }
            var turnOn = radios.All(r => r.State != RadioState.On);
            foreach (var radio in radios)
                if (await radio.SetStateAsync(turnOn ? RadioState.On : RadioState.Off) != RadioAccessStatus.Allowed) PowerActions.Open(settingsPage);
            if (wifi) WifiOn = turnOn; else BluetoothOn = turnOn;
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warn($"Île : bascule du {(wifi ? "Wi-Fi" : "Bluetooth")} impossible", ex);
            PowerActions.Open(settingsPage);
        }
    }

    // ---------- Luminosité ----------

    private readonly LatestWriter _volumeWriter = new(), _brightnessWriter = new();

    public void SetBrightness(int percent)
    {
        Brightness = Math.Clamp(percent, 0, 100);
        Changed?.Invoke();
        _brightnessWriter.Post(Brightness.Value, BrightnessControl.Write);
    }

    // ---------- Mode sombre ----------

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static bool ReadDarkMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    /// <summary>Bascule Windows et les applications entre clair et sombre.</summary>
    public void ToggleDarkMode()
    {
        DarkMode = !DarkMode;
        Changed?.Invoke();
        var light = DarkMode ? 0 : 1;
        Task.Run(() =>
        {
            using (var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey))
            {
                key.SetValue("AppsUseLightTheme", light, RegistryValueKind.DWord);
                key.SetValue("SystemUsesLightTheme", light, RegistryValueKind.DWord);
            }
            SendMessageTimeout(0xFFFF, 0x001A /* WM_SETTINGCHANGE */, 0, "ImmersiveColorSet", 0x2 /* ABORTIFHUNG */, 500, out _);
        }).Forget("île : mode sombre");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    public void Dispose()
    {
        _disposed = true;
        // Hors du fil de l'interface : un rappel COM en cours ne doit pas bloquer la fermeture.
        Task.Run(() =>
        {
            lock (_audioLock)
            {
                ReleaseDevice();
                if (_enumerator is null) return;
                try { _enumerator.UnregisterEndpointNotificationCallback(this); }
                catch (Exception ex) when (ex is COMException or InvalidCastException) { /* service audio arrêté */ }
                _enumerator.Dispose();
                _enumerator = null;
            }
        }).Wait(TimeSpan.FromSeconds(1));
    }

    /// <summary>Écrit hors du fil de l'interface en ne gardant que la dernière valeur demandée (curseur glissé plus vite que l'écran ne répond).</summary>
    private sealed class LatestWriter
    {
        private readonly object _lock = new();
        private int? _next;
        private bool _running;

        public bool Busy { get { lock (_lock) return _running; } }

        public void Post(int value, Action<int> write)
        {
            lock (_lock)
            {
                _next = value;
                if (_running) return;
                _running = true;
            }
            Task.Run(() =>
            {
                while (true)
                {
                    int current;
                    lock (_lock)
                    {
                        if (_next is not { } next) { _running = false; return; }
                        current = next;
                        _next = null;
                    }
                    try { write(current); }
                    catch (Exception ex) { Log.WarnOnce("island:write", "Île : réglage refusé par le matériel", ex); }
                }
            });
        }
    }
}

/// <summary>Luminosité : écran intégré par WMI, écrans externes par DDC/CI. Appels lents : jamais sur le fil de l'interface.</summary>
internal static class BrightnessControl
{
    public static int? Read() => ReadPanel() ?? ReadMonitors();

    public static void Write(int percent)
    {
        WritePanel(percent);
        ForEachMonitor((handle, min, _, max) => SetMonitorBrightness(handle, (uint)Math.Round(min + (max - min) * percent / 100.0)));
    }

    private static int? ReadPanel()
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
            foreach (var panel in search.Get()) using (panel) return Convert.ToInt32(panel["CurrentBrightness"]);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { /* PC fixe : pas d'écran intégré */ }
        return null;
    }

    private static void WritePanel(int percent)
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
            foreach (var found in search.Get()) using (found) ((ManagementObject)found).InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)percent });
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { /* PC fixe : pas d'écran intégré */ }
    }

    private static int? ReadMonitors()
    {
        int? result = null;
        ForEachMonitor((_, min, current, max) => result ??= (int)Math.Round((current - min) * 100.0 / (max - min)));
        return result;
    }

    /// <summary>Écrans qui acceptent le réglage (ceux qui ne répondent pas sont passés).</summary>
    private static void ForEachMonitor(Action<nint, uint, uint, uint> action)
    {
        var monitors = new List<nint>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) => { monitors.Add(monitor); return true; }, 0);
        foreach (var monitor in monitors)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0) continue;
            var physical = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, physical)) continue;
            try
            {
                foreach (var p in physical)
                    if (GetMonitorBrightness(p.Handle, out var min, out var current, out var max) && max > min) action(p.Handle, min, current, max);
            }
            finally { DestroyPhysicalMonitors(count, physical); }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    private delegate bool MonitorProc(nint monitor, nint hdc, nint rect, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorProc proc, nint data);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);
    [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, [Out] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetMonitorBrightness(nint handle, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetMonitorBrightness(nint handle, uint value);
}

/// <summary>Veille, verrouillage, extinction de l'écran et outils de Windows.</summary>
internal static class PowerActions
{
    public static void Sleep() => Task.Run(() => SetSuspendState(false, false, false)).Forget("mise en veille");

    public static void Lock() => LockWorkStation();

    public static void ScreenOff() => Task.Run(async () =>
    {
        await Task.Delay(400); // laisse finir le clic : un mouvement de souris rallumerait l'écran aussitôt
        Interop.NativeMethods.PostMessage(0xFFFF, 0x0112 /* WM_SYSCOMMAND */, 0xF170 /* SC_MONITORPOWER */, 2);
    }).Forget("extinction de l'écran");

    public static void Open(string file, string arguments = "")
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = file, Arguments = arguments, UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Ouverture de « {file} » impossible", ex);
        }
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();
}
