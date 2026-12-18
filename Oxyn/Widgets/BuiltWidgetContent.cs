using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Oxyn.Controls;
using Oxyn.Services;
using Oxyn.Services.Styling;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Calque d'éléments d'un module (disposition ModuleDesign) : anneaux, barres, courbes animées, chiffres… posés dans
/// la carte. Disposition « Classique » : calque transparent par-dessus le contenu d'origine ; autres dispositions :
/// surface de taille fixe qui remplace le contenu. Chaque élément est déplaçable (clé « block:Id ») dans l'aperçu.
/// </summary>
public sealed class BuiltWidgetContent : UserControl
{
    private interface IBlockView
    {
        FrameworkElement Root { get; }
        void Update(SensorReading? reading);
    }

    private readonly List<(BuilderBlock Block, IBlockView View)> _views = new();

    private IReadOnlyDictionary<string, SensorReading>? _values;

    /// <summary>Reconstruit les éléments à partir de la disposition.</summary>
    public void Apply(ModuleDesign module)
    {
        _views.Clear();
        var surface = new Canvas();
        if (!module.IsClassic)
        {
            surface.Width = Math.Max(60, module.Width);
            surface.Height = Math.Max(40, module.Height);
        }
        foreach (var block in module.Blocks ?? new List<BuilderBlock>())
        {
            var view = Create(block);
            var root = view.Root;
            root.Width = Math.Max(10, block.Width);
            root.Height = Math.Max(10, block.Height);
            Canvas.SetLeft(root, block.X);
            Canvas.SetTop(root, block.Y);
            Movable.SetKey(root, $"block:{block.Id}");
            surface.Children.Add(root);
            _views.Add((block, view));
        }
        if (!module.IsClassic && (module.Blocks?.Count ?? 0) == 0)
        {
            var empty = WidgetUi.Text("label", 12, sub: true);
            empty.Text = "Ajoute des éléments dans la personnalisation du module.";
            empty.TextWrapping = TextWrapping.Wrap;
            empty.Width = surface.Width - 24;
            Canvas.SetLeft(empty, 12);
            Canvas.SetTop(empty, 12);
            surface.Children.Add(empty);
        }
        Content = surface;
        if (_values is not null) Update(_values);
        // La carte recherche ses éléments déplaçables après la mise en page (voir ModuleCard.ApplyDesign).
    }

    /// <summary>Nouvelles mesures (catalogue complet des capteurs, réseau et disques compris).</summary>
    public void Update(IReadOnlyDictionary<string, SensorReading> values)
    {
        _values = values;
        foreach (var (block, view) in _views)
        {
            var readings = block.AllSources().Select(id => values.TryGetValue(id, out var r) ? r : null).OfType<SensorReading>().ToList();
            view.Update(Combine(block, readings));
            if (view is IMultiView multi) multi.UpdateEach(block.Combine == "Each" && readings.Count > 1 ? readings : null);
        }
    }

    /// <summary>Plusieurs données : une seule valeur (moyenne, maximum, minimum, somme) dans l'unité de la première.</summary>
    private static SensorReading? Combine(BuilderBlock b, IReadOnlyList<SensorReading> readings)
    {
        if (readings.Count <= 1) return readings.FirstOrDefault();
        var values = readings.Select(r => r.Value).ToList();
        var value = b.Combine switch
        {
            "Max" => values.Max(),
            "Min" => values.Min(),
            "Sum" => values.Sum(),
            _ => values.Average()
        };
        var how = b.Combine switch { "Max" => "maximum", "Min" => "minimum", "Sum" => "total", _ => "moyenne" };
        return readings[0] with { Value = value, Name = $"{readings[0].Name} ({how})" };
    }

    /// <summary>Vue qui sait afficher chaque donnée séparément (« 32 / 33 °C »).</summary>
    private interface IMultiView
    {
        void UpdateEach(IReadOnlyList<SensorReading>? each);
    }

    private static string EachText(IReadOnlyList<SensorReading> each)
    {
        var unit = each[0].Unit;
        var numbers = each.Select(r => SensorCatalog.Format(r.Value, r.Unit).Replace(r.Unit, "").Replace("°C", "").Trim());
        return $"{string.Join(" / ", numbers)} {unit}".Trim();
    }

