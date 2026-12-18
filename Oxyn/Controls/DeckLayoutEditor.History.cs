using System.Windows.Input;
using Oxyn.Deck;
using Oxyn.Models;

namespace Oxyn.Controls;

/// <summary>
/// Pile d'annulation / rétablissement (logique pure). <see cref="Push"/> enregistre l'état d'AVANT une modification
/// et vide la pile de rétablissement ; <see cref="Undo"/> / <see cref="Redo"/> reçoivent l'état actuel et rendent
/// l'état à restaurer (null s'il n'y en a pas). Taille bornée : les plus anciens états sont oubliés.
/// </summary>
public sealed class UndoHistory<T> where T : class
{
    private readonly List<T> _undo = new();
    private readonly List<T> _redo = new();
    private readonly int _limit;

    public UndoHistory(int limit = 50) => _limit = Math.Max(1, limit);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Push(T before)
    {
        _undo.Add(before);
        if (_undo.Count > _limit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public T? Undo(T current)
    {
        if (_undo.Count == 0) return null;
        var state = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current);
        return state;
    }

    public T? Redo(T current)
    {
        if (_redo.Count == 0) return null;
        var state = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current);
        return state;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}

/// <summary>Instantané de la disposition d'une page : cadres des éléments (dans l'ordre) et cases des tuiles.</summary>
public sealed class DeckLayoutSnapshot
{
    private readonly DeckPage _page;
    private readonly List<DeckElement> _elements;
    private readonly List<(ShortcutItem Item, int? Col, int? Row, int Subpage)> _tiles;

    private DeckLayoutSnapshot(DeckPage page, List<DeckElement> elements, List<(ShortcutItem, int?, int?, int)> tiles)
    {
        _page = page;
        _elements = elements;
        _tiles = tiles;
    }

    public DeckPage Page => _page;

    public static DeckLayoutSnapshot Capture(DeckPage page)
        => new(page,
            page.Elements.Select(e => new DeckElement { Id = e.Id, X = e.X, Y = e.Y, Width = e.Width, Height = e.Height, Visible = e.Visible, Scale = e.Scale }).ToList(),
            page.Apps.Select(a => (a, a.GridCol, a.GridRow, a.AppsSubpage)).ToList());

    /// <summary>Remet la page dans cet état (les objets existants sont modifiés, pas remplacés).</summary>
    public void Restore()
    {
        foreach (var saved in _elements)
        {
            if (_page.Elements.FirstOrDefault(e => e.Id == saved.Id) is not { } element) continue;
            element.X = saved.X;
            element.Y = saved.Y;
            element.Width = saved.Width;
            element.Height = saved.Height;
            element.Visible = saved.Visible;
            element.Scale = saved.Scale;
        }
        var order = _elements.Select((e, index) => (e.Id, index)).ToDictionary(x => x.Id, x => x.index);
        var sorted = _page.Elements.OrderBy(e => order.TryGetValue(e.Id, out var index) ? index : int.MaxValue).ToList(); // tri stable
        _page.Elements.Clear();
        _page.Elements.AddRange(sorted);
        foreach (var (item, col, row, subpage) in _tiles)
        {
            if (!_page.Apps.Contains(item)) continue; // tuile retirée depuis : on ne la ressuscite pas
            item.GridCol = col;
            item.GridRow = row;
            item.AppsSubpage = subpage;
        }
    }
}

public sealed partial class DeckLayoutEditor
{
    private readonly UndoHistory<DeckLayoutSnapshot> _history = new();
    private DeckLayoutSnapshot? _gestureStart;
    private long _lastKeyUndoTick;

    /// <summary>À appeler juste avant une modification faite hors de l'éditeur (disposition appliquée…) pour qu'elle soit annulable.</summary>
    public void RecordUndo()
    {
        if (_deck is null) return;
        _history.Push(DeckLayoutSnapshot.Capture(_deck.Settings.Page));
    }

    private void BeginGesture() => _gestureStart = _deck is null ? null : DeckLayoutSnapshot.Capture(_deck.Settings.Page);

    /// <summary>Fin d'un geste : l'état de départ devient annulable seulement si quelque chose a changé.</summary>
    private void EndGesture(bool changed)
    {
        if (changed && _gestureStart is not null) _history.Push(_gestureStart);
        _gestureStart = null;
    }

    private void RecordKeyUndo()
    {
        // Rafale de flèches : un seul retour en arrière pour la série.
        var now = Environment.TickCount64;
        if (now - _lastKeyUndoTick > 700) RecordUndo();
        _lastKeyUndoTick = now;
    }

    /// <summary>Ctrl+Z / Ctrl+Y (ou Ctrl+Maj+Z) ; vrai si la touche a été traitée.</summary>
    private bool HandleUndoKey(System.Windows.Input.KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return false;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.Key == Key.Z && !shift) Undo();
        else if (e.Key == Key.Y || e.Key == Key.Z && shift) Redo();
        else return false;
        e.Handled = true;
        return true;
    }

    public bool Undo() => Travel(current => _history.Undo(current));

    public bool Redo() => Travel(current => _history.Redo(current));

    private bool Travel(Func<DeckLayoutSnapshot, DeckLayoutSnapshot?> step)
    {
        if (_deck is null) return false;
        var page = _deck.Settings.Page;
        var target = step(DeckLayoutSnapshot.Capture(page));
        if (target is null) return false;
        if (!_deck.Settings.Pages.Contains(target.Page)) return false; // page supprimée depuis
        if (!ReferenceEquals(target.Page, page)) _deck.SetPage(_deck.Settings.Pages.IndexOf(target.Page));
        target.Restore();
        _deck.Screen.Sync();
        foreach (var element in target.Page.Elements.Where(e => e.Visible)) _deck.Place(element.Id);
        _deck.RefreshShortcuts();
        Rebuild();
        LayoutChanged?.Invoke();
        VisibilityChanged?.Invoke();
        return true;
    }
}
