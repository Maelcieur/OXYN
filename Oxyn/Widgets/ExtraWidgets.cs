using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Oxyn.Controls;
using Oxyn.Services;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>Petits outils communs aux modules dessinés en code (textes liés aux couleurs et polices du thème).</summary>
internal static class WidgetUi
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static TextBlock Caption(string text, string key)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(FrameworkElement.StyleProperty, "WidgetCaption");
        TextPart.SetKey(t, key);
        return t;
    }

    /// <summary>Texte de couleur du thème (TextBrush ou SubTextBrush), police des chiffres si number.</summary>
    public static TextBlock Text(string key, double size, bool sub = false, bool number = false, FontWeight? weight = null)
    {
        var t = new TextBlock { FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, sub ? "SubTextBrush" : "TextBrush");
        if (number) t.SetResourceReference(TextBlock.FontFamilyProperty, "NumberFont");
        TextPart.SetKey(t, key);
        return t;
    }

    public static Brush Brush(string hex, Color fallback)
    {
        var b = new SolidColorBrush(ThemeService.Parse(hex, fallback));
        b.Freeze();
        return b;
    }

    public static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Fr) + s[1..];
}

/// <summary>Modules mis à jour chaque seconde par le gestionnaire (horloge, calendrier).</summary>
public interface ITickingWidget
{
    void Tick(DateTime now);
}

// ---------------------------------------------------------------------------------------------------------

/// <summary>
/// Températures : une courbe par donnée choisie (processeur, carte graphique, point chaud, barrettes, carte mère, SSD…)
/// sur un même graphe, avec la valeur actuelle de chacune dans la légende.
/// </summary>
public sealed class TemperatureWidgetContent : UserControl
{
    private readonly TemperatureChart _chart = new() { Height = 110, Margin = new Thickness(0, 8, 0, 0) };
    private readonly WrapPanel _legend = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<TextBlock> _values = new();
    private IReadOnlyList<TemperatureSeries> _series = Array.Empty<TemperatureSeries>();

    public TemperatureWidgetContent()
    {
        Width = 300;
        // Titre, puis la légende (une pastille et une valeur par courbe, sur plusieurs lignes s'il en faut), puis le graphe.
        // Chaque partie est un élément déplaçable : titre, légende (pastilles et valeurs) et graphe se règlent séparément.
        var title = WidgetUi.Caption("TEMPÉRATURES", "title");
        Movable.SetKey(title, "title");
        Movable.SetKey(_legend, "legend");
        Movable.SetKey(_chart, "graph");
        Content = new StackPanel { Children = { title, _legend, _chart } };
        Apply(new ExtraWidgetSettings());
    }

    public bool HasHistory => _chart.Count > 0;

    /// <summary>Courbes à afficher (légende reconstruite ; l'historique est vidé si leur nombre change).</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        _series = settings.EffectiveTemperatureSeries();
        _chart.Colors = _series.Select(s => ThemeService.Parse(s.Color, Colors.White)).ToList();
        _chart.SetLook(settings.TempLineThickness, settings.TempFill, settings.TempMin, settings.TempMax);
        _legend.Children.Clear();
        _values.Clear();
        for (var i = 0; i < _series.Count; i++)
        {
            var dot = new Ellipse
            {
                Width = 9, Height = 9, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(_chart.Colors[i])
            };
            var value = WidgetUi.Text("value", 13, number: true, weight: FontWeights.SemiBold);
            value.Text = $"{_series[i].Label} --";
            _values.Add(value);
            _legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2), Children = { dot, value } });
        }
    }

    /// <summary>Historique gardé par OXYN (toutes les températures à chaque mesure), pour un module recréé.</summary>
    public void Load(IEnumerable<IReadOnlyDictionary<string, double?>> history)
        => _chart.Load(history.Select(Values));

    /// <summary>Nouvelle mesure de toutes les températures (identifiant -> °C).</summary>
    public void Push(IReadOnlyDictionary<string, double?> temperatures)
    {
        var values = Values(temperatures);
        _chart.Push(values);
        for (var i = 0; i < _values.Count; i++)
            _values[i].Text = $"{_series[i].Label} {(values[i] is { } t ? $"{t:0}°" : "--")}";
    }

    private double?[] Values(IReadOnlyDictionary<string, double?> temperatures)
        => _series.Select(s => temperatures.TryGetValue(s.Source, out var v) ? v : null).ToArray();
}
