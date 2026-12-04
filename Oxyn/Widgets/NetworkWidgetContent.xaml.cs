using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Services;

namespace Oxyn.Widgets;

public partial class NetworkWidgetContent : UserControl
{
    private const double BaseHeight = 68, GraphHeight = 30;
    private static readonly Color Good = Color.FromRgb(0x4C, 0xD9, 0x64), Fair = Color.FromRgb(0xFF, 0xC1, 0x07), Bad = Color.FromRgb(0xFF, 0x5A, 0x36);

    public NetworkWidgetContent()
    {
        InitializeComponent();
        for (var i = 0; i < 5; i++)
            SignalBars.Children.Add(new Border { Width = 2.5, Height = 3 + i * 1.6, Margin = new Thickness(0, 0, 1.2, 0), CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom });
    }

    public void Update(double downloadBytesPerSecond, double uploadBytesPerSecond)
    {
        DownloadText.Text = FormatSpeed(downloadBytesPerSecond);
        UploadText.Text = FormatSpeed(uploadBytesPerSecond);
        History.Push(downloadBytesPerSecond, uploadBytesPerSecond);
    }

    /// <summary>
    /// Lignes de connexion affichées sous le graphe. Sans aucune ligne, le module garde sa taille d'origine ; sinon le
    /// graphe garde sa hauteur et le module s'allonge.
    /// </summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        PingRow.Visibility = settings.ShowPing ? Visibility.Visible : Visibility.Collapsed;
        LinkRow.Visibility = settings.ShowLink ? Visibility.Visible : Visibility.Collapsed;
        IpRow.Visibility = settings.ShowLocalIp || settings.ShowPublicIp ? Visibility.Visible : Visibility.Collapsed;
        LocalIpText.Visibility = settings.ShowLocalIp ? Visibility.Visible : Visibility.Collapsed;
        PublicIpText.Visibility = settings.ShowPublicIp ? Visibility.Visible : Visibility.Collapsed;
        PingStatsText.ToolTip = $"Ping vers {(string.IsNullOrWhiteSpace(settings.PingHost) ? "1.1.1.1" : settings.PingHost.Trim())}";
        if (settings.AnyNetworkDetail)
        {
            Height = double.NaN;
            GraphRow.Height = new GridLength(GraphHeight);
        }
        else
        {
            Height = BaseHeight;
            GraphRow.Height = new GridLength(1, GridUnitType.Star);
        }
    }

    /// <summary>Nouvelle mesure de la connexion (ping, liaison, adresses).</summary>
    public void UpdateInfo(NetworkInfo info)
    {
        var color = info.PingMs switch { null => Bad, < 40 => Good, < 90 => Fair, _ => Bad };
        PingText.Text = info.PingMs is { } ms ? $"{Math.Round(ms):0} ms" : "perdu";
        PingText.Foreground = new SolidColorBrush(color);
        PingStatsText.Text = $"± {(info.JitterMs is { } j ? $"{j:0}" : "--")} ms · {info.LossPercent:0} % perdus";

        LinkIcon.Text = info.Kind switch { "Wi-Fi" => "", "Ethernet" => "", "Mobile" => "", _ => "" };
        var parts = new List<string> { info.Kind };
        if (!string.IsNullOrWhiteSpace(info.Name)) parts.Add(info.Name!);
        if (NetworkInfoService.FormatSpeed(info.LinkBitsPerSecond) is { Length: > 0 } speed) parts.Add(speed);
        LinkText.Text = string.Join(" · ", parts);
        SignalBars.Visibility = info.SignalBars is null ? Visibility.Collapsed : Visibility.Visible;
        if (info.SignalBars is { } bars)
            for (var i = 0; i < SignalBars.Children.Count; i++)
                ((Border)SignalBars.Children[i]).Background = new SolidColorBrush(i < bars ? Colors.White : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

        LocalIpText.Text = $"IP locale  {info.LocalIp ?? "--"}";
        PublicIpText.Text = $"IP publique  {info.PublicIp ?? "--"}";
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        var kb = bytesPerSecond / 1024.0;
        return kb < 1000
            ? $"{kb:0.0} Ko/s"
            : $"{kb / 1024.0:0.0} Mo/s";
    }
}
