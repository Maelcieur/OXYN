using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Oxyn.Controls;
using Oxyn.Services;
using Cursors = System.Windows.Input.Cursors;
using Grid = System.Windows.Controls.Grid;

namespace Oxyn;

// Redimensionnement à la souris : poignée du coin bas droit, visible au survol quand les positions ne sont pas verrouillées.
public partial class WidgetWindow
{
    private const double GripSize = 20, OriginalSizeTolerance = 0.03;

    private Grid? _grip;
    private bool _resizing;
    private System.Drawing.Point _resizeFrom;
    private Size _resizeCard, _resizeContent;
    private double _resizeScale;

    /// <summary>Apparence à modifier ; null : module sans taille réglable (barre de raccourcis).</summary>
    public Func<ModuleAppearance?>? AppearanceProvider { get; set; }

    /// <summary>Largeur demandée pour un module qui règle la sienne (barre de recherche).</summary>
    public Action<double>? WidthRequested { get; set; }

    /// <summary>Redimensionnement terminé : à enregistrer.</summary>
    public event Action? Resized;

    private Grid WithGrip(ModuleCard card)
    {
        _grip = new Grid
        {
            Width = GripSize, Height = GripSize, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
            Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE, Visibility = Visibility.Collapsed,
            ToolTip = "Glisser pour changer la taille (Alt : sans aimantation). Double-clic : taille d'origine."
        };
        var mark = new Path
        {
            Data = Geometry.Parse("M 14,6 L 6,14 M 14,11 L 11,14"), StrokeThickness = 1.6, Opacity = 0.75, IsHitTestVisible = false,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        mark.SetResourceReference(Shape.StrokeProperty, "TextBrush");
        _grip.Children.Add(mark);
        _grip.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2) RestoreSize(); else BeginResize();
        };
        _grip.MouseMove += (_, _) => ContinueResize();
        _grip.MouseLeftButtonUp += (_, e) => { e.Handled = true; _grip.ReleaseMouseCapture(); };
        _grip.LostMouseCapture += (_, _) => EndResize();
        return new Grid { Children = { card, _grip } };
    }

    private void UpdateGrip()
    {
        if (_grip is null) return;
        _grip.Margin = new Thickness(0, 0, _margin, _margin);
        var shown = _resizing || IsMouseOver && !_config.WidgetsLocked && (AppearanceProvider is not null || WidthRequested is not null);
        _grip.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginResize()
    {
        if (_config.WidgetsLocked) return;
        _resizeFrom = System.Windows.Forms.Cursor.Position;
        _resizeCard = _card.CurrentCardSize;
        var inset = _card.ChromeInset;
        _resizeContent = new Size(Math.Max(1, _resizeCard.Width - inset.Width), Math.Max(1, _resizeCard.Height - inset.Height));
        _resizeScale = AppearanceProvider?.Invoke()?.ContentScale ?? 1;
        _resizing = _grip!.CaptureMouse();
    }

    private void ContinueResize()
    {
        if (!_resizing) return;
        var now = System.Windows.Forms.Cursor.Position;
        var dpi = VisualTreeHelper.GetDpi(this);
        ResizeBy((now.X - _resizeFrom.X) / dpi.DpiScaleX, (now.Y - _resizeFrom.Y) / dpi.DpiScaleY, free: (GetAsyncKeyState(VkMenu) & 0x8000) != 0);
    }

    /// <summary>
    /// Nouvelle taille pour un coin déplacé de (dx, dy) depuis l'appui. Taille automatique : tout le widget grandit d'un bloc, sans vide ni
    /// coupure ; taille fixe : largeur et hauteur libres.
    /// </summary>
    private void ResizeBy(double dx, double dy, bool free)
    {
        if (WidthRequested is { } request)
        {
            request(_resizeContent.Width + dx);
            return;
        }
        if (AppearanceProvider?.Invoke() is not { } look) return;
        if (look.AutoSize)
        {
            var (w, h) = (_resizeContent.Width, _resizeContent.Height);
            var factor = 1 + (dx * w + dy * h) / (w * w + h * h);
            if (!free)
            {
                var right = SnapEdge(_resizeCard.Width + w * (factor - 1), vertical: true);
                var bottom = SnapEdge(_resizeCard.Height + h * (factor - 1), vertical: false);
                if (right is { } r) factor = 1 + (r - _resizeCard.Width) / w;
                else if (bottom is { } b) factor = 1 + (b - _resizeCard.Height) / h;
            }
            var scale = _resizeScale * factor;
            if (!free && Math.Abs(scale - 1) < OriginalSizeTolerance) scale = 1;
            look.ContentScale = Math.Round(scale, 3);
        }
        else
        {
            var (width, height) = (_resizeCard.Width + dx, _resizeCard.Height + dy);
            if (!free) (width, height) = (SnapEdge(width, vertical: true) ?? width, SnapEdge(height, vertical: false) ?? height);
            look.Width = Math.Round(Math.Clamp(width, 80, 2000));
            look.Height = Math.Round(Math.Clamp(height, 50, 2000));
        }
        _card.ApplySize(look);
    }

    /// <summary>Largeur (ou hauteur) qui aligne le bord droit (ou bas) sur un module voisin, null s'il n'y en a pas d'assez proche.</summary>
    private double? SnapEdge(double size, bool vertical)
    {
        if (CardRectPx() is not { } card || OthersProvider?.Invoke(this) is not { Count: > 0 } others) return null;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var start = vertical ? card.Left : card.Top;
        var best = others.SelectMany(o => vertical ? new[] { o.Left, o.Right } : new[] { o.Top, o.Bottom })
            .Select(edge => (edge - start) / dpi).Where(s => s > 40).OrderBy(s => Math.Abs(s - size)).FirstOrDefault();
        return best > 0 && Math.Abs(best - size) <= SnapThresholdDip * 0.7 ? best : null;
    }

    private void EndResize()
    {
        if (!_resizing) return;
        _resizing = false;
        UpdateGrip();
        Resized?.Invoke();
    }

    /// <summary>Taille d'origine : automatique, sans agrandissement.</summary>
    public void RestoreSize()
    {
        if (WidthRequested is { } request) request(new SearchBarSettings().BarWidth);
        else if (AppearanceProvider?.Invoke() is { } look)
        {
            (look.AutoSize, look.ContentScale) = (true, 1);
            _card.ApplyAppearance(look);
        }
        Resized?.Invoke();
    }
}