    private IBlockView Create(BuilderBlock b) => b.Type switch
    {
        "Ring" => new RingView(b),
        "Bar" => new BarView(b),
        "Graph" => new GraphView(b),
        "Big" => new BigView(b),
        "Header" => new HeaderView(b),
        "Text" => new TextView(b),
        _ => new ValueView(b)
    };

    // ---------- Aides ----------

    private static string LabelOf(BuilderBlock b, SensorReading? r)
    {
        var label = !string.IsNullOrWhiteSpace(b.Label) ? b.Label! : r?.Name ?? "—";
        return b.Uppercase ? label.ToUpper(WidgetUi.Fr) : label;
    }

    private static double MaxOf(BuilderBlock b, SensorReading? r)
        => b.Max > 0 ? b.Max : r is null ? 100 : SensorCatalog.DefaultMax(r.Unit);

    private static string NumberOf(SensorReading r)
        => SensorCatalog.Format(r.Value, r.Unit).Replace(r.Unit, "").Replace("°C", "").Trim();

    private static string UnitOf(SensorReading r) => r.Unit;

    private static Brush? OwnBrush(BuilderBlock b)
        => string.IsNullOrWhiteSpace(b.Color) ? null : WidgetUi.Brush(b.Color!, Colors.White);

    private static void Accent(Shape shape, BuilderBlock b, DependencyProperty property)
    {
        if (OwnBrush(b) is { } own) shape.SetValue(property, own);
        else shape.SetResourceReference(property, "AccentBrush");
    }

    // ---------- Blocs ----------

    private sealed class RingView : IBlockView
    {
        private readonly BuilderBlock _b;
        private readonly RadialGauge _gauge = new();
        private readonly TextBlock _value, _unit, _label;
        public FrameworkElement Root { get; }

        public RingView(BuilderBlock b)
        {
            _b = b;
            _gauge.SweepAngle = b.Sweep is 180 or 360 ? b.Sweep : 270;
            _gauge.Thickness = Math.Max(2, Math.Min(b.Width, b.Height) / 14 * Math.Clamp(b.Thickness, 0.3, 4));
            if (!string.IsNullOrEmpty(b.Ticks))
            {
                _gauge.ShowTicks = true;
                _gauge.TicksEnabled = true;
                _gauge.TickDesign = b.Ticks;
            }
            if (!string.IsNullOrEmpty(b.Design)) _gauge.Design = b.Design;
            else if (b.Segmented) _gauge.Design = "Segments";
            if (OwnBrush(b) is SolidColorBrush own) { _gauge.StartColor = own.Color; _gauge.EndColor = own.Color; }
            _value = WidgetUi.Text("value", b.FontSize * 1.8, number: true, weight: FontWeights.SemiBold);
            _unit = WidgetUi.Text("unit", b.FontSize * 0.8, sub: true, number: true);
            _label = WidgetUi.Text("label", b.FontSize * 0.75, sub: true, weight: FontWeights.SemiBold);
            var number = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            number.Children.Add(_value);
            _unit.VerticalAlignment = VerticalAlignment.Bottom;
            _unit.Margin = new Thickness(1, 0, 0, 4);
            number.Children.Add(_unit);
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            center.Children.Add(number);
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(_label);
            var grid = new Grid();
            grid.Children.Add(_gauge);
            grid.Children.Add(center);
            Root = grid;
        }

        public void Update(SensorReading? r)
        {
            _label.Text = LabelOf(_b, r);
            _label.Visibility = _b.ShowLabel ? Visibility.Visible : Visibility.Collapsed;
            if (r is null) { _value.Text = "—"; _unit.Text = ""; return; }
            _gauge.Maximum = MaxOf(_b, r);
            _gauge.Value = Math.Clamp(r.Value, 0, _gauge.Maximum);
            _value.Text = NumberOf(r);
            _unit.Text = UnitOf(r);
        }
    }

    /// <summary>
    /// Barre : une vraie <see cref="LinearGauge"/> (style, épaisseur, dégradé, halo, animation et maximum suivent la cascade comme toute
    /// jauge) sous un libellé et une valeur. Les réglages propres du bloc (couleur, dessin, épaisseur, segments) priment sur la cascade.
    /// </summary>
    private sealed class BarView : IBlockView
    {
        private readonly BuilderBlock _b;
        private readonly TextBlock _label, _value;
        private readonly LinearGauge _gauge = new() { Height = 8, VerticalAlignment = VerticalAlignment.Bottom };
        public FrameworkElement Root { get; }

