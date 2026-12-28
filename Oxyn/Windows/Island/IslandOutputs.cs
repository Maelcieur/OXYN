using System.Windows;
using System.Windows.Controls;
using Oxyn.Controls;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Boutons de sortie audio de l'île : un par sortie (casque, enceintes…), celui de la sortie active est éclairé. Clic : passer sur cette
/// sortie ; clic droit : changer son icône ou la masquer. Noms et icônes sont ceux du module « Sortie audio ».
/// </summary>
internal sealed class IslandOutputs : Grid
{
    private readonly IIslandHost _host;
    private readonly System.Windows.Controls.Primitives.UniformGrid _grid = new() { Margin = new Thickness(-IslandBoard.Gap / 2) };
    private readonly TextBlock _empty = IslandUi.Label("Aucune sortie audio à afficher.", 12, sub: true);
    private IReadOnlyList<AudioDeviceInfo> _devices = Array.Empty<AudioDeviceInfo>();

    public IslandOutputs(IIslandHost host)
    {
        _host = host;
        _empty.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        _empty.Margin = new Thickness(0, 11, 0, 11);
        Children.Add(_grid);
        Children.Add(_empty);
        SizeChanged += (_, e) => { if (e.WidthChanged) SetColumns(e.NewSize.Width); };
        Update(host.AudioOutputs);
    }

    public void Update(IReadOnlyList<AudioDeviceInfo> devices)
    {
        _empty.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_devices.SequenceEqual(devices)) return;
        _devices = devices;
        _grid.Children.Clear();
        var names = devices.Select(IslandUi.ShortDevice).ToList();
        for (var i = 0; i < devices.Count; i++)
        {
            // « Haut-parleurs (Realtek) » et « Haut-parleurs (Logitech) » : le nom du matériel les distingue.
            var same = names.Count(n => n == names[i]) > 1;
            _grid.Children.Add(Build(devices[i], same ? IslandUi.DeviceHardware(devices[i]) : names[i]));
        }
        SetColumns(ActualWidth);
    }

    private void SetColumns(double width)
    {
        if (_devices.Count > 0) _grid.Columns = IslandBoard.Columns(_devices.Count, width > 0 ? width : _host.Config.DynamicIsland.Width);
    }

    private Border Build(AudioDeviceInfo device, string name)
    {
        FrameworkElement icon;
        if (!string.IsNullOrEmpty(device.Icon)) icon = new CustomIconView { Icon = device.Icon, IconColor = device.IconColor, Size = 22 };
        else icon = IslandUi.Glyph(AudioDeviceInfo.GuessGlyph(device.Name), 20, device.IsDefault ? "AccentBrush" : "TextBrush");
        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.Height = 24;

        var content = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Center, Children = { icon } };
        if (_host.Config.DynamicIsland.OutputNames)
        {
            var label = IslandUi.Label(name, 11, sub: !device.IsDefault);
            label.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            label.Margin = new Thickness(6, 4, 6, 0);
            content.Children.Add(label);
        }
        Border tile = null!;
        tile = IslandUi.Pressable(content, 14, device.IsDefault ? $"{device.Name}\nSortie active" : $"{device.Name}\nClic : utiliser cette sortie", () =>
        {
            if (!device.IsDefault) _host.SetOutput(device);
        }, filled: true);
        tile.Height = 62;
        tile.Margin = new Thickness(IslandBoard.Gap / 2);
        // Le contour de la sortie active est toujours réservé : changer de sortie ne déplace rien.
        tile.BorderThickness = new Thickness(1.5);
        if (device.IsDefault) tile.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        else tile.BorderBrush = System.Windows.Media.Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(tile, name);
        tile.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            IslandUi.PickOutputIcon(tile, name, device.Icon ?? AudioDeviceInfo.GuessGlyph(device.Name),
                glyph => _host.SetOutputIcon(device, glyph), () => _host.ChooseOutputIcon(device), () => _host.HideOutput(device), () => _host.OpenSettings("ile"));
        };
        return tile;
    }
}
