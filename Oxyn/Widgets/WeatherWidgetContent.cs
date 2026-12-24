using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Oxyn.Controls;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Module Météo : icône animée, température, état du ciel, informations au choix (ressenti, humidité, vent et sa direction, pluie, UV, pression),
/// heure par heure facultatif, puis 1 à 7 jours de prévision. Unités, jours et informations viennent de <see cref="ExtraWidgetSettings"/> ;
/// couleurs et polices passent par la cascade de styles (clés « title », « temp », « desc », « details », « day », « range », « rain »,
/// « hour », « hourTemp », « updated »). Un clic actualise (voir WidgetManager.RunClickAction) ; l'heure de mise à jour passe à l'orange
/// quand les données sont anciennes ou la source injoignable.
/// </summary>
public sealed class WeatherWidgetContent : UserControl, ITickingWidget
{
    private static readonly Brush Warning = WidgetUi.Brush("#FFFFB454", Color.FromRgb(0xFF, 0xB4, 0x54));

    private readonly TextBlock _place, _temp, _desc, _details, _message, _updated;
    private readonly WeatherIcon _icon = new() { Width = 64, Height = 64 };
    private readonly UniformGrid _hours = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly UniformGrid _forecast = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly FrameworkElement _body;
    private WeatherOptions _options;
    private WeatherSnapshot? _shown;
    private string? _error;
    private bool _refreshing;

    public WeatherWidgetContent() : this(new ExtraWidgetSettings()) { }

