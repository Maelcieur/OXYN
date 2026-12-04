using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>État de la connexion : liaison utilisée, adresses, et dernières mesures du ping.</summary>
public sealed record NetworkInfo(
    string Kind,            // « Wi-Fi », « Ethernet », « Mobile », « Hors ligne »
    string? Name,           // nom du réseau Wi-Fi (ou de la carte réseau)
    int? SignalBars,        // 0 à 5 en Wi-Fi
    long LinkBitsPerSecond, // vitesse de la liaison
    string? LocalIp,
    string? PublicIp,
    double? PingMs,         // dernier ping, null s'il est perdu
    double? JitterMs,       // écart moyen entre pings successifs
    double LossPercent);    // pings perdus sur les 20 derniers

/// <summary>
/// Lignes de connexion du module Réseau : un ping à chaque passe (1,5 s), la liaison active (celle qui a une passerelle)
/// et, sur demande, l'adresse IP publique (api.ipify.org, au plus toutes les 10 minutes).
/// </summary>
public sealed class NetworkInfoService
{
    private const int StatsWindow = 20;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    private readonly List<double?> _history = new();
    private string? _publicIp;
    private DateTime _publicIpAt = DateTime.MinValue;
    private string _host = "";

    /// <summary>Une mesure : ping vers <paramref name="host"/> (si demandé), liaison, adresses.</summary>
    public async Task<NetworkInfo> ReadAsync(string host, bool wantPing, bool wantPublicIp)
    {
        host = string.IsNullOrWhiteSpace(host) ? "1.1.1.1" : host.Trim();
        if (host != _host)
        {
            // Autre adresse mesurée : l'ancien historique ne veut plus rien dire.
            _history.Clear();
            _host = host;
        }

        double? ping = null;
        if (wantPing)
        {
            ping = await PingAsync(host);
            lock (_history)
            {
                _history.Add(ping);
                if (_history.Count > StatsWindow) _history.RemoveRange(0, _history.Count - StatsWindow);
            }
        }

        var (kind, name, bars, speed, localIp) = ActiveLink();
        if (wantPublicIp && (_publicIp is null || DateTime.UtcNow - _publicIpAt > TimeSpan.FromMinutes(10)))
            await RefreshPublicIpAsync();

        List<double?> history;
        lock (_history) history = _history.ToList();
        var (jitter, loss) = Stats(history);
        return new NetworkInfo(kind, name, bars, speed, localIp, wantPublicIp ? _publicIp : null, ping, jitter, loss);
    }

    /// <summary>Gigue (moyenne des écarts entre pings successifs réussis) et pertes, sur les 20 dernières mesures.</summary>
    public static (double? Jitter, double LossPercent) Stats(IReadOnlyList<double?> history)
    {
        var recent = history.Skip(Math.Max(0, history.Count - StatsWindow)).ToList();
        if (recent.Count == 0) return (null, 0);
        var loss = recent.Count(v => v is null) * 100.0 / recent.Count;
        var ok = recent.OfType<double>().ToList();
        double? jitter = ok.Count >= 2 ? ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b - a)).Average() : null;
        return (jitter, loss);
    }

    private static async Task<double?> PingAsync(string host)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, 1000);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException or ArgumentException)
        {
            return null; // hors ligne, nom introuvable
        }
    }

    /// <summary>Carte réseau active (en service, avec une passerelle IPv4), son type, sa vitesse et son adresse.</summary>
    private static (string Kind, string? Name, int? Bars, long Speed, string? Ip) ActiveLink()
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (Nic: n, Props: n.GetIPProperties()))
                .Where(x => x.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                                                               && !g.Address.Equals(IPAddress.Any)))
                .OrderBy(x => x.Nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1) // câble prioritaire
                .FirstOrDefault();
            if (nic.Nic is null) return ("Hors ligne", null, null, 0, null);

            var ip = nic.Props.UnicastAddresses
                .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
            var kind = nic.Nic.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => "Mobile",
                _ => "Ethernet"
            };
            string? name = null;
            int? bars = null;
            if (kind == "Wi-Fi") (name, bars) = WifiDetails();
            return (kind, name, bars, nic.Nic.Speed, ip);
        }
        catch (NetworkInformationException ex)
        {
            Log.WarnOnce("netinfo:link", "Connexion : cartes réseau illisibles", ex);
            return ("Hors ligne", null, null, 0, null);
        }
    }

    /// <summary>Nom du réseau Wi-Fi et barres de signal (API de Windows ; le nom peut être caché sans accès à la position).</summary>
    private static (string? Name, int? Bars) WifiDetails()
    {
        try
        {
            var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (profile is null || !profile.IsWlanConnectionProfile) return (null, null);
            string? ssid = null;
            try { ssid = profile.WlanConnectionProfileDetails?.GetConnectedSsid(); }
            catch (Exception) { /* nom refusé sans accès à la position (Windows 11 24H2) */ }
            if (string.IsNullOrWhiteSpace(ssid)) ssid = profile.ProfileName;
            var bars = profile.GetSignalBars();
            return (string.IsNullOrWhiteSpace(ssid) ? null : ssid, bars is { } b ? b : null);
        }
        catch (Exception ex)
        {
            Log.WarnOnce("netinfo:wifi", "Connexion : détails Wi-Fi indisponibles", ex);
            return (null, null);
        }
    }

    private async Task RefreshPublicIpAsync()
    {
        _publicIpAt = DateTime.UtcNow; // même en cas d'échec : pas de nouvel essai avant 10 minutes
        try
        {
            var text = (await Http.GetStringAsync("https://api.ipify.org")).Trim();
            _publicIp = IPAddress.TryParse(text, out _) ? text : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.WarnOnce("netinfo:public-ip", "Connexion : adresse IP publique indisponible", ex);
        }
    }

    /// <summary>« 1 Gb/s », « 866 Mb/s ».</summary>
    public static string FormatSpeed(long bitsPerSecond) => bitsPerSecond switch
    {
        <= 0 => "",
        >= 1_000_000_000 => $"{bitsPerSecond / 1e9:0.#} Gb/s".Replace('.', ','),
        _ => $"{bitsPerSecond / 1e6:0} Mb/s"
    };
}
