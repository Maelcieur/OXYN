using System.IO;
using System.Xml.Linq;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Tests;

/// <summary>
/// Familles d'éléments des widgets pour les tests. Les widgets dessinés en code se construisent sans l'application : leur arbre est
/// relevé tel quel (<see cref="WidgetFamilies.ForModule"/>). Les widgets écrits en XAML ont besoin des ressources de l'application (absentes
/// dans les tests) : leur XAML est lu avec les mêmes règles de déduction (type du contrôle, clés d'éléments, déclarations ElementUses).
/// </summary>
internal static class WidgetFamilyTestSupport
{
    public static readonly IReadOnlyDictionary<string, string> XamlFiles = new Dictionary<string, string>
    {
        ["cpu"] = "CpuWidgetContent.xaml", ["gpu"] = "GpuWidgetContent.xaml", ["ram"] = "RamWidgetContent.xaml", ["mouse"] = "MouseWidgetContent.xaml",
        ["network"] = "NetworkWidgetContent.xaml", ["power"] = "PowerWidgetContent.xaml", ["claude"] = "ClaudeWidgetContent.xaml",
        ["disk"] = "DiskWidgetContent.xaml", ["audio"] = "AudioWidgetContent.xaml", ["volumemixer"] = "VolumeMixerWidgetContent.xaml",
        ["visualizer"] = "VisualizerWidgetContent.xaml"
    };

    private static string WidgetsDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Oxyn", "Widgets"))) dir = dir.Parent;
        return dir is null ? throw new DirectoryNotFoundException("Dossier Oxyn/Widgets introuvable") : Path.Combine(dir.FullName, "Oxyn", "Widgets");
    }

    /// <summary>Familles d'un widget XAML (lues dans son fichier).</summary>
    public static WidgetFamilies FromXaml(string moduleId, ModuleAppearance? look = null)
    {
        var doc = XDocument.Load(Path.Combine(WidgetsDir(), XamlFiles[moduleId]));
        var byKey = new Dictionary<string, ElementFamily>(StringComparer.Ordinal);
        var present = Walk(doc.Root!, null, byKey, moduleId);
        return WidgetFamilies.From(byKey, present).WithKinds(moduleId, look);
    }

    private static ElementFamily OfElement(XElement e)
    {
        var family = ElementFamily.None;
        var name = e.Name.LocalName;
        family |= name switch
        {
            "RadialGauge" => ElementFamily.Gauge,
            "LinearGauge" => ElementFamily.Bar,
            "Sparkline" or "TemperatureChart" => ElementFamily.Curve,
            "SpectrumVisualizer" => ElementFamily.Spectrum,
            "VolumeControl" => ElementFamily.Slider,
            "ItemsControl" or "ListBox" => ElementFamily.List,
            "TextBlock" => ElementFamily.Text,
            "Button" when e.Attributes().Any(a => a.Name.LocalName == "ButtonPart.Key") => ElementFamily.Button,
            _ => ElementFamily.None
        };
        if (e.Attributes().FirstOrDefault(a => a.Name.LocalName == "ElementUses.Families") is { } declared)
            family |= Enum.Parse<ElementFamily>(declared.Value.Replace("|", ","));
        return family;
    }

    private static ElementFamily Walk(XElement e, string? owner, Dictionary<string, ElementFamily> byKey, string moduleId)
    {
        if (e.Attributes().FirstOrDefault(a => a.Name.LocalName == "Movable.Key") is { } key)
        {
            // Clé liée aux données d'une ligne de liste (« drive:C », « list#id »).
            owner = key.Value.StartsWith('{') ? (moduleId == "disk" ? "drive:C" : "list#row") : key.Value;
            byKey.TryAdd(owner, ElementFamily.None);
        }
        var own = OfElement(e);
        if (owner is not null) byKey[owner] |= own;
        var all = own;
        foreach (var child in e.Elements()) all |= Walk(child, owner, byKey, moduleId);
        return all;
    }
}