        public BarView(BuilderBlock b)
        {
            _b = b;
            _label = WidgetUi.Text("label", b.FontSize * 0.9, sub: true, weight: FontWeights.SemiBold);
            _value = WidgetUi.Text("value", b.FontSize, number: true, weight: FontWeights.SemiBold);
            var head = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(_value, Dock.Right);
            head.Children.Add(_value);
            head.Children.Add(_label);

            if (!string.IsNullOrEmpty(b.Design)) _gauge.Design = b.Design;
            else if (b.Segmented) _gauge.Segmented = true;
            if (Math.Abs(b.Thickness - 1) > 1e-9) _gauge.ThicknessScale = Math.Clamp(b.Thickness, 0.3, 3);
            if (OwnBrush(b) is SolidColorBrush own) { _gauge.StartColor = own.Color; _gauge.EndColor = own.Color; }

            var grid = new Grid();
            grid.Children.Add(head);
            grid.Children.Add(_gauge);
            Root = grid;
        }

        public void Update(SensorReading? r)
        {
            _label.Text = LabelOf(_b, r);
            _label.Visibility = _b.ShowLabel ? Visibility.Visible : Visibility.Hidden;
            _value.Text = r is null ? "—" : SensorCatalog.Format(r.Value, r.Unit);
            _gauge.Maximum = r is null ? MaxOf(_b, null) : MaxOf(_b, r);
            _gauge.Value = r is null ? 0 : Math.Clamp(r.Value, 0, _gauge.Maximum);
        }
    }

    /// <summary>Horloge (secondes) des courbes de blocs, propre au fil d'interface qui l'a posée ; remplaçable pour les tests.</summary>
    [ThreadStatic] public static Func<double>? ClockOverride;

