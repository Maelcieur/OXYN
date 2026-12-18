using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Oxyn.Controls;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Barres de capteurs : une barre par donnée choisie (températures, charges, VRAM, ventilateurs…). À l'horizontale
/// (par défaut) : nom à gauche, barre, valeur à droite ; à la verticale : nom au-dessus, valeur en dessous.
/// Barres en segments, pleines ou en dégradé, couleur par barre, couleur d'alerte.
/// </summary>
public sealed class SensorBarsWidgetContent : UserControl
{
    private sealed class Bar(SensorBarItem item, TextBlock label, TextBlock value, Grid fill)
    {
        public SensorBarItem Item { get; } = item;
        public TextBlock Label { get; } = label;
        public TextBlock Value { get; } = value;
        public Grid Fill { get; } = fill;
        // Visuels créés une fois (voir Draw).
        public Color Color;
        public SolidColorBrush? Lit, Dim;
        public LinearGradientBrush? Gradient;
        public DropShadowEffect? Glow;
        public StackPanel? Panel;
        public Border[]? Segments;
        public Border? Solid;
        public int LitCount;
    }

    private readonly List<Bar> _bars = new();
    private SensorBarsSettings _settings = new() { Items = SensorBarsSettings.DefaultItems() };
    private IReadOnlyDictionary<string, SensorReading>? _values;

    private bool Horizontal => _settings.Orientation != "Vertical";

    public SensorBarsWidgetContent() => Apply(_settings);

