using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Saisie de la Barre de recherche, posée par-dessus le module : la vue de recherche (<see cref="SearchBarView"/> : champ, puis liste de
/// recherche, adresse, favoris, suggestions du moteur, commandes /xxx) dans une carte aux couleurs de la barre.
/// Se ferme dès qu'elle perd le focus.
/// </summary>
public sealed class SearchBarWindow : Window
{
    private readonly SearchBarView _view;
    private readonly Rect _field;
    private readonly bool _above;
    private bool _closing;

    public SearchBarWindow(SearchBarSettings settings, Rect field, bool favorites, Rect? workArea = null)
    {
        _field = field;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Title = "OXYN — Recherche";
        SetResourceReference(FontFamilyProperty, "TextFont");
        Width = Math.Max(field.Width, 320) + 24; // + marge de l'ombre
        Left = field.Left - 12;

        // Liste au-dessus du champ si la place manque en dessous (module en bas de l'écran).
        var work = workArea ?? SystemParameters.WorkArea; // zone de travail de l'écran de la barre (pas forcément le principal)
        _above = work.Bottom - field.Bottom < 420 && field.Top - work.Top > work.Bottom - field.Bottom;
        Top = field.Top - 12;

        _view = new SearchBarView(settings, field.Height, favorites, _above, () => IsActive);
        _view.CloseRequested += SafeClose;

        var card = new Border
        {
            Margin = new Thickness(12), CornerRadius = new CornerRadius(Math.Clamp(field.Height / 2, 12, 24)), BorderThickness = new Thickness(1), Child = _view,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.45 * settings.PopupOpacity, Color = Colors.Black }
        };
        // Couleurs de la barre ; fond presque opaque pour que la liste reste lisible par-dessus n'importe quoi.
        card.Background = Widgets.SearchBarWidgetContent.LookBrush(settings.BarColor, settings.PopupOpacity, Color.FromRgb(0x1B, 0x1D, 0x22));
        card.BorderBrush = Widgets.SearchBarWidgetContent.LookBrush(settings.BorderColor, settings.BorderOpacity, Colors.White);
        Widgets.SearchBarWidgetContent.ApplyContrast(this, settings.BarColor, settings.PopupOpacity);
        Content = card;

        SizeChanged += (_, _) => { if (_above) Top = _field.Bottom + 12 - ActualHeight; };
        Deactivated += (_, _) => { if (!Widgets.SearchBarWidgetContent.EngineMenuOpen) SafeClose(); };
        ContentRendered += (_, _) => FocusInput();
    }

    /// <summary>Le module est sur le bureau (autre fenêtre au premier plan) : on force le premier plan pour pouvoir taper.</summary>
    private void FocusInput()
    {
        Activate();
        if (!IsActive) ConsoleMode.GameWindowTracker.ForceForeground(new WindowInteropHelper(this).Handle);
        _view.FocusBox();
    }

    private void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        _view.Shutdown();
        // Close() pendant Deactivated lève une exception dans certains cas : reporté.
        Dispatcher.BeginInvoke(Close, DispatcherPriority.Background);
    }
}