    private sealed class GraphView : IBlockView
    {
        /// <summary>Période affichée en secondes (5 s à 2 min) : l'abscisse d'une mesure suit son heure, pas son rang.</summary>
        private double Period => Math.Clamp(_b.HistorySeconds, StyleCatalog.GraphSecondsMin, StyleCatalog.GraphSecondsMax);
        private readonly TranslateTransform _scroll = new();
        private readonly Canvas _moving = new();
        private readonly CurveScroll _motion = new();
        private CurveScroll.Frame _frame;
        private CurveTracker? _tracker;
        private double _dotY = double.NaN;
        private System.Windows.Threading.DispatcherTimer? _timer;
        private readonly BuilderBlock _b;
        private readonly List<double> _history = new();
        private readonly List<double> _times = new();
        private readonly TextBlock _label, _value, _scale;
        private readonly System.Windows.Shapes.Path _line = new()
        {
            StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        private readonly System.Windows.Shapes.Path _area = new();
        private readonly Ellipse _dot = new() { Width = 7, Height = 7 };
        private readonly Canvas _plot = new() { ClipToBounds = true };
        private bool _subscribed;
        public FrameworkElement Root { get; }

        private static double Now => ClockOverride?.Invoke() ?? System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

        public GraphView(BuilderBlock b)
        {
            _b = b;
            _label = WidgetUi.Text("label", b.FontSize * 0.9, sub: true, weight: FontWeights.SemiBold);
            _value = WidgetUi.Text("value", b.FontSize, number: true, weight: FontWeights.SemiBold);
            _scale = WidgetUi.Text("scale", b.FontSize * 0.75, sub: true, number: true);
            _line.StrokeThickness = 2 * Math.Clamp(b.Thickness, 0.3, 3);
            Accent(_line, b, Shape.StrokeProperty);
            Accent(_dot, b, Shape.FillProperty);
            // Ligne et surface glissent ensemble vers la gauche (courbe animée) ; le point reste au bord droit, posé sur le trait.
            var moving = _moving;
            moving.RenderTransform = _scroll;
            moving.Children.Add(_area);
            moving.Children.Add(_line);
            _plot.Children.Add(moving);
            _plot.Children.Add(_dot);
            _area.Visibility = b.Fill ? Visibility.Visible : Visibility.Collapsed;
            var head = new DockPanel();
            DockPanel.SetDock(_value, Dock.Right);
            head.Children.Add(_value);
            head.Children.Add(_label);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(head);
            Grid.SetRow(_plot, 1);
            _plot.Margin = new Thickness(0, 4, 4, 4);
            grid.Children.Add(_plot);
            _scale.VerticalAlignment = VerticalAlignment.Top;
            _scale.Margin = new Thickness(0, 4, 0, 0);
            Grid.SetRow(_scale, 1);
            grid.Children.Add(_scale);
            Root = grid;
            _plot.SizeChanged += (_, _) => Redraw();
            // Abonnement à la session le temps que le bloc est dans l'arbre visuel (pas de fuite au déchargement).
            Root.Loaded += (_, _) =>
            {
                if (!_subscribed) { SessionActivity.PausedChanged += OnSessionPaused; _subscribed = true; }
                Sync();
            };
            Root.Unloaded += (_, _) =>
            {
                if (_subscribed) { SessionActivity.PausedChanged -= OnSessionPaused; _subscribed = false; }
                StopScroll();
            };
            Root.IsVisibleChanged += (_, _) => Sync();
        }

        private void OnSessionPaused(bool paused)
        {
            if (Root.Dispatcher.HasShutdownStarted) { SessionActivity.PausedChanged -= OnSessionPaused; _subscribed = false; return; }
            if (Root.Dispatcher.CheckAccess()) Sync();
            else Root.Dispatcher.BeginInvoke(Sync);
        }

        /// <summary>Glissement en pixels à cet instant : toute l'avance quand le rendu est statique (la dernière mesure est au bord droit).</summary>
        private double AdvancePixels()
        {
            var w = _plot.ActualWidth;
            return w > 0 ? _frame.Advance(Now, CanScroll()) * w / Period : 0;
        }

        /// <summary>Pose la courbe et le point au bord droit : à chaque image du glissement, à chaque mesure et à chaque changement d'état.</summary>
        private void ApplyScroll()
        {
            var advance = AdvancePixels();
            _scroll.X = -advance;
            var w = _plot.ActualWidth;
            var y = _tracker?.YAt(w - 3.5 + advance) ?? _dotY;
            if (double.IsNaN(y) || w <= 0) { _dot.Visibility = Visibility.Hidden; return; }
            _dot.Visibility = Visibility.Visible;
            Canvas.SetLeft(_dot, w - 7);
            Canvas.SetTop(_dot, y - 3.5);
        }

        /// <summary>Applique l'état et lance ou arrête le minuteur (environ 30 images par seconde) : rien ne tourne si les animations sont coupées,
        /// le bloc masqué, la session verrouillée, ou une fois la dernière mesure arrivée au bord.</summary>
        private void Sync()
        {
            ApplyScroll();
            if (!CanScroll() || !(_motion.Interval > 0) || _frame.IsSettled(Now, true)) { StopTimer(); return; }
            _timer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(1000.0 / CurveElement.FrameRate)
            };
            if (_timer.IsEnabled) return;
            _timer.Tick -= OnTick;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            ApplyScroll();
            if (_frame.IsSettled(Now, true)) StopTimer();
        }

        private void StopTimer()
        {
            if (_timer is null) return;
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }

        private void StopScroll()
        {
            StopTimer();
            ApplyScroll();
        }

        /// <summary>Animations du thème actives (élément, module ou thème : ressource AnimationScale), bloc affiché, session ouverte.</summary>
        private bool CanScroll()
            => Root.IsLoaded && Root.IsVisible && !SessionActivity.IsPaused
               && !(_plot.TryFindResource("AnimationScale") is double s && s <= 0);

        public void Update(SensorReading? r)
        {
            _label.Text = LabelOf(_b, r);
            _label.Visibility = _b.ShowLabel ? Visibility.Visible : Visibility.Collapsed;
            if (r is null) { _value.Text = "—"; return; }
            _value.Text = SensorCatalog.Format(r.Value, r.Unit);
            var stamp = Now;
            _history.Add(r.Value);
            _times.Add(stamp);
            // Le rythme des mesures est mesuré ; la dernière mesure est posée à droite du bord (de « l'avance »), d'où elle glisse vers la
            // gauche à vitesse constante (largeur / période pixels par seconde) : le bord droit est toujours couvert et l'arrivée d'une
            // mesure ne déplace aucun point déjà affiché.
            var spacing = _times.Count > 1 ? _times[^1] - _times[^2] : 0;
            _motion.Note(stamp, spacing, interval => interval, CanScroll());
            _frame = _motion.Current;
            // Une mesure plus ancienne que la période + l'avance reste à gauche, hors du cadre : le glissement n'y laisse aucun vide.
            var keep = Period + _frame.Lead;
            while (_history.Count > 2 && _times[1] <= stamp - keep)
            {
                _history.RemoveAt(0);
                _times.RemoveAt(0);
            }
            Redraw();
            Sync();
        }

