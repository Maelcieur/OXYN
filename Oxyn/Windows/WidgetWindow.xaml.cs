using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Services;
using Oxyn.Widgets;

namespace Oxyn;

/// <summary>
/// Fenêtre d'un module sur le bureau : rattachée au bureau, déplaçable à la souris, position enregistrée.
/// Le cadre et toute l'apparence du module sont dans <see cref="ModuleCard"/>.
/// </summary>
public partial class WidgetWindow : Window
{
    private readonly string _id;
    private readonly ConfigStore _configStore;
    private readonly AppConfig _config;
    private readonly ModuleCard _card;
    private double _margin; // marge transparente actuelle autour de la carte (déjà retirée de la position de la fenêtre)

    // Hôte du bureau auquel la fenêtre est rattachée (0 : fenêtre normale). Rattachée, ses coordonnées sont relatives à
    // l'hôte, qui commence au coin du bureau virtuel (négatif avec un écran à gauche) : Left/Top ne sont alors plus des
    // coordonnées d'écran, toute position passe par les pixels d'écran (DesktopWidgetHost.MoveToScreen / GetWindowRect).
    private nint _host;

    private nint Hwnd => new WindowInteropHelper(this).Handle;

    // Rattachée, WPF ne sait plus placer la fenêtre : il relit sa position en coordonnées d'écran mais la réapplique comme
    // coordonnées relatives à l'hôte (décalage de toute la largeur des écrans de gauche à chaque fois). Ses déplacements
    // sont donc bloqués (WM_WINDOWPOSCHANGING) ; seuls passent les nôtres et le glisser à la souris.
    private bool _nativeMove, _inSizeMove;
    private const int WM_WINDOWPOSCHANGING = 0x0046, WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
    private const uint SWP_NOMOVE = 0x0002;

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_ENTERSIZEMOVE: _inSizeMove = true; break;
            case WM_EXITSIZEMOVE: _inSizeMove = false; break;
            case WM_WINDOWPOSCHANGING when _host != 0 && !_nativeMove && !_inSizeMove:
                // WINDOWPOS : hwnd, hwndInsertAfter, x, y, cx, cy, flags.
                var flagsOffset = 2 * IntPtr.Size + 16;
                var flags = (uint)Marshal.ReadInt32(lParam, flagsOffset);
                Marshal.WriteInt32(lParam, flagsOffset, (int)(flags | SWP_NOMOVE));
                break;
        }
        return 0;
    }

    private void MoveNative(int x, int y)
    {
        _nativeMove = true;
        try { DesktopWidgetHost.MoveToScreen(Hwnd, _host, x, y); }
        finally { _nativeMove = false; }
    }

    /// <summary>Déplace la fenêtre de (dx, dy) en unités WPF, rattachée ou non.</summary>
    public void MoveByDip(double dx, double dy)
    {
        if (dx == 0 && dy == 0) return;
        if (_host == 0 || Hwnd == 0 || DesktopWidgetHost.ScreenPosition(Hwnd) is not { } p)
        {
            Left += dx;
            Top += dy;
            return;
        }
        var s = VisualTreeHelper.GetDpi(this);
        MoveNative( p.X + (int)Math.Round(dx * s.DpiScaleX), p.Y + (int)Math.Round(dy * s.DpiScaleY));
    }

    /// <summary>Déplace la fenêtre de (dx, dy) pixels d'écran.</summary>
    public void MoveByPx(double dx, double dy)
    {
        var s = VisualTreeHelper.GetDpi(this);
        MoveByDip(dx / s.DpiScaleX, dy / s.DpiScaleY);
    }

    /// <summary>Place la carte (hors marge) au point d'écran donné, en unités WPF (comme les positions enregistrées).</summary>
    public void PlaceCard(double x, double y)
    {
        if (_host == 0 || Hwnd == 0)
        {
            Left = x - _margin;
            Top = y - _margin;
            return;
        }
        var s = VisualTreeHelper.GetDpi(this);
        MoveNative(
            (int)Math.Round((x - _margin) * s.DpiScaleX), (int)Math.Round((y - _margin) * s.DpiScaleY));
    }

    /// <summary>Position actuelle de la carte (hors marge), coordonnées d'écran en unités WPF.</summary>
    public Point CardPosition()
    {
        if (Hwnd != 0 && DesktopWidgetHost.ScreenPosition(Hwnd) is { } p)
        {
            var s = VisualTreeHelper.GetDpi(this);
            return new Point(p.X / s.DpiScaleX + _margin, p.Y / s.DpiScaleY + _margin);
        }
        return new Point(Left + _margin, Top + _margin);
    }

    /// <summary>Rectangles (pixels écran) des autres modules, fournis par le gestionnaire pour l'aimantation au relâchement.</summary>
    public Func<WidgetWindow, IReadOnlyList<Rect>>? OthersProvider { get; set; }

    public WidgetWindow(string id, UIElement content, ConfigStore configStore, AppConfig config, double defaultX, double defaultY, bool useDefaultChrome = true)
    {
        InitializeComponent();

        _id = id;
        _configStore = configStore;
        _config = config;
        _card = new ModuleCard(id, content, config, useDefaultChrome);

        Content = _card;

        // Noms lus par les lecteurs d'écran : le module et son cadre.
        var label = WidgetManager.AllWidgets.FirstOrDefault(w => w.Id == id)?.Label ?? id;
        Title = "OXYN · " + label;
        AutomationProperties.SetName(this, "Module " + label);
        AutomationProperties.SetName(_card, label);

        // La carte réserve une marge (ombre, survol) en agrandissant la fenêtre : on se décale d'autant vers le
        // haut et la gauche pour que la carte reste à sa position enregistrée, sans « saut » visible.
        _card.OuterMarginChanged += margin =>
        {
            var delta = margin - _margin;
            _margin = margin;
            MoveByDip(-delta, -delta);
        };

        var saved = config.Layout.FirstOrDefault(w => w.Id == id);
        Left = saved?.X ?? defaultX;
        Top = saved?.Y ?? defaultY;

        Loaded += (_, _) => _card.PlayAppearAnimation();

        // Animations sans fin arrêtées quand personne ne regarde : session verrouillée, veille, fenêtre masquée.
        SessionActivity.PausedChanged += OnSessionPaused;
        IsVisibleChanged += (_, _) => UpdateAnimationPause();
        Closed += (_, _) => SessionActivity.PausedChanged -= OnSessionPaused;
        UpdateAnimationPause();

        MouseEnter += (_, _) => UpdateHoverCursor();
        MouseLeave += (_, _) => UpdateHoverCursor();
    }

    private void OnSessionPaused(bool paused) => UpdateAnimationPause();

    private void UpdateAnimationPause() => _card.SetAnimationsPaused(SessionActivity.IsPaused || !IsVisible);

    /// <summary>Déverrouillé : curseur de déplacement (les boutons gardent leur main) ; verrouillé : curseur normal.</summary>
    private void UpdateHoverCursor()
    {
        var locked = _config.WidgetsLocked;
        Cursor = locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;
    }

    /// <summary>Contenu du module (alimenté par WidgetManager).</summary>
    public UIElement ModuleContent => _card.ModuleContent;

    public ModuleCard PreviewCard => _card;

    public void ApplyAppearance(ModuleAppearance appearance) => _card.ApplyAppearance(appearance);

    public void ApplyFontScale() => _card.ApplyFontScale();

    /// <summary>Pochette du morceau en cours (module Lecture en cours), utilisable comme fond.</summary>
    public void SetMediaArtwork(ImageSource? artwork) => _card.SetMediaArtwork(artwork);

    /// <summary>Clés des éléments déplaçables du module, dans l'ordre d'affichage.</summary>
    public IReadOnlyList<string> MovableKeys => _card.MovableKeys;

    /// <summary>Taille actuelle de la carte, pour initialiser la taille manuelle à partir de l'automatique.</summary>
    public Size CurrentCardSize => _card.CurrentCardSize;

    public static BitmapImage? LoadImage(string? path) => ModuleCard.LoadImage(path);

    /// <summary>Clic sur le module sans le déplacer (aussi quand les positions sont verrouillées).</summary>
    public event Action? Clicked;

    /// <summary>Données (DataContext) de l'élément sous la souris au dernier clic : permet de savoir par exemple quel disque a été cliqué.</summary>
    public object? ClickedItem { get; private set; }

    /// <summary>Élément sous le pointeur à l'appui (avant tout glissé) ; à défaut, lu à la position actuelle de la souris.</summary>
    private object? _pressedItem;
    private bool _hasPressed;

    private void RaiseClicked()
    {
        ClickedItem = _hasPressed ? _pressedItem : FindItemUnderMouse();
        _hasPressed = false;
        Clicked?.Invoke();
    }

    private object? FindItemUnderMouse()
    {
        try { return FindItemAt(Mouse.GetPosition(this)); }
        catch (Exception ex)
        {
            Log.WarnOnce("widget-click-item", "Élément cliqué introuvable", ex);
            return null;
        }
    }

    /// <summary>DataContext de l'élément (propre au module) sous un point de la fenêtre.</summary>
    private object? FindItemAt(Point point) => FindItemAt(this, point, DataContext);

    /// <summary>
    /// DataContext de l'élément sous <paramref name="point"/> (coordonnées de <paramref name="root"/>), en remontant l'arbre visuel puis logique ;
    /// celui de la racine (<paramref name="rootContext"/>) ne compte pas. Un texte ou une pastille à l'intérieur d'une case donne les données de la case.
    /// </summary>
    internal static object? FindItemAt(UIElement root, Point point, object? rootContext)
    {
        try
        {
            var node = root.InputHitTest(point) as DependencyObject;
            while (node is not null)
            {
                if (node is FrameworkElement { DataContext: { } context } && !ReferenceEquals(context, rootContext)) return context;
                node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            }
        }
        catch (Exception ex)
        {
            Log.WarnOnce("widget-click-item", "Élément cliqué introuvable", ex);
        }
        return null;
    }

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        // Rattache la fenêtre au bureau (derrière toute fenêtre normale, comme une icône de bureau)
        // dès que son handle natif existe. Si Explorer redémarre plus tard, le rattachement est
        // perdu ; OXYN redevient alors une fenêtre normale plutôt que de planter.
        HwndSource.FromHwnd(Hwnd)?.AddHook(WndProc);
        if (TryAttach() || DesktopWidgetHost.IsModernDesktop) return;

        // Échec déjà journalisé par l'hôte : un dernier essai un peu plus tard (Explorer encore en démarrage).
        var retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        retry.Tick += (_, _) =>
        {
            retry.Stop();
            if (!TryAttach())
                Log.Warn($"Module « {_id} » : rattachement au bureau impossible, il reste une fenêtre normale");
        };
        retry.Start();
    }

    /// <summary>Rattache la fenêtre au bureau en gardant la carte exactement à sa place à l'écran.</summary>
    private bool TryAttach()
    {
        var card = CardPosition(); // coordonnées d'écran, lues AVANT le rattachement
        var host = DesktopWidgetHost.AttachToDesktop(Hwnd);
        if (host == 0) return false;
        _host = host;
        PlaceCard(card.X, card.Y);
        return true;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => PressAt(e.GetPosition(this));

    /// <summary>
    /// Appui sur le module au point donné (coordonnées de la fenêtre) : l'élément touché est retenu AVANT le glissé (le pointeur peut bouger
    /// pendant celui-ci), puis le module est déplacé ou, verrouillé ou sans déplacement, le clic est signalé.
    /// </summary>
    public void PressAt(Point point)
    {
        _pressedItem = FindItemAt(point);
        _hasPressed = true;
        DragFromContent();
    }

    /// <summary>Déplace le module à la souris (bouton gauche enfoncé), sauf si les positions sont verrouillées.</summary>
    public void DragFromContent()
    {
        // Verrouillé : le clic est quand même signalé, pour pouvoir sélectionner le module et le personnaliser.
        if (_config.WidgetsLocked)
        {
            RaiseClicked();
            return;
        }

        var start = CardPosition();

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // le bouton a été relâché avant que DragMove() ne démarre réellement le déplacement
        }

        // Un simple clic (sans déplacement, à un pixel ou deux près : la main tremble) ne doit pas réécrire le fichier de configuration.
        var moved = CardPosition() - start;
        if (Math.Abs(moved.X) > ClickTolerance || Math.Abs(moved.Y) > ClickTolerance)
        {
            SnapToNeighbours();
            SavePosition();
        }
        else
            RaiseClicked();
    }

    // ---------- Aimantation au relâchement ----------

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private const double ClickTolerance = 2.5;
    private const int VkMenu = 0x12;
    private const double SnapThresholdDip = 10;

    /// <summary>Rectangle de la carte (hors marge d'ombre) en pixels écran, ou null si la fenêtre n'a pas de handle.</summary>
    public Rect? CardRectPx()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var r)) return null;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var m = _margin * scale;
        return new Rect(r.Left + m, r.Top + m, Math.Max(1, r.Right - r.Left - 2 * m), Math.Max(1, r.Bottom - r.Top - 2 * m));
    }

    /// <summary>
    /// Colle le module aux bords et centres des autres modules et de l'écran qui le porte. Alt maintenu : position libre.
    /// </summary>
    private void SnapToNeighbours()
    {
        if ((GetAsyncKeyState(VkMenu) & 0x8000) != 0) return;
        if (CardRectPx() is not { } moving) return;
        try
        {
            var center = new System.Drawing.Point((int)(moving.X + moving.Width / 2), (int)(moving.Y + moving.Height / 2));
            var wa = System.Windows.Forms.Screen.FromPoint(center).WorkingArea;
            var area = new Rect(wa.Left, wa.Top, wa.Width, wa.Height);
            var others = OthersProvider?.Invoke(this) ?? Array.Empty<Rect>();
            var scale = VisualTreeHelper.GetDpi(this);
            var delta = WidgetPlacement.SnapDelta(moving, others, area, SnapThresholdDip * scale.DpiScaleX);
            if (delta.X == 0 && delta.Y == 0) return;
            MoveByPx(delta.X, delta.Y);
        }
        catch (Exception ex)
        {
            Log.WarnOnce("widget:snap", "Aimantation du module impossible", ex);
        }
    }

    private void SavePosition()
    {
        var existing = _config.Layout.FirstOrDefault(w => w.Id == _id);
        if (existing is null)
        {
            existing = new WidgetPosition { Id = _id };
            _config.Layout.Add(existing);
        }

        // Position de la carte, pas de la fenêtre : la marge d'ombre peut changer sans déplacer la sauvegarde.
        var card = CardPosition();
        existing.X = card.X;
        existing.Y = card.Y;
        existing.Visible = true;
        _configStore.SaveNow();
    }
}
