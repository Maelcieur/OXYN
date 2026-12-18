using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Qualité de l'air : indice européen ou américain dans un anneau, une barre ou en chiffre, niveau en clair, polluants au choix (PM2.5, PM10, NO₂, O₃,
/// SO₂, CO, pollen, UV) et, en option, une petite courbe de l'évolution de l'indice (heures récentes et à venir). Les couleurs des six niveaux se
/// règlent ; l'anneau s'anime (voir <see cref="AirIndicator"/>). Le pollen n'existe qu'en Europe : « non disponible » ailleurs.
/// Couleurs et polices passent par la cascade de styles (clés « title », « aqi », « level », « scale », « pollutant », « curve », « badge »).
/// </summary>
public sealed class AirQualityWidgetContent : UserControl, ITickingWidget
{
    private readonly TextBlock _place, _aqi, _level, _scale, _message, _badge, _curveStart, _curveNow, _curveEnd;
    private readonly AirIndicator _ring = new() { Width = 78, Height = 78 };
    private readonly AirIndicator _bar = new() { Height = 16, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
    private readonly AirCurve _curve = new() { Height = 44, Margin = new Thickness(0, 10, 0, 0) };
    private readonly UniformGrid _grid = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly FrameworkElement _body, _gauge, _curveBox;
    private AirOptions _options;
    private AirQualitySnapshot? _shown;
    private bool _offline;
    private string? _error;

    public AirQualityWidgetContent() : this(new ExtraWidgetSettings()) { }

    public AirQualityWidgetContent(ExtraWidgetSettings settings)
    {
        _options = AirOptions.From(settings);
        Width = 270;
        _place = WidgetUi.Caption("QUALITÉ DE L'AIR", "title");
        Movable.SetKey(_place, "title");
        _aqi = WidgetUi.Text("aqi", 28, number: true);
        _aqi.HorizontalAlignment = HorizontalAlignment.Center;
        _aqi.VerticalAlignment = VerticalAlignment.Center;
        _level = WidgetUi.Text("level", 16, weight: FontWeights.SemiBold);
        Movable.SetKey(_level, "level");
        _scale = WidgetUi.Text("scale", 11, sub: true);
        Movable.SetKey(_scale, "scale");
        _message = WidgetUi.Text("message", 12, sub: true);
        _message.TextWrapping = TextWrapping.Wrap;
        _message.Margin = new Thickness(0, 8, 0, 0);
        Movable.SetKey(_ring, "indicator");
        Movable.SetKey(_grid, "pollutants");

        _gauge = new Grid { Children = { _ring, _aqi } };
        var now = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_gauge, Dock.Left);
        now.Children.Add(_gauge);
        now.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _level, _scale } });

        _curveStart = CurveLabel(HorizontalAlignment.Left);
        _curveNow = CurveLabel(HorizontalAlignment.Center);
        _curveEnd = CurveLabel(HorizontalAlignment.Right);
        _curveNow.Text = "maintenant";
        _curveBox = new StackPanel { Children = { _curve, new Grid { Children = { _curveStart, _curveNow, _curveEnd } } } };
        Movable.SetKey(_curveBox, "curve");

        _badge = WidgetUi.Text("badge", 10.5, sub: true);
        _badge.Margin = new Thickness(0, 8, 0, 0);
        _badge.Visibility = Visibility.Collapsed;
        _body = new StackPanel { Children = { now, _bar, _grid, _curveBox, _badge } };
        Content = new StackPanel { Children = { _place, _body, _message } };
        Apply(settings);
        Update(null, "Recherche de la qualité de l'air…");
    }

    private static TextBlock CurveLabel(HorizontalAlignment alignment)
    {
        var t = WidgetUi.Text("curve", 9, sub: true);
        t.HorizontalAlignment = alignment;
        t.Margin = new Thickness(0, 2, 0, 0);
        return t;
    }

    /// <summary>Indicateur en anneau (pour les tests).</summary>
    public AirIndicator Ring => _ring;

    /// <summary>Indicateur en barre (pour les tests).</summary>
    public AirIndicator Bar => _bar;

    /// <summary>Petite courbe (pour les tests).</summary>
    public AirCurve Curve => _curve;

    /// <summary>Reprend les réglages (indice, forme, polluants, courbe, couleurs, animation) et redessine avec la dernière lecture.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        _options = AirOptions.From(settings);
        _ring.Animated = _bar.Animated = _options.Animate;
        Render(DateTime.Now);
    }

    /// <summary>Le temps passe : « mis à jour il y a X min » se tient à jour sans nouvelle lecture.</summary>
    public void Tick(DateTime now) => DataFreshness.Show(_badge, _shown?.Time, _offline, now);

    public void Update(AirQualitySnapshot? air, string? error)
    {
        _shown = air;
        _error = error;
        _offline = air is not null && error is not null;
        Render(DateTime.Now);
    }

    private void Render(DateTime now)
    {
        var air = _shown;
        DataFreshness.Show(_badge, air?.Time, _offline, now);
        _message.Text = air is null ? _error ?? "Qualité de l'air indisponible pour cette ville." : "";
        _message.Visibility = air is null ? Visibility.Visible : Visibility.Collapsed;
        _body.Visibility = air is null ? Visibility.Collapsed : Visibility.Visible;
        if (air is null) return;
        var o = _options;

        _place.Text = string.IsNullOrEmpty(air.Place) ? "QUALITÉ DE L'AIR" : "AIR · " + air.Place.ToUpper(WidgetUi.Fr);
        _scale.Text = AirScales.Caption(o.Scale);
        var index = AirFormat.IndexOf(air, o.Scale);
        if (index is not { } value)
        {
            // Indice absent de la réponse (l'autre échelle n'a pas été calculée) : le module le dit au lieu d'inventer un chiffre.
            _aqi.Text = "--";
            _level.Text = "Indice indisponible";
            ShowShape(o, Colors.Gray, 1, 0);
        }
        else
        {
            var level = AirLevels.Resolve(o.Scale, value, o.Colors);
            var color = ThemeService.Parse(level.Color, Colors.Gray);
            _aqi.Text = value.ToString(WidgetUi.Fr);
            _level.Text = level.Label;
            ShowShape(o, color, level.Level, AirLevels.BarPosition(o.Scale, value));
        }
        BuildItems(air, o);
        BuildCurve(air, o, index is { } v ? ThemeService.Parse(AirLevels.Resolve(o.Scale, v, o.Colors).Color, Colors.Gray) : Colors.Gray);
    }

    private void ShowShape(AirOptions o, Color color, int level, double position)
    {
        var shape = AirShapes.Normalize(o.Shape);
        var colors = Enumerable.Range(1, AirLevels.Count).Select(i => ThemeService.Parse(AirLevels.Color(o.Scale, i, o.Colors), Colors.Gray)).ToList();
        _gauge.Visibility = shape == AirShapes.Ring ? Visibility.Visible : Visibility.Collapsed;
        _bar.Visibility = shape == AirShapes.Bar ? Visibility.Visible : Visibility.Collapsed;
        _ring.Show(false, colors, level, position);
        _bar.Show(true, colors, level, position);
        // Chiffre seul : il prend la couleur du niveau ; sinon, celle du thème (cascade de styles).
        if (shape == AirShapes.Number)
        {
            _gauge.Visibility = Visibility.Visible;
            _ring.Visibility = Visibility.Collapsed;
            _aqi.FontSize = 40;
            _aqi.Foreground = new SolidColorBrush(color);
        }
        else
        {
            _ring.Visibility = Visibility.Visible;
            _aqi.FontSize = 28;
            _aqi.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        }
    }

    private void BuildItems(AirQualitySnapshot air, AirOptions o)
    {
        var items = AirFormat.Items(air, o);
        _grid.Children.Clear();
        _grid.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _grid.Columns = Math.Max(1, Math.Min(items.Count, 4));
        foreach (var item in items)
        {
            var name = WidgetUi.Text("pollutant", 10.5, sub: true, weight: FontWeights.SemiBold);
            name.Text = item.Name;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var value = WidgetUi.Text("pollutant", 14, number: true);
            value.Text = item.Value;
            value.HorizontalAlignment = HorizontalAlignment.Center;
            var unit = WidgetUi.Text("pollutant", 9, sub: true);
            unit.Text = item.Unit;
            unit.TextAlignment = TextAlignment.Center;
            unit.TextWrapping = TextWrapping.Wrap;
            unit.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 6), Children = { name, value, unit } };
            if (item.Detail is not null) cell.ToolTip = item.Detail;
            _grid.Children.Add(cell);
        }
    }

    private void BuildCurve(AirQualitySnapshot air, AirOptions o, Color color)
    {
        var points = o.Curve ? AirFormat.Curve(air, o.Scale, o.CurveHours) : Array.Empty<AirPoint>();
        _curveBox.Visibility = points.Count < 2 ? Visibility.Collapsed : Visibility.Visible;
        if (points.Count < 2) return;
        _curve.Show(points, AirFormat.NowPosition(air, points), color);
        var hours = Math.Clamp(o.CurveHours, AirFormat.MinCurveHours, AirFormat.MaxCurveHours);
        _curveStart.Text = $"-{hours} h";
        _curveEnd.Text = $"+{hours} h";
    }
}
