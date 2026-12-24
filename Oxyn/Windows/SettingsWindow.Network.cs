using System.Windows;
using System.Windows.Controls;
using Oxyn.Controls;
using Oxyn.Services;
using TextBox = System.Windows.Controls.TextBox;

namespace Oxyn;

// Personnaliser › Réseau : lignes de connexion sous les débits (ping, liaison, adresses IP) et adresse mesurée par le ping.
// Réglages communs au bureau et à la Switch.
public partial class SettingsWindow
{
    private void BuildNetworkEditor()
    {
        var settings = _widgetManager.Config.WidgetExtras;
        var lines = EditedExtras; // lignes affichées : propres à l'île ; adresse et fréquence de la mesure : communes
        var host = NetworkOptionsHost;
        host.Children.Clear();

        host.Children.Add(new SettingRow { Label = "Ping", Description = "Temps de réponse (vert, orange ou rouge selon la qualité), gigue et pings perdus.",
            Content = NetworkToggle(lines.ShowPing, v => lines.ShowPing = v) });
        host.Children.Add(new SettingRow { Label = "Liaison", Description = "Wi-Fi (nom du réseau et signal) ou câble, et sa vitesse.",
            Content = NetworkToggle(lines.ShowLink, v => lines.ShowLink = v) });
        host.Children.Add(new SettingRow { Label = "IP locale", Description = "Adresse du PC sur ton réseau.",
            Content = NetworkToggle(lines.ShowLocalIp, v => lines.ShowLocalIp = v) });
        host.Children.Add(new SettingRow { Label = "IP publique",
            Description = "Adresse vue depuis internet, demandée à api.ipify.org toutes les 10 minutes. Désactivée par défaut (elle apparaîtrait sur tes captures d'écran).",
            Content = NetworkToggle(lines.ShowPublicIp, v => lines.ShowPublicIp = v) });

        var address = new TextBox { Text = settings.PingHost, Width = 220, ToolTip = "Nom ou adresse IP (serveur de jeu, box, 1.1.1.1…)" };
        void Commit()
        {
            var value = address.Text.Trim();
            if (value.Length == 0) value = "1.1.1.1";
            if (value == settings.PingHost) return;
            settings.PingHost = value;
            ScheduleSave();
        }
        address.LostFocus += (_, _) => Commit();
        address.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
        var intervalValue = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Right };
        intervalValue.SetResourceReference(StyleProperty, "FieldValue");
        var interval = new Slider
        {
            Minimum = 2, Maximum = 300, Width = 200, IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1, LargeChange = 10,
            Value = Math.Clamp(settings.PingIntervalSeconds, 2, 300),
        };
        intervalValue.Text = $"{(int)interval.Value} s";
        interval.ValueChanged += (_, e) =>
        {
            var seconds = (int)Math.Round(e.NewValue);
            intervalValue.Text = $"{seconds} s";
            if (seconds == settings.PingIntervalSeconds) return;
            settings.PingIntervalSeconds = seconds;
            ScheduleSave();
        };
        var intervalPanel = new StackPanel { Orientation = Orientation.Horizontal };
        intervalPanel.Children.Add(interval);
        intervalPanel.Children.Add(intervalValue);
        host.Children.Add(new SettingRow { Label = "Intervalle du ping",
            Description = $"Secondes entre deux mesures de la connexion (ping, liaison, adresses). {ExtraWidgetSettings.DefaultPingIntervalSeconds} s par défaut : plus court = plus réactif, plus long = moins de trafic.",
            Content = intervalPanel });

        host.Children.Add(new SettingRow { Label = "Adresse du ping",
            Description = "Serveur mesuré : 1.1.1.1 par défaut, ou l'adresse d'un serveur de jeu, de ta box…", Content = address });

        var presets = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, value) in new[] { ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Box", "192.168.1.1") })
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => { address.Text = value; settings.PingHost = value; ScheduleSave(); };
            presets.Children.Add(b);
        }
        host.Children.Add(new SettingRow { Label = "Adresses courantes", Content = presets });
    }

    private CheckBox NetworkToggle(bool value, Action<bool> set)
    {
        var toggle = new CheckBox { IsChecked = value, Margin = new Thickness(0) };
        toggle.SetResourceReference(StyleProperty, "ToggleSwitch");
        toggle.Checked += (_, _) => { set(true); ScheduleSave(); };
        toggle.Unchecked += (_, _) => { set(false); ScheduleSave(); };
        return toggle;
    }
}
