using System.Windows;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Panneau vertical qui passe sur plusieurs colonnes quand la largeur le permet (rubriques de l'inspecteur sur une page large) : chaque colonne
/// a au moins <see cref="MinColumnWidth"/>, et chaque enfant va dans la colonne la plus courte à cet instant. À une seule colonne, il se
/// comporte comme une pile verticale.
/// </summary>
public sealed class ColumnFlowPanel : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(ColumnFlowPanel),
        new FrameworkPropertyMetadata(480.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(ColumnFlowPanel),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Largeur minimale d'une colonne.</summary>
    public double MinColumnWidth
    {
        get => (double)GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    /// <summary>Nombre maximal de colonnes.</summary>
    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    /// <summary>Espace entre deux colonnes.</summary>
    public const double Gap = 32;

    private int _columns = 1;
    private int[] _assignment = Array.Empty<int>();

    /// <summary>Nombre de colonnes utilisées à la dernière mesure.</summary>
    public int Columns => _columns;

    /// <summary>Nombre de colonnes pour une largeur donnée (une seule si la largeur est infinie).</summary>
    public static int ColumnsFor(double width, double minColumn, int maxColumns)
    {
        if (double.IsInfinity(width) || double.IsNaN(width)) return 1;
        var count = (int)Math.Floor((width + Gap) / (Math.Max(1, minColumn) + Gap));
        return Math.Clamp(count, 1, Math.Max(1, maxColumns));
    }

    protected override Size MeasureOverride(Size available)
    {
        _columns = ColumnsFor(available.Width, MinColumnWidth, MaxColumns);
        var columnWidth = double.IsInfinity(available.Width) ? double.PositiveInfinity : (available.Width - Gap * (_columns - 1)) / _columns;
        var heights = new double[_columns];
        _assignment = new int[InternalChildren.Count];

        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(columnWidth, double.PositiveInfinity));
            var column = 0;
            for (var c = 1; c < _columns; c++)
                if (heights[c] < heights[column]) column = c;
            _assignment[i] = column;
            heights[column] += child.DesiredSize.Height;
        }
        var width = double.IsInfinity(available.Width) ? InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Width).DefaultIfEmpty(0).Max() : available.Width;
        return new Size(width, heights.Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Math.Max(1, _columns);
        var columnWidth = (finalSize.Width - Gap * (columns - 1)) / columns;
        var tops = new double[columns];
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            var column = i < _assignment.Length ? _assignment[i] : 0;
            child.Arrange(new Rect(column * (columnWidth + Gap), tops[column], Math.Max(0, columnWidth), child.DesiredSize.Height));
            tops[column] += child.DesiredSize.Height;
        }
        return finalSize;
    }
}
