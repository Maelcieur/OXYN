using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Surface d'une page de l'île. Sans placement enregistré, les éléments se rangent seuls (boutons en grille, widgets côte à côte et mis à
/// l'échelle de la largeur, réglettes pleine largeur) ; sinon chacun garde la place et la taille choisies par l'utilisateur.
/// </summary>
internal sealed class IslandBoard : Panel
{
    public const double Gap = 8;
    private const double TileHeight = 62, MaxFill = 1.5, FillHeight = 260;
    /// <summary>Réduction acceptée pour garder deux widgets côte à côte plutôt que l'un sous l'autre.</summary>
    private const double MinShrink = 0.75;

    private enum Kind { Tile, Widget, Block }

    /// <summary>Un élément posé : <see cref="Key"/> l'identifie dans <see cref="IslandPage.Places"/>.</summary>
    private sealed class Slot
    {
        public required string Key, Label;
        public required Kind Kind;
        public required FrameworkElement Element;
        public double MinWidth;
        public Rect Rect;
        public Size Natural;
        public double Fill; // échelle automatique retenue (widgets)
    }

    private readonly List<Slot> _slots = new();
    private readonly IslandPage _page;
    private readonly double _width, _widgetScale;

    /// <summary>Les éléments viennent d'être disposés : les cadres d'édition se recalent.</summary>
    public event Action? Arranged;

    public IslandBoard(IslandPage page, double width, double widgetScale)
    {
        (_page, _width, _widgetScale) = (page, width, widgetScale);
        Width = width;
        HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        VerticalAlignment = System.Windows.VerticalAlignment.Top;
    }

    public void AddTile(string key, string label, FrameworkElement tile)
    {
        tile.Height = double.NaN;
        Add(new Slot { Key = key, Label = label, Kind = Kind.Tile, Element = tile, MinWidth = 48 });
    }

    /// <summary>Module complet : agrandi ou réduit d'un bloc, jamais coupé ni déformé.</summary>
    public void AddWidget(string key, string label, ModuleCard card)
        => Add(new Slot { Key = key, Label = label, Kind = Kind.Widget, Element = new Viewbox { Child = card, Stretch = Stretch.Uniform }, MinWidth = 60 });

    public void AddBlock(string key, string label, FrameworkElement block, double minWidth)
        => Add(new Slot { Key = key, Label = label, Kind = Kind.Block, Element = block, MinWidth = Math.Min(minWidth, _width) });

    private void Add(Slot slot)
    {
        _slots.Add(slot);
        Children.Add(slot.Element);
    }

    public IEnumerable<(string Key, string Label, Rect Rect)> Items => _slots.Select(s => (s.Key, s.Label, s.Rect));

    public Rect RectOf(string key) => _slots.FirstOrDefault(s => s.Key == key)?.Rect ?? Rect.Empty;

    // ---------- Disposition ----------

    protected override Size MeasureOverride(Size available)
    {
        foreach (var slot in _slots.Where(s => s.Kind == Kind.Widget))
        {
            slot.Element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            slot.Natural = slot.Element.DesiredSize;
        }
        if (_page.Places is { } places) PlaceFreely(places); else Flow(_slots, 0);
        // Hauteur libre : un contenu qui grandit (résultats de recherche…) redemande alors la mise en page.
        foreach (var slot in _slots) slot.Element.Measure(slot.Kind == Kind.Tile ? slot.Rect.Size : new Size(slot.Rect.Width, double.PositiveInfinity));
        return new Size(_width, _slots.Count == 0 ? 0 : Math.Ceiling(_slots.Max(s => s.Rect.Bottom)));
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var slot in _slots) slot.Element.Arrange(slot.Rect);
        Arranged?.Invoke();
        return final;
    }

    private static double HeightAt(Slot slot, double width)
    {
        if (slot.Kind == Kind.Widget) return slot.Natural.Width < 1 ? 0 : slot.Natural.Height * width / slot.Natural.Width;
        slot.Element.Measure(new Size(width, double.PositiveInfinity));
        return slot.Element.DesiredSize.Height;
    }

    /// <summary>Rangement automatique, dans l'ordre de la page, à partir de <paramref name="top"/>.</summary>
    private void Flow(IReadOnlyList<Slot> slots, double top)
    {
        var y = top;
        for (var i = 0; i < slots.Count;)
        {
            var kind = slots[i].Kind;
            var group = slots.Skip(i).TakeWhile(s => s.Kind == kind).ToList();
            i += group.Count;
            switch (kind)
            {
                case Kind.Tile: y = FlowTiles(group, y); break;
                case Kind.Widget: y = FlowWidgets(group, y); break;
                default:
                    foreach (var slot in group)
                    {
                        slot.Rect = new Rect(0, y, _width, HeightAt(slot, _width));
                        y = slot.Rect.Bottom + Gap;
                    }
                    break;
            }
        }
    }

    private double FlowTiles(List<Slot> tiles, double y)
    {
        var columns = Columns(tiles.Count, _width);
        var wide = (_width - (columns - 1) * Gap) / columns;
        for (var i = 0; i < tiles.Count; i++)
            tiles[i].Rect = new Rect(i % columns * (wide + Gap), y + i / columns * (TileHeight + Gap), wide, TileHeight);
        return tiles[^1].Rect.Bottom + Gap;
    }

    /// <summary>Colonnes d'une grille de boutons : lignes aussi égales que possible.</summary>
    public static int Columns(int count, double width)
    {
        var most = Math.Clamp((int)((width + Gap) / (80 + Gap)), 1, 8);
        var rows = (int)Math.Ceiling(count / (double)most);
        return Math.Max(1, (int)Math.Ceiling(count / (double)Math.Max(1, rows)));
    }

    /// <summary>Widgets côte à côte tant que la place suffit ; chaque ligne est ensuite agrandie d'un même facteur pour occuper la largeur.</summary>
    private double FlowWidgets(List<Slot> widgets, double y)
    {
        var packing = Math.Min(1, _widgetScale) * MinShrink;
        for (var i = 0; i < widgets.Count;)
        {
            var row = new List<Slot>();
            var sum = 0.0;
            while (i < widgets.Count && (row.Count == 0 || sum + widgets[i].Natural.Width * packing + Gap * row.Count <= _width))
            {
                sum += widgets[i].Natural.Width * packing;
                row.Add(widgets[i++]);
            }
            var natural = Math.Max(1, row.Sum(s => s.Natural.Width));
            var room = _width - Gap * (row.Count - 1);
            var tall = Math.Max(1, row.Max(s => s.Natural.Height));
            var fits = room / natural;
            var scale = Math.Min(fits, Math.Min(MaxFill, Math.Max(1, FillHeight / tall)) * _widgetScale);
            // Une valeur qui gagne ou perd un chiffre ne doit pas faire respirer toute la ligne.
            if (row[0].Fill > 0 && row[0].Fill <= fits && Math.Abs(row[0].Fill - scale) < scale * 0.05) scale = row[0].Fill;
            row[0].Fill = scale;

            var x = (_width - natural * scale - Gap * (row.Count - 1)) / 2;
            var height = tall * scale;
            foreach (var slot in row)
            {
                var (w, h) = (slot.Natural.Width * scale, slot.Natural.Height * scale);
                slot.Rect = new Rect(Math.Max(0, x), y + (height - h) / 2, w, h);
                x += w + Gap;
            }
            y += height + Gap;
        }
        return y;
    }

    /// <summary>Places choisies. Ce qui a grandi depuis (résultats de recherche, alertes) pousse ce qui est dessous au lieu de le recouvrir.</summary>
    private void PlaceFreely(Dictionary<string, IslandPlace> places)
    {
        var f = _page.PlacesWidth > 0 ? _width / _page.PlacesWidth : 1; // largeur de l'île changée depuis : tout suit
        var placed = new List<(Slot Slot, double Bottom, double Shift)>();
        foreach (var (slot, p) in _slots.Where(s => places.ContainsKey(s.Key)).Select(s => (s, places[s.Key])).OrderBy(x => x.Item2.Y))
        {
            var width = Math.Clamp(slot.Kind == Kind.Widget ? slot.Natural.Width * p.Scale * f : p.Width * f, Math.Min(slot.MinWidth, _width), _width);
            var height = slot.Kind == Kind.Tile ? Math.Max(36, p.Height * f) : HeightAt(slot, width);
            var x = Math.Clamp(p.X * f, 0, _width - width);
            var top = Math.Max(0, p.Y * f);
            var shift = 0.0;
            foreach (var above in placed)
                if (top >= above.Bottom - 1 && x < above.Slot.Rect.Right - 1 && x + width > above.Slot.Rect.Left + 1)
                    shift = Math.Max(shift, above.Slot.Rect.Bottom - above.Bottom);
            slot.Rect = new Rect(x, top + shift, width, height);
            placed.Add((slot, top + p.Height * f, shift));
        }
        var rest = _slots.Where(s => !places.ContainsKey(s.Key)).ToList();
        if (rest.Count > 0) Flow(rest, placed.Count == 0 ? 0 : placed.Max(p => p.Slot.Rect.Bottom) + Gap);
    }

    // ---------- Modification à la souris ----------

    /// <summary>Fige la disposition affichée : chaque élément peut ensuite bouger sans déplacer les autres.</summary>
    public void Freeze()
    {
        var places = new Dictionary<string, IslandPlace>();
        foreach (var slot in _slots) places[slot.Key] = PlaceOf(slot, slot.Rect);
        (_page.Places, _page.PlacesWidth) = (places, _width);
    }

    private static IslandPlace PlaceOf(Slot slot, Rect r) => new()
    {
        X = Math.Round(r.X, 1), Y = Math.Round(r.Y, 1), Width = Math.Round(r.Width, 1), Height = Math.Round(r.Height, 1),
        Scale = slot.Natural.Width < 1 ? 1 : Math.Round(r.Width / slot.Natural.Width, 4)
    };

    /// <summary>Déplace un élément (la disposition doit être figée) ; il reste dans la largeur de l'île.</summary>
    public void Move(string key, double x, double y)
    {
        if (_slots.FirstOrDefault(s => s.Key == key) is not { } slot || _page.Places is not { } places) return;
        slot.Rect = new Rect(Math.Clamp(x, 0, Math.Max(0, _width - slot.Rect.Width)), Math.Max(0, y), slot.Rect.Width, slot.Rect.Height);
        places[key] = PlaceOf(slot, slot.Rect);
        InvalidateMeasure();
    }

    /// <summary>
    /// Redimensionne un élément depuis son coin bas droit : un widget garde ses proportions, un bouton est libre, les autres prennent la
    /// hauteur de leur contenu.
    /// </summary>
    public void Resize(string key, Rect start, double dx, double dy, Func<double, double> snapRight)
    {
        if (_slots.FirstOrDefault(s => s.Key == key) is not { } slot || _page.Places is not { } places || start.Width < 1) return;
        var width = start.Width + dx;
        if (slot.Kind == Kind.Widget)
            width = start.Width * (1 + (dx * start.Width + dy * start.Height) / (start.Width * start.Width + start.Height * start.Height));
        width = Math.Clamp(snapRight(start.X + width) - start.X, slot.MinWidth, Math.Max(slot.MinWidth, _width - start.X));
        var height = slot.Kind == Kind.Tile ? Math.Clamp(start.Height + dy, 36, 400) : HeightAt(slot, width);
        slot.Rect = new Rect(start.X, start.Y, width, height);
        places[key] = PlaceOf(slot, slot.Rect);
        InvalidateMeasure();
    }

    /// <summary>Clés des éléments d'une page : l'identifiant, suivi d'un numéro pour un élément présent plusieurs fois.</summary>
    public static List<string> KeysOf(IReadOnlyList<string> items)
    {
        var seen = new Dictionary<string, int>();
        return items.Select(id => (seen[id] = seen.GetValueOrDefault(id) + 1) == 1 ? id : $"{id}#{seen[id]}").ToList();
    }
}