    /// <summary>Réglages changés : les barres sont reconstruites.</summary>
    public void Apply(SensorBarsSettings settings)
    {
        _settings = settings;
        _bars.Clear();
        if (settings.Items.Count == 0)
        {
            var empty = WidgetUi.Text("label", 12, sub: true);
            empty.Text = "Ajoute des données dans la personnalisation du module.";
            Content = empty;
            return;
        }

        var list = new Grid();
        if (Horizontal)
        {
            list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        for (var i = 0; i < settings.Items.Count; i++)
        {
            var item = settings.Items[i];
            var label = WidgetUi.Text("label", 11.5, sub: true, weight: FontWeights.SemiBold);
            var value = WidgetUi.Text("value", 13, number: true, weight: FontWeights.SemiBold);
            var fill = new Grid();
            var track = new Border
            {
                Width = Horizontal ? settings.BarHeight : settings.BarWidth,
                Height = Horizontal ? settings.BarWidth : settings.BarHeight,
                CornerRadius = new CornerRadius(settings.CornerRadius), ClipToBounds = settings.Style != "Segments", Child = fill,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            if (settings.Style != "Segments") track.SetResourceReference(Border.BackgroundProperty, "TileStrongBrush");
            var gap = i == 0 ? 0 : settings.Spacing;

            if (Horizontal)
            {
                list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                label.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new Thickness(0, gap, 12, 0);
                track.Margin = new Thickness(0, gap, 0, 0);
                value.Margin = new Thickness(12, gap, 0, 0);
                value.MinWidth = 64;
                value.TextAlignment = TextAlignment.Right;
                Grid.SetRow(label, i);
                Grid.SetRow(track, i);
                Grid.SetRow(value, i);
                Grid.SetColumn(track, 1);
                Grid.SetColumn(value, 2);
                list.Children.Add(label);
                list.Children.Add(track);
                list.Children.Add(value);
            }
            else
            {
                list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                label.HorizontalAlignment = value.HorizontalAlignment = HorizontalAlignment.Center;
                label.Margin = new Thickness(0, 0, 0, 6);
                value.Margin = new Thickness(0, 6, 0, 0);
                var column = new StackPanel { Margin = new Thickness(gap, 0, 0, 0), MinWidth = settings.BarWidth, Children = { label, track, value } };
                Grid.SetColumn(column, i);
                list.Children.Add(column);
            }
            _bars.Add(new Bar(item, label, value, fill));
        }
        Movable.SetKey(list, "bars");
        Content = list;
        if (_values is not null) Update(_values);
        // Les barres sont recréées : la carte retrouve l'élément déplaçable et lui rend sa position.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => RaiseEvent(new RoutedEventArgs(Movable.ElementsChangedEvent)));
    }

    /// <summary>Opacité minimale des blocs éteints (lisibles sur tous les fonds, W17).</summary>
    internal const byte DimAlpha = 0x40;

    public void Update(IReadOnlyDictionary<string, SensorReading> values)
    {
        _values = values;
        foreach (var bar in _bars)
        {
            values.TryGetValue(bar.Item.SensorId, out var reading);
            var label = !string.IsNullOrWhiteSpace(bar.Item.Label) ? bar.Item.Label : reading?.Name ?? "?";
            if (bar.Label.Text != label) bar.Label.Text = label;
            var text = reading is null ? "--" : SensorCatalog.Format(reading.Value, reading.Unit);
            if (bar.Value.Text != text) bar.Value.Text = text;
            var max = bar.Item.Max > 0 ? bar.Item.Max : SensorCatalog.DefaultMax(reading?.Unit ?? "%");
            var ratio = reading is null || !double.IsFinite(reading.Value / max) ? 0 : Math.Clamp(reading.Value / max, 0, 1);
            Draw(bar, ratio);
        }
    }

    /// <summary>
    /// Les visuels d'une barre (blocs, remplissage, pinceaux, ombre) sont créés une fois ; chaque relevé ne fait que
    /// changer la largeur, les blocs allumés ou la couleur (avant : tout était reconstruit toutes les 1,5 s).
    /// </summary>
    private void Draw(Bar bar, double ratio)
    {
        var s = _settings;
        var horizontal = Horizontal;
        var length = s.BarHeight; // longueur (sens du remplissage)
        var thickness = s.BarWidth;
        var baseColor = ThemeService.Parse(bar.Item.Color, Color.FromRgb(0x00, 0xE0, 0xFF));
        var color = s.Alert && ratio * 100 >= s.AlertPercent ? ThemeService.Parse(s.AlertColor, Colors.Red) : baseColor;

        var colorChanged = bar.Lit is null || bar.Color != color;
        if (colorChanged)
        {
            bar.Color = color;
            bar.Lit = Frozen(new SolidColorBrush(color));
            bar.Dim = Frozen(new SolidColorBrush(Color.FromArgb(DimAlpha, color.R, color.G, color.B)));
            bar.Gradient = s.Style == "Gradient"
                ? Frozen(new LinearGradientBrush(Color.FromArgb(0x55, color.R, color.G, color.B), color,
                    horizontal ? new Point(0, 0) : new Point(0, 1), horizontal ? new Point(1, 0) : new Point(0, 0)))
                : null;
            if (bar.Glow is not null) bar.Glow.Color = color;
        }

        if (s.Style == "Segments")
        {
            // Blocs alignés depuis le départ (gauche ou bas) ; les blocs éteints restent visibles en atténué.
            // Trop de blocs pour la longueur : on en retire (une largeur négative ferait lever WPF à chaque relevé).
            var n = Math.Max(1, Math.Min(s.Segments, (int)(length / 3)));
            if (bar.Segments is null)
            {
                var gap = Math.Max(2, length / n * 0.22);
                var size = Math.Max(1, (length - gap * (n - 1)) / n);
                bar.Panel = new StackPanel
                {
                    Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
                    VerticalAlignment = horizontal ? VerticalAlignment.Center : VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                bar.Segments = new Border[n];
                for (var k = 0; k < n; k++)
                {
                    bar.Segments[k] = new Border
                    {
                        Width = horizontal ? size : thickness,
                        Height = horizontal ? thickness : size,
                        Margin = horizontal ? new Thickness(k == 0 ? 0 : gap, 0, 0, 0) : new Thickness(0, k == 0 ? 0 : gap, 0, 0),
                        CornerRadius = new CornerRadius(Math.Min(s.CornerRadius, Math.Min(size, thickness) / 2)),
                        Background = bar.Dim
                    };
                    bar.Panel.Children.Add(bar.Segments[k]);
                }
                bar.Fill.Children.Add(bar.Panel);
                bar.LitCount = 0;
                colorChanged = true; // fonds à poser sur les blocs neufs
            }

            var lit = (int)Math.Round(ratio * n);
            if (colorChanged || lit != bar.LitCount)
            {
                for (var k = 0; k < n; k++)
                {
                    // Vertical : les blocs sont empilés du haut vers le bas, donc le bloc k vaut l'indice n-1-k depuis le bas.
                    var index = horizontal ? k : n - 1 - k;
                    var wanted = index < lit ? bar.Lit! : bar.Dim!;
                    if (!ReferenceEquals(bar.Segments[k].Background, wanted)) bar.Segments[k].Background = wanted;
                }
                bar.LitCount = lit;
            }
            SetGlow(bar, bar.Panel!, s.Glow && lit > 0, 12, 0.6);
            return;
        }

        if (bar.Solid is null)
        {
            bar.Solid = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = horizontal ? VerticalAlignment.Stretch : VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(s.CornerRadius)
            };
            if (!horizontal) bar.Solid.HorizontalAlignment = HorizontalAlignment.Stretch;
            bar.Fill.Children.Add(bar.Solid);
            colorChanged = true;
        }
        if (horizontal) bar.Solid.Width = length * ratio; else bar.Solid.Height = length * ratio;
        if (colorChanged) bar.Solid.Background = (Brush?)bar.Gradient ?? bar.Lit;
        SetGlow(bar, bar.Fill, s.Glow && ratio > 0, 14, 0.75);
    }

    /// <summary>Ombre lumineuse : un seul effet par barre, simplement posé ou retiré.</summary>
    private static void SetGlow(Bar bar, UIElement target, bool on, double blur, double opacity)
    {
        if (!on)
        {
            if (target.Effect is not null) target.Effect = null;
            return;
        }
        bar.Glow ??= new DropShadowEffect { Color = bar.Color, BlurRadius = blur, ShadowDepth = 0, Opacity = opacity };
        if (!ReferenceEquals(target.Effect, bar.Glow)) target.Effect = bar.Glow;
    }

    private static T Frozen<T>(T brush) where T : Brush
    {
        brush.Freeze();
        return brush;
    }
}