        private CurveSmoothing Smoothing
            => CurveGeometry.Parse(_b.Smoothing ?? _plot.TryFindResource("GraphSmoothing"));

        /// <summary>Couleur de la courbe : celle du bloc, sinon le début du dégradé d'accent du thème.</summary>
        private Color LineColor()
        {
            var brush = OwnBrush(_b) ?? _plot.TryFindResource("AccentBrush") as Brush;
            return brush switch
            {
                SolidColorBrush solid => solid.Color,
                GradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[0].Color,
                _ => Colors.White
            };
        }

        private void Redraw()
        {
            double w = _plot.ActualWidth, h = _plot.ActualHeight;
            if (w <= 0 || h <= 0 || _history.Count == 0) return;
            var newest = _times[^1];
            var shown = _history.Where((_, i) => _times[i] >= newest - Period).DefaultIfEmpty(0);
            var max = _b.Max > 0 ? _b.Max : Math.Max(1, shown.Max() * 1.15);
            _scale.Text = max >= 10 ? Math.Round(max).ToString(WidgetUi.Fr) : max.ToString("0.#", WidgetUi.Fr);
            var lead = _frame.Lead;
            var points = new Point[_history.Count];
            for (var i = 0; i < points.Length; i++)
                points[i] = new Point(w + (lead - (newest - _times[i])) / Period * w, h - Math.Clamp(_history[i] / max, 0, 1) * (h - 4) - 2);
            if (points.Length < 2)
            {
                _line.Data = null;
                _area.Data = null;
                _tracker = null;
                _dotY = points[^1].Y;
                ApplyScroll();
                return;
            }
            var smoothing = Smoothing;
            _tracker = new CurveTracker(points, smoothing);
            // Historique encore incomplet : la courbe apparaît en fondu au lieu d'une coupe verticale (le dégradé glisse avec elle).
            if (points[0].X > 0.5)
            {
                var mask = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(255, 0, 0, 0),
                    new Point(points[0].X, 0), new Point(points[0].X + Math.Clamp(w * 0.12, 12, 48), 0)) { MappingMode = BrushMappingMode.Absolute };
                mask.Freeze();
                _moving.OpacityMask = mask;
            }
            else _moving.OpacityMask = null;
            _line.Data = CurveGeometry.Line(points, smoothing);
            _area.Visibility = _b.Fill ? Visibility.Visible : Visibility.Collapsed;
            if (_b.Fill)
            {
                _area.Fill = CurveGeometry.FillBrush(LineColor(), _b.FillOpacity);
                _area.Data = CurveGeometry.Area(points, smoothing, h);
            }
        }
    }

    private sealed class ValueView : IBlockView, IMultiView
    {
        public void UpdateEach(IReadOnlyList<SensorReading>? each)
        {
            if (each is not null) _value.Text = EachText(each);
        }

        private readonly BuilderBlock _b;
        private readonly TextBlock _label, _value;
        public FrameworkElement Root { get; }

        public ValueView(BuilderBlock b)
        {
            _b = b;
            _label = WidgetUi.Text("label", b.FontSize * 0.85, sub: true, weight: b.Uppercase ? FontWeights.SemiBold : FontWeights.Normal);
            _value = WidgetUi.Text("value", b.FontSize, number: true, weight: FontWeights.SemiBold);
            if (OwnBrush(b) is { } own) _value.Foreground = own;
            _label.VerticalAlignment = _value.VerticalAlignment = VerticalAlignment.Center;
            var dock = new DockPanel();
            DockPanel.SetDock(_value, Dock.Right);
            dock.Children.Add(_value);
            dock.Children.Add(_label);
            Root = dock;
        }

        public void Update(SensorReading? r)
        {
            _label.Text = LabelOf(_b, r);
            _value.Text = r is null ? "—" : SensorCatalog.Format(r.Value, r.Unit);
        }
    }

    private sealed class BigView : IBlockView, IMultiView
    {
        public void UpdateEach(IReadOnlyList<SensorReading>? each)
        {
            if (each is null) return;
            _value.Text = string.Join(" / ", each.Select(NumberOf));
            _unit.Text = UnitOf(each[0]);
        }

        private readonly BuilderBlock _b;
        private readonly TextBlock _value, _unit, _label;
        public FrameworkElement Root { get; }

        public BigView(BuilderBlock b)
        {
            _b = b;
            _value = WidgetUi.Text("value", b.FontSize * 2, number: true, weight: FontWeights.SemiBold);
            _unit = WidgetUi.Text("unit", b.FontSize * 0.8, sub: true, number: true);
            _label = WidgetUi.Text("label", b.FontSize * 0.75, sub: true, weight: FontWeights.SemiBold);
            if (OwnBrush(b) is { } own) _value.Foreground = own;
            var number = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            number.Children.Add(_value);
            _unit.VerticalAlignment = VerticalAlignment.Bottom;
            _unit.Margin = new Thickness(2, 0, 0, 5);
            number.Children.Add(_unit);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(number);
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(_label);
            Root = stack;
        }

        public void Update(SensorReading? r)
        {
            _label.Text = LabelOf(_b, r);
            _label.Visibility = _b.ShowLabel ? Visibility.Visible : Visibility.Collapsed;
            if (r is null) { _value.Text = "—"; _unit.Text = ""; return; }
            _value.Text = NumberOf(r);
            _unit.Text = UnitOf(r);
        }
    }

    private sealed class HeaderView : IBlockView
    {
        public FrameworkElement Root { get; }
        public HeaderView(BuilderBlock b)
        {
            var dock = new DockPanel { LastChildFill = true };
            if (b.Glyph is null)
            {
                var dot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                Accent(dot, b, Shape.FillProperty);
                dock.Children.Add(dot);
            }
            else if (b.Glyph.Length > 0)
            {
                var icon = WidgetUi.Text("icon", b.FontSize * 1.2);
                icon.FontFamily = new FontFamily(ShortcutIcons.SymbolFont);
                icon.Text = b.Glyph;
                icon.Margin = new Thickness(0, 0, 8, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                dock.Children.Add(icon);
            }
            var title = WidgetUi.Text("title", b.FontSize * 1.15, weight: FontWeights.SemiBold);
            title.Text = string.IsNullOrWhiteSpace(b.Label) ? "Titre" : b.Label;
            if (b.Uppercase) title.Text = title.Text.ToUpper(WidgetUi.Fr);
            title.VerticalAlignment = VerticalAlignment.Center;
            if (!string.IsNullOrWhiteSpace(b.Text))
            {
                var sub = WidgetUi.Text("subtitle", b.FontSize * 0.8, sub: true);
                sub.Text = b.Text;
                if (b.Uppercase) sub.Text = sub.Text.ToUpper(WidgetUi.Fr);
                sub.VerticalAlignment = VerticalAlignment.Center;
                sub.Margin = new Thickness(10, 0, 0, 0);
                DockPanel.SetDock(sub, Dock.Right);
                dock.Children.Add(sub);
            }
            dock.Children.Add(title);
            Root = dock;
        }

        public void Update(SensorReading? r) { }
    }

    private sealed class TextView : IBlockView
    {
        private readonly BuilderBlock _b;
        private readonly TextBlock _text;
        public FrameworkElement Root { get; }

        public TextView(BuilderBlock b)
        {
            _b = b;
            _text = WidgetUi.Text("text", b.FontSize * 0.9, sub: true);
            _text.TextWrapping = TextWrapping.Wrap;
            if (OwnBrush(b) is { } own) _text.Foreground = own;
            Root = _text;
            Update(null);
        }

        public void Update(SensorReading? r)
        {
            var value = r is null ? "—" : SensorCatalog.Format(r.Value, r.Unit);
            _text.Text = (_b.Text ?? "").Replace("{valeur}", value);
            if (_b.Uppercase) _text.Text = _text.Text.ToUpper(WidgetUi.Fr);
        }
    }
}
