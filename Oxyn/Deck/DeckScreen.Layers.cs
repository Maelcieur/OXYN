using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Services;

namespace Oxyn.Deck;

/// <summary>Ce que <see cref="DeckScreen"/> fournit au rendu élément par élément (voir DeckController.Render.cs).</summary>
public sealed partial class DeckScreen
{
    private bool _redraw = true;

    /// <summary>Vrai une seule fois après un changement qui touche tout l'écran (page, fond, éléments ajoutés, saisie).</summary>
    public bool TakeRedrawRequest()
    {
        var wanted = _redraw;
        _redraw = false;
        return wanted;
    }

    /// <summary>
    /// Vrai quand l'écran ne se résume pas à un fond fixe et des éléments posés dessus : GIF, transition de page, saisie de texte,
    /// couleur de fond translucide. Il est alors rendu d'un bloc.
    /// </summary>
    public bool NeedsWholeRender => _overlay is not null || _canvas.HasAnimatedProperties || _canvas.RenderTransform != Transform.Identity
        || AnimatedGif.IsGif(_settings.BackgroundImage) || Background is not SolidColorBrush { Color.A: 255 };

    /// <summary>Éléments de la page affichée, du fond vers l'avant, puis les points de page.</summary>
    public IEnumerable<FrameworkElement> Layers
        => _elements.Values.Select(e => e.Frame).OrderBy(System.Windows.Controls.Panel.GetZIndex).Append(_dots);

    /// <summary>Dessine le fond seul (couleur, image, assombrissement).</summary>
    public void RenderBackdrop(RenderTargetBitmap bitmap)
    {
        var color = new DrawingVisual();
        using (var dc = color.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, ScreenWidth, ScreenHeight));
        bitmap.Clear();
        bitmap.Render(color);
        bitmap.Render(_backgroundImage);
        bitmap.Render(_backgroundDim);
    }
}
