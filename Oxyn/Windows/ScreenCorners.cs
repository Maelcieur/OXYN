using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Coins arrondis de l'écran : une toute petite fenêtre par coin, devant tout et transparente à la souris (une seule fenêtre plein écran
/// obligerait Windows à la composer en permanence).
/// </summary>
internal sealed class ScreenCorners
{
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    private const nint HwndTopmost = -1;

    private readonly ScreenCornerSettings _settings;
    private readonly List<Corner> _corners = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _suspended, _closed;
    private nint _lastForeground;

    public ScreenCorners(ScreenCornerSettings settings)
    {
        _settings = settings;
        _watch.Tick += (_, _) => Guard(Watch);
    }

    /// <summary>Applique les réglages et la disposition actuelle des écrans.</summary>
    public void Apply() => Guard(() =>
    {
        if (_closed) return;
        var wanted = new List<(string Screen, bool Right, bool Bottom, double Radius)>();
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (_settings.Enabled && !_suspended)
            foreach (var screen in screens.Where(s => _settings.Screen.Length == 0 || s.DeviceName == _settings.Screen))
            {
                wanted.Add((screen.DeviceName, false, false, _settings.TopLeft));
                wanted.Add((screen.DeviceName, true, false, _settings.TopRight));
                wanted.Add((screen.DeviceName, false, true, _settings.BottomLeft));
                wanted.Add((screen.DeviceName, true, true, _settings.BottomRight));
            }
        wanted.RemoveAll(w => w.Radius < 1);

        foreach (var corner in _corners.Where(c => !wanted.Any(w => c.Is(w.Screen, w.Right, w.Bottom))).ToList())
        {
            _corners.Remove(corner);
            corner.Close();
        }
        var fill = Widgets.WidgetUi.Brush(_settings.Color, Colors.Black);
        foreach (var (name, right, bottom, radius) in wanted)
        {
            var corner = _corners.FirstOrDefault(c => c.Is(name, right, bottom));
            if (corner is null) _corners.Add(corner = new Corner(name, right, bottom));
            corner.Set(screens.First(s => s.DeviceName == name).Bounds, radius, fill);
        }
        if (_corners.Count == 0) { _watch.Stop(); return; }
        _watch.Start();
        Watch();
    });

    /// <summary>Mode console, session verrouillée : plus rien à l'écran.</summary>
    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        Apply();
    }

    public void Close()
    {
        _closed = true;
        _watch.Stop();
        foreach (var corner in _corners) corner.Close();
        _corners.Clear();
    }

    /// <summary>Plein écran, fenêtre passée devant, place perdue (changement de mise à l'échelle) : vérifiés chaque seconde.</summary>
    private void Watch()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var raise = foreground != _lastForeground;
        _lastForeground = foreground;
        foreach (var corner in _corners)
        {
            var visible = !(_settings.HideInFullscreen && IslandWindow.CoversMonitor(foreground, corner.Monitor));
            corner.Show(visible, raise);
        }
    }

    private static void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) { Log.WarnOnce("screencorners", "Coins de l'écran non affichés", ex); }
    }

    /// <summary>Un coin d'un écran.</summary>
    private sealed class Corner
    {
        private readonly string _screen;
        private readonly bool _right, _bottom;
        private readonly CornerFace _face;
        private readonly Window _window;
        private readonly nint _hwnd;
        private NativeMethods.RECT _bounds;

        public Corner(string screen, bool right, bool bottom)
        {
            (_screen, _right, _bottom) = (screen, right, bottom);
            _face = new CornerFace(right, bottom);
            _window = new Window
            {
                Title = "OXYN - coin de l'écran", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false, Topmost = true, Content = _face,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, Width = 10, Height = 10
            };
            _hwnd = new WindowInteropHelper(_window).EnsureHandle();
            // Transparente à la souris, absente d'Alt+Tab, jamais active.
            NativeMethods.SetWindowLongPtr(_hwnd, -20, NativeMethods.GetWindowLongPtr(_hwnd, -20) | 0x20 | 0x80 | 0x08000000);
        }

        public nint Monitor { get; private set; }

        public bool Is(string screen, bool right, bool bottom) => _screen == screen && _right == right && _bottom == bottom;

        public void Set(System.Drawing.Rectangle screen, double radius, Brush fill)
        {
            Monitor = MonitorFromPoint(new NativeMethods.POINT { X = screen.X + screen.Width / 2, Y = screen.Y + screen.Height / 2 }, 2);
            var dpi = GetDpiForMonitor(Monitor, 0, out var x, out _) == 0 ? x / 96.0 : 1;
            var size = Math.Max(1, (int)Math.Round(radius * dpi));
            var left = _right ? screen.Right - size : screen.Left;
            var top = _bottom ? screen.Bottom - size : screen.Top;
            _bounds = new NativeMethods.RECT { Left = left, Top = top, Right = left + size, Bottom = top + size };
            _face.Fill = fill;
            if (_window.IsVisible) Place();
        }

        public void Show(bool visible, bool raise)
        {
            if (visible != _window.IsVisible)
            {
                if (visible) _window.Show(); else _window.Hide();
                raise = true;
            }
            if (!visible) return;
            if (!NativeMethods.GetWindowRect(_hwnd, out var r) || r.Left != _bounds.Left || r.Top != _bounds.Top || r.Right != _bounds.Right || r.Bottom != _bounds.Bottom) Place();
            else if (raise) NativeMethods.SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
        }

        private void Place()
            => NativeMethods.SetWindowPos(_hwnd, HwndTopmost, _bounds.Left, _bounds.Top, _bounds.Right - _bounds.Left, _bounds.Bottom - _bounds.Top, SwpNoActivate);

        public void Close() => _window.Close();
    }

    /// <summary>Carré plein, creusé d'un quart de cercle du côté de l'écran.</summary>
    private sealed class CornerFace : FrameworkElement
    {
        private readonly bool _right, _bottom;
        private Brush _fill = Brushes.Black;

        public CornerFace(bool right, bool bottom) => (_right, _bottom) = (right, bottom);

        public Brush Fill
        {
            set
            {
                _fill = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            Point At(double x, double y) => new(_right ? w - x : x, _bottom ? h - y : y);
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(At(0, 0), isFilled: true, isClosed: true);
                g.LineTo(At(w, 0), false, false);
                g.ArcTo(At(0, h), new Size(w, h), 0, false, _right == _bottom ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, false, false);
            }
            shape.Freeze();
            dc.DrawGeometry(_fill, null, shape);
        }
    }

    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativeMethods.POINT point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
}
