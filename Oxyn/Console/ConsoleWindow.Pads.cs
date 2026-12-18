using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Oxyn.Infrastructure;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Oxyn.ConsoleMode;

// Interface TV : manettes (liste, batteries), boutons de la manette, clavier et navigation.
public partial class ConsoleWindow
{
    // ---------- Manettes ----------

    /// <summary>
    /// En haut à droite : TOUTES les manettes connectées (Xbox, Switch Pro, Joy-Con), chacune avec son type, sa batterie
    /// et son pourcentage (ou « Filaire »). La manette utilisée (dernière qui a servi) est en pleine lumière, les autres
    /// légèrement estompées. Plus compact au-delà de deux manettes.
    /// </summary>
    private void RefreshControllers()
    {
        ControllersPanel.Children.Clear();
        var list = _pad.Controllers;
        if (list.Count == 0) return;
        var single = list.Count == 1;
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            // Une ligne compacte par manette : icône, petite pile, pourcentage (ou « Filaire »), type.
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Margin = new Thickness(i == 0 ? 0 : 24, 0, 0, 0), Opacity = single || c.Active ? 1 : 0.55,
            };
            row.Children.Add(new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20, Foreground = TextBrush,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
            });
            if (c.Wired)
                row.Children.Add(new TextBlock { Text = "Filaire", Foreground = TextBrush, FontSize = 16, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
            else if (c.BatteryPercent >= 0)
            {
                var icon = BatteryIcon(c.BatteryPercent, c.Charging);
                icon.Margin = new Thickness(8, 0, 0, 0);
                icon.LayoutTransform = new ScaleTransform(0.6, 0.6);
                row.Children.Add(icon);
                row.Children.Add(new TextBlock
                {
                    Text = $"{c.BatteryPercent} %", Foreground = TextBrush, FontSize = 16, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center,
                });
            }
            else
                // Batterie inconnue (manette qui n'annonce pas de vraie valeur, ex. HORI) : pas de faux pourcentage.
                row.Children.Add(new TextBlock { Text = "batterie ?", Foreground = SubBrush, FontSize = 14, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
            row.Children.Add(new TextBlock
            {
                Text = ControllerLabel(c), Foreground = SubBrush, FontSize = 13, Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
            });
            ControllersPanel.Children.Add(row);
        }
        foreach (var (c, number, low) in _batteryAlerts.Check(list)) ShowBatteryAlert(c, number, low);
    }

    private readonly BatteryAlertTracker _batteryAlerts = new();
    private BatteryToast? _batteryToast;

    /// <summary>En jeu : notification par-dessus le jeu (sans le déranger) ; dans le menu : simple bandeau.</summary>
    private void ShowBatteryAlert(ControllerInfo c, int number, bool low)
    {
        Log.Info($"Mode console : batterie manette {number} ({ControllerLabel(c)}) à {c.BatteryPercent} %.");
        if (_playing && _gameShown)
        {
            _batteryToast ??= new BatteryToast(_bounds);
            _batteryToast.Notify(number, ControllerLabel(c), c.BatteryPercent, low);
        }
        else ShowToast(low ? $"Manette {number} : {c.BatteryPercent} %, à recharger" : $"Manette {number} : {c.BatteryPercent} %");
    }

    private static string ControllerLabel(ControllerInfo c) => c.Kind switch
    {
        ControllerKind.SwitchPro when c.Name.Contains("HORI") => "Switch HORI",
        ControllerKind.SwitchPro => "Switch Pro",
        ControllerKind.JoyConLeft => "Joy-Con G",
        ControllerKind.JoyConRight => "Joy-Con D",
        ControllerKind.DualShock4 => "DualShock 4",
        ControllerKind.DualSense => "DualSense",
        _ => "Xbox",
    };

    /// <summary>Pile dessinée : remplissage proportionnel, rouge sous 20 %, éclair en charge.</summary>
    private FrameworkElement BatteryIcon(int percent, bool charging)
    {
        var low = percent <= 20;
        var fill = new SolidColorBrush(low ? Color.FromRgb(0xE5, 0x57, 0x4B) : _theme.Text);
        var body = new Border
        {
            Width = 50, Height = 26, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2.5),
            BorderBrush = TextBrush, Padding = new Thickness(3),
            Child = new Border
            {
                CornerRadius = new CornerRadius(2), Background = fill, HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Width = Math.Max(3, 38 * Math.Clamp(percent, 0, 100) / 100.0),
            },
        };
        var tip = new Border { Width = 4, Height = 11, CornerRadius = new CornerRadius(0, 2, 2, 0), Background = TextBrush, VerticalAlignment = System.Windows.VerticalAlignment.Center };
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center };
        if (charging) sp.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 20, Foreground = TextBrush, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = System.Windows.VerticalAlignment.Center });
        sp.Children.Add(body);
        sp.Children.Add(tip);
        return sp;
    }

    private void OnPad(PadButtons b)
    {
        if (_guide != null)
        {
            if (_guide.Handle(b)) GuideCommand("resume");
            return;
        }
        if (b == PadButtons.Guide && _playing && _gameShown && _runningGame != null) { OpenGuide(); return; }
        if (_playing || !IsVisible) return;
        if (!_introDone)
        {
            if (b == PadButtons.A && ConsoleIntro.TryConfirm()) return;   // A : « Bienvenue »
            if (b is PadButtons.A or PadButtons.B or PadButtons.Menu) SkipIntro();
            return;
        }
        switch (b)
        {
            case PadButtons.Menu: Nav(Key.T); break;
            case PadButtons.Left: Nav(Key.Left); break;
            case PadButtons.Right: Nav(Key.Right); break;
            case PadButtons.Up: Nav(Key.Up); break;
            case PadButtons.Down: Nav(Key.Down); break;
            case PadButtons.A: Nav(Key.Enter); break;
            case PadButtons.B: Nav(Key.Escape); break;
            case PadButtons.Y: Nav(Key.I); break;
            case PadButtons.X:
                if (_import != null) HandleImportKey(Key.X);
                else if (!_infoOpen && !_themeOpen && _choice == null && SelectedRunning) QuitGame();
                break;
            case PadButtons.PrevTab: if (!_infoOpen && !_themeOpen) SetTab(_tab - 1); break;
            case PadButtons.NextTab: if (!_infoOpen && !_themeOpen) SetTab(_tab + 1); break;
        }
    }

    /// <summary>Appui long sur Guide pendant un jeu : on reprend la main sans fermer le jeu.</summary>
    private void OnGuideLong()
    {
        if (_playing) ReturnToMenu();
    }

    private void OnKey(object sender, WpfKeyEventArgs e)
    {
        if (_playing) return;
        var key = e.Key switch { Key.Space => Key.Enter, _ => e.Key };
        if (!_introDone)
        {
            if (key == Key.Enter && ConsoleIntro.TryConfirm()) { e.Handled = true; return; }
            if (key is Key.Enter or Key.Escape) { SkipIntro(); e.Handled = true; }
            return;
        }
        var free = !_infoOpen && !_themeOpen && _choice == null && _import == null;
        switch (key)
        {
            case Key.Home: if (free) { SetZone(Zone.Shelf); Select(0); } break;
            case Key.End: if (free) { SetZone(Zone.Shelf); Select(_view.Count); } break;
            case Key.PageUp: case Key.Q: if (free) SetTab(_tab - 1); break;
            case Key.PageDown: case Key.E: if (free) SetTab(_tab + 1); break;
            case Key.X: case Key.Delete:
                if (_import != null) HandleImportKey(Key.X);
                else if (free && SelectedRunning) QuitGame();
                break;
            case Key.OemPlus: case Key.Add: VolumeRequested?.Invoke(1); break;
            case Key.OemMinus: case Key.Subtract: VolumeRequested?.Invoke(-1); break;
            case Key.Left: case Key.Right: case Key.Up: case Key.Down: case Key.Enter: case Key.Escape: case Key.I: case Key.T:
                Nav(key); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Navigation commune manette / clavier selon la zone qui a le focus.</summary>
    private void Nav(Key key)
    {
        if (_choice != null) { HandleChoiceKey(key); return; }
        if (_import != null) { HandleImportKey(key); return; }
        if (_themeOpen)
        {
            switch (key)
            {
                case Key.Left: PreviewTheme(-1); break;
                case Key.Right: PreviewTheme(1); break;
                case Key.Enter: CloseThemes(true); break;
                case Key.Escape: case Key.T: CloseThemes(false); break;
                case Key.I: ToggleCovers3D(); break;
            }
            return;
        }
        if (key == Key.T) { if (!_infoOpen) OpenThemes(); return; }

        if (_infoOpen)
        {
            switch (key)
            {
                case Key.Escape: case Key.I: CloseInfo(); break;
                case Key.Enter: CloseInfo(); Activate_(); break;
                case Key.Down: InfoScroll.ScrollToVerticalOffset(InfoScroll.VerticalOffset + 60); break;
                case Key.Up: InfoScroll.ScrollToVerticalOffset(InfoScroll.VerticalOffset - 60); break;
            }
            return;
        }

        switch (_zone)
        {
            case Zone.Tabs:
                switch (key)
                {
                    case Key.Left: SetTab(_tab - 1); break;
                    case Key.Right: SetTab(_tab + 1); break;
                    case Key.Down: case Key.Enter: case Key.Escape: SetZone(Zone.Shelf); break;
                }
                break;

            case Zone.Shelf:
                switch (key)
                {
                    case Key.Left: Move(-1); break;
                    case Key.Right: Move(1); break;
                    case Key.Up: SetZone(Zone.Tabs); break;
                    case Key.Down: SetZone(Zone.Actions); break;
                    case Key.Enter: Activate_(); break;
                    case Key.I: if (_all.Count == 0) OpenImport().Forget("import des jeux"); else OpenInfo(); break;
                    case Key.Escape: if (_exitArmed) DisarmExit(); break;   // B n'emmène plus sur « Retour au PC » (quitter = tuile + confirmation)
                }
                break;

            case Zone.Actions:
                switch (key)
                {
                    case Key.Left: MoveAction(-1); break;
                    case Key.Right: MoveAction(1); break;
                    case Key.Up: case Key.Escape: if (_exitArmed) DisarmExit(); SetZone(Zone.Shelf); break;
                    case Key.Enter: if (_action == 2) OpenInfo(); else if (_action == 1) QuitGame(); else Activate_(); break;
                    case Key.I: OpenInfo(); break;
                }
                break;
        }
    }

    private void PlayButton_Click(object sender, MouseButtonEventArgs e) => Activate_();

    private void InfoButton_Click(object sender, MouseButtonEventArgs e) => OpenInfo();

    private void QuitButton_Click(object sender, MouseButtonEventArgs e) => QuitGame();
}
