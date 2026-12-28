using System.Windows;
using System.Windows.Controls;
using Oxyn.Controls;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Boutons de sortie audio de l'île : un par sortie (casque, enceintes…), comme les boutons Wi-Fi ou Son ; l'icône de la sortie active est en couleur. Clic : passer sur cette
/// sortie ; clic droit : changer son icône ou la masquer. Noms et icônes sont ceux du module « Sortie audio ».
/// </summary>
internal sealed class IslandOutputs : Grid
{
    private readonly IIslandHost _host;
    private readonly System.Windows.Controls.Primitives.UniformGrid _grid = new() { Margin = new Thickness(-IslandBoard.Gap / 2), HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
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

    /// <summary>Largeur d'un bouton : celle des autres boutons de l'île, pour qu'ils se ressemblent quel que soit le nombre de sorties.</summary>
    private const double TileWidth = 84;

    private void SetColumns(double width)
    {
        if (_devices.Count == 0) return;
        if (width <= 0) width = _host.Config.DynamicIsland.Width;
        _grid.Columns = IslandBoard.Columns(_devices.Count, width);
        _grid.Width = Math.Min(width + IslandBoard.Gap, _grid.Columns * (TileWidth + IslandBoard.Gap));
    }

    private Border Build(AudioDeviceInfo device, string name)
    {
        FrameworkElement icon;
        var chosen = string.IsNullOrEmpty(device.Icon) ? AudioDeviceInfo.GuessGlyph(device.Name) : device.Icon;
        // Simple symbole sans couleur choisie : il suit la couleur d'accent, comme les autres boutons.
        if (chosen is [>= '\uE000' and <= '\uF8FF'] && string.IsNullOrEmpty(device.IconColor)) icon = IslandUi.Glyph(chosen, 18, device.IsDefault ? "AccentBrush" : "TextBrush");
        else icon = new CustomIconView { Icon = chosen, IconColor = device.IconColor, Size = 18 };
        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.Opacity = device.IsDefault ? 1 : 0.5;

        var content = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Center, Children = { icon } };
        if (_host.Config.DynamicIsland.OutputNames)
        {
            var label = IslandUi.Label(name, 11, sub: true);
            label.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            label.Margin = new Thickness(4, 5, 4, 0);
            content.Children.Add(label);
        }
        Border tile = null!;
        tile = IslandUi.Pressable(content, 14, device.IsDefault ? $"{device.Name}\nSortie active" : $"{device.Name}\nClic : utiliser cette sortie", () =>
        {
            if (!device.IsDefault) _host.SetOutput(device);
        }, filled: true);
        tile.Height = 62;
        tile.Margin = new Thickness(IslandBoard.Gap / 2);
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