    public WeatherWidgetContent(ExtraWidgetSettings settings)
    {
        _options = WeatherOptions.From(settings);
        Width = BaseWidth(_options.Days);
        Background = Brushes.Transparent; // le clic (actualiser) est capté sur toute la surface
        ToolTip = "Clic : actualiser la météo";

        _place = WidgetUi.Caption("MÉTÉO", "title");
        Movable.SetKey(_place, "title");
        _temp = WidgetUi.Text("temp", 42, number: true);
        _temp.Margin = new Thickness(8, 0, 10, 0);
        _temp.VerticalAlignment = VerticalAlignment.Center;
        Movable.SetKey(_temp, "temp");
        Movable.SetKey(_icon, "icon");
        _desc = WidgetUi.Text("desc", 13, weight: FontWeights.SemiBold);
        Movable.SetKey(_desc, "desc");
        _details = WidgetUi.Text("details", 11, sub: true);
        _details.TextWrapping = TextWrapping.Wrap;
        Movable.SetKey(_details, "info");
        _message = WidgetUi.Text("message", 12, sub: true);
        _message.TextWrapping = TextWrapping.Wrap;
        _message.Margin = new Thickness(0, 8, 0, 0);
        _updated = WidgetUi.Text("updated", 10.5, sub: true);
        _updated.Margin = new Thickness(0, 8, 0, 0);
        _updated.Visibility = Visibility.Collapsed;
        Movable.SetKey(_updated, "updated");
        Movable.SetKey(_hours, "hours");
        Movable.SetKey(_forecast, "forecast");

        var now = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(_icon, Dock.Left);
        DockPanel.SetDock(_temp, Dock.Left);
        now.Children.Add(_icon);
        now.Children.Add(_temp);
        now.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _desc, _details } });
        _body = new StackPanel { Children = { now, _hours, _forecast, _updated } };
        Content = new StackPanel { Children = { _place, _body, _message } };
        Update(null, "Recherche de la météo…");
    }

    private static double BaseWidth(int days) => Math.Max(290, 62 * days);

    /// <summary>Reprend les réglages (jours, informations, unités, animation) et redessine avec la dernière lecture.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        _options = WeatherOptions.From(settings);
        Render(DateTime.Now);
    }

    /// <summary>
    /// Une lecture commence : le module l'indique à la place de l'heure de mise à jour. Heure cachée : rien n'apparaît,
    /// une ligne ajoutée puis retirée ferait changer le module (et l'île) de hauteur.
    /// </summary>
    public void SetRefreshing()
    {
        if (_shown is null || _updated.Visibility != Visibility.Visible) return;
        _refreshing = true;
        _updated.Text = "Actualisation…";
        _updated.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
        _warned = false;
    }

    /// <summary>Le temps passe : l'état des données (« données anciennes ») se tient à jour sans nouvelle lecture.</summary>
    public void Tick(DateTime now)
    {
        if (!_refreshing) ShowUpdated(now);
    }

    public void Update(WeatherSnapshot? weather, string? error)
    {
        _shown = weather;
        _error = error;
        _refreshing = false;
        Render(DateTime.Now);
    }

    private void Render(DateTime now)
    {
        _message.Text = _error ?? "";
        _message.Visibility = _shown is null && _error is not null ? Visibility.Visible : Visibility.Collapsed;
        _body.Visibility = _shown is null ? Visibility.Collapsed : Visibility.Visible;
        Width = BaseWidth(_options.Days);
        if (_shown is not { } weather) return;
        var o = _options;

        _place.Text = string.IsNullOrEmpty(weather.Place) ? "MÉTÉO" : weather.Place.ToUpper(WidgetUi.Fr);
        _icon.Kind = WeatherService.Kind(weather.Code);
        _icon.IsDay = weather.IsDay;
        _icon.Animated = o.AnimateIcons;
        _temp.Text = WeatherUnits.TemperatureText(weather.Temperature, o.TemperatureUnit);
        _desc.Text = WeatherService.Describe(weather.Code);
        var lines = WeatherFormat.DetailLines(weather, o);
        _details.Text = string.Join("\n", lines);
        _details.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        BuildHours(weather, o);
        BuildDays(weather, o);
        ShowUpdated(now);
    }

    private void BuildHours(WeatherSnapshot weather, WeatherOptions o)
    {
        _hours.Children.Clear();
        var hours = o.Hourly ? WeatherFormat.NextHours(weather, o.Hours) : Array.Empty<WeatherHour>();
        _hours.Visibility = hours.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _hours.Columns = Math.Max(1, Math.Min(hours.Count, 6));
        foreach (var hour in hours)
        {
            var label = WidgetUi.Text("hour", 10.5, sub: true, weight: FontWeights.SemiBold);
            label.Text = WeatherFormat.HourLabel(hour.Time);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var value = WidgetUi.Text("hourTemp", 11.5, number: true);
            value.Text = WeatherUnits.TemperatureText(hour.Temperature, o.TemperatureUnit);
            value.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = new StackPanel
            {
                Margin = new Thickness(0, 0, 0, 6),
                Children = { label, MiniIcon(24, hour.Code, hour.IsDay, o), value }
            };
            if (o.Rain && hour.PrecipProbability is { } probability)
                cell.Children.Add(RainLabel($"{probability.ToString(WidgetUi.Fr)} %"));
            _hours.Children.Add(cell);
        }
    }

    private void BuildDays(WeatherSnapshot weather, WeatherOptions o)
    {
        _forecast.Children.Clear();
        var days = weather.Days.Take(o.Days).ToList();
        _forecast.Visibility = days.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _forecast.Columns = Math.Max(1, days.Count);
        var today = (weather.PlaceTime ?? DateTime.Today).Date;
        foreach (var day in days)
        {
            var name = WidgetUi.Text("day", 10.5, sub: true, weight: FontWeights.SemiBold);
            name.Text = WeatherFormat.DayLabel(day.Date, today);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var range = WidgetUi.Text("range", 11.5, number: true);
            range.Text = $"{WeatherUnits.TemperatureText(day.Max, o.TemperatureUnit)} / {WeatherUnits.TemperatureText(day.Min, o.TemperatureUnit)}";
            range.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = new StackPanel { Children = { name, MiniIcon(28, day.Code, true, o), range } };
            if (o.Rain && day.PrecipProbability is { } probability)
                cell.Children.Add(RainLabel($"{probability.ToString(WidgetUi.Fr)} %"));
            _forecast.Children.Add(cell);
        }
    }

    private static WeatherIcon MiniIcon(double size, int code, bool isDay, WeatherOptions o)
        => new() { Width = size, Height = size, Kind = WeatherService.Kind(code), IsDay = isDay, Animated = o.AnimateIcons && o.AnimateSmallIcons, Margin = new Thickness(0, 3, 0, 3) };

    private static TextBlock RainLabel(string text)
    {
        var rain = WidgetUi.Text("rain", 10, sub: true);
        rain.Text = text;
        rain.HorizontalAlignment = HorizontalAlignment.Center;
        return rain;
    }

    /// <summary>Heure de mise à jour ; orange quand les données sont anciennes ou la source hors ligne.</summary>
    private void ShowUpdated(DateTime now)
    {
        var offline = _shown is not null && _error is not null;
        var text = WeatherFormat.UpdatedLine(_shown?.Time, offline, now, _options.ShowUpdated);
        if (_updated.Text != (text ?? "")) _updated.Text = text ?? "";
        var visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (_updated.Visibility != visibility) _updated.Visibility = visibility;
        var warn = _shown is { } shown && WeatherFormat.Freshness(shown.Time, offline, now) != WeatherFreshness.Fresh;
        if (_warned == warn) return;
        _warned = warn;
        if (warn) _updated.Foreground = Warning;
        else _updated.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
    }

    private bool _warned;
}
