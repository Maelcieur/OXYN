using System.Windows;
using Oxyn.Controls;

namespace Oxyn.Widgets;

public partial class MouseWidgetContent : UserControl
{
    private readonly GaugeReadout _battery;

    public MouseWidgetContent()
    {
        InitializeComponent();
        _battery = new GaugeReadout(BatteryGauge, BatteryValueRun);
    }

    /// <summary>Souris en veille, éteinte ou hors de portée : son dernier pourcentage reste affiché tel quel jusqu'à son retour.</summary>
    public void SetAsleep(int percent)
    {
        Update(percent, false);
        MouseChargingText.Text = "En veille";
    }

    /// <summary>Souris jamais lue (aucun pourcentage connu) : le module reste affiché, atténué, avec « Hors ligne ».</summary>
    public void SetOffline()
    {
        MouseChargingText.Text = "Hors ligne";
        MouseChargingBolt.Visibility = Visibility.Collapsed;
        MouseLowText.Visibility = Visibility.Collapsed;
        BatteryGauge.Opacity = 0.35;
    }

    public void Update(int percent, bool charging)
    {
        BatteryGauge.Opacity = 1;
        _battery.Set(Math.Clamp(percent, 0, 100));
        MouseChargingText.Text = charging ? "En charge" : "Sur batterie";
        MouseChargingBolt.Visibility = charging ? Visibility.Visible : Visibility.Collapsed;
        MouseLowText.Visibility = !charging && percent <= 15 ? Visibility.Visible : Visibility.Collapsed;
    }
}
