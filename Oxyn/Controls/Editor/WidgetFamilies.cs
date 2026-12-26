using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Oxyn.Widgets;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Les familles d'éléments réellement présentes dans un widget, déduites de son arbre visuel (RadialGauge → jauge, LinearGauge → barre,
/// CurveElement → courbe, ButtonPart → bouton, TextBlock → texte, WeatherIcon et PhasedElement → icône animée…). L'inspecteur s'en sert
/// pour ne proposer au niveau Carte que les paramètres dont une famille est présente, et pour ne proposer à un élément que ceux de ses familles.
/// Les blocs « Construits » ajoutent la famille de leur forme (anneau, barre, courbe…).
/// </summary>
public sealed class WidgetFamilies
{
    private readonly Dictionary<string, ElementFamily> _byKey;

    /// <summary>Éléments déplaçables qui contiennent chaque texte ou bouton (« text:load » → « ring »).</summary>
    private readonly Dictionary<string, HashSet<string>> _holders;

    private WidgetFamilies(ElementFamily present, Dictionary<string, ElementFamily> byKey, Dictionary<string, HashSet<string>> holders)
    {
        _holders = holders;
        Present = present;
        _byKey = byKey;
    }

    /// <summary>Union des familles de tout le widget.</summary>
    public ElementFamily Present { get; }

    /// <summary>Familles d'un élément déplaçable (sans celles de ses éléments enfants, qui ont leur propre calque) ; aucune si la clé est inconnue.</summary>
    public ElementFamily OfElement(string key) => _byKey.GetValueOrDefault(BaseKey(key));

    /// <summary>L'élément (sa clé) a été trouvé dans le widget relevé ; sinon ses familles sont approchées d'après son type (tuiles, anneaux et autres éléments pas affichés au relevé).</summary>
    public bool Knows(string key) => _byKey.ContainsKey(BaseKey(key));

    /// <summary>Éléments qui contiennent ce texte ou ce bouton ; plusieurs quand il se répète (une ligne par disque) ; aucun s'il est seul.</summary>
    public IReadOnlyCollection<string> HoldersOf(string partKey) => _holders.TryGetValue(partKey, out var found) ? found : Array.Empty<string>();

    /// <summary>Complète avec un autre relevé du même widget (la carte affichée a ses vraies lignes de liste).</summary>
    public WidgetFamilies With(WidgetFamilies other)
    {
        var byKey = new Dictionary<string, ElementFamily>(_byKey, StringComparer.Ordinal);
        foreach (var (key, family) in other._byKey) byKey[key] = byKey.GetValueOrDefault(key) | family;
        var holders = _holders.ToDictionary(h => h.Key, h => new HashSet<string>(h.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var (part, owners) in other._holders)
        {
            if (!holders.TryGetValue(part, out var known)) holders[part] = known = new(StringComparer.Ordinal);
            known.UnionWith(owners);
        }
        return new WidgetFamilies(Present | other.Present, byKey, holders);
    }

    private static string BaseKey(string key) => key.Contains('#') ? key[..key.IndexOf('#')] : key;

    // ---------- Déduction depuis l'arbre visuel ----------

    /// <summary>Familles portées par ce contrôle lui-même (pas par ses enfants).</summary>
    public static ElementFamily OfControl(DependencyObject node)
    {
        var family = ElementUses.GetFamilies(node);
        family |= node switch
        {
            RadialGauge => ElementFamily.Gauge,
            LinearGauge => ElementFamily.Bar,
            MediaProgressBar => ElementFamily.TimeBar,
            CurveElement => ElementFamily.Curve,
            SpectrumVisualizer => ElementFamily.Spectrum,
            VolumeControl => ElementFamily.Slider,
            WeatherIcon or PhasedElement => ElementFamily.Animated,
            ItemsControl => ElementFamily.List,
            Button button when ButtonPart.GetKey(button) is not null => ElementFamily.Button,
            TextBlock => ElementFamily.Text,
            _ => ElementFamily.None
        };
        var fill = node switch { Border b => b.Background, Panel p => p.Background, System.Windows.Controls.Control c => c.Background, System.Windows.Shapes.Shape s => s.Fill, _ => null };
        if (fill is not null && ReferenceEquals(fill, (node as FrameworkElement)?.TryFindResource("TileBrush"))) family |= ElementFamily.Zone;
        return family;
    }

    /// <summary>Parcourt l'arbre : chaque contrôle compte pour le widget et pour l'élément déplaçable le plus proche au-dessus de lui.</summary>
    public static WidgetFamilies Scan(DependencyObject root)
    {
        var byKey = new Dictionary<string, ElementFamily>(StringComparer.Ordinal);
        var holders = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var present = Walk(root, null, byKey, holders);
        return new WidgetFamilies(present, byKey, holders);
    }

    private static ElementFamily Walk(DependencyObject node, string? owner, Dictionary<string, ElementFamily> byKey, Dictionary<string, HashSet<string>> holders)
    {
        if (node is FrameworkElement && Movable.GetKey(node) is { } key)
        {
            owner = BaseKey(key);
            byKey.TryAdd(owner, ElementFamily.None);
        }
        var part = TextPart.GetKey(node) is { } text ? StyleAdapters.TextKey(text) : ButtonPart.GetKey(node) is { } button ? StyleAdapters.ButtonKey(button) : null;
        if (part is not null && owner is not null)
        {
            if (!holders.TryGetValue(part, out var found)) holders[part] = found = new(StringComparer.Ordinal);
            found.Add(owner);
        }
        var own = OfControl(node);
        if (owner is not null) byKey[owner] |= own;
        var all = own;
        var count = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
        for (var i = 0; i < count; i++) all |= Walk(VisualTreeHelper.GetChild(node, i), owner, byKey, holders);
        return all;
    }

    /// <summary>Complète avec les éléments de type image (pochette) que le contrôle ne distingue pas d'un dessin ordinaire.</summary>
    public WidgetFamilies WithKinds(string? moduleId, ModuleAppearance? module = null)
    {
        var byKey = new Dictionary<string, ElementFamily>(_byKey, StringComparer.Ordinal);
        var present = Present;
        foreach (var key in _byKey.Keys)
            if (ElementKinds.Of(moduleId, key, module) == StyleTarget.Image)
            {
                byKey[key] |= ElementFamily.Image;
                present |= ElementFamily.Image;
            }
        return new WidgetFamilies(present, byKey, _holders);
    }

    // ---------- Blocs « Construits » ----------

    /// <summary>Familles d'un bloc selon sa forme : un anneau est une jauge avec son texte, un titre porte le point d'accent.</summary>
    public static ElementFamily OfBlock(string type) => type switch
    {
        "Ring" => ElementFamily.Gauge | ElementFamily.Text,
        "Bar" => ElementFamily.Bar | ElementFamily.Text,
        "Graph" => ElementFamily.Curve | ElementFamily.Text,
        "Header" => ElementFamily.Text | ElementFamily.Accent,
        "Action" => ElementFamily.Button | ElementFamily.Text,
        "Widget" => ElementFamily.None, // son contenu a ses propres réglages (ceux du module)
        _ => ElementFamily.Text
    };

    /// <summary>Ajoute les blocs ajoutés au widget : leurs familles comptent pour le widget et pour chacun d'eux (« block:Id »).</summary>
    public WidgetFamilies WithBlocks(IEnumerable<BuilderBlock>? blocks)
    {
        if (blocks is null) return this;
        var byKey = new Dictionary<string, ElementFamily>(_byKey, StringComparer.Ordinal);
        var present = Present;
        foreach (var block in blocks)
        {
            var family = OfBlock(block.Type);
            byKey["block:" + block.Id] = family;
            present |= family;
        }
        return new WidgetFamilies(present, byKey, _holders);
    }

    // ---------- Construction d'un widget de passage ----------

    /// <summary>
    /// Construit le widget <paramref name="moduleId"/> comme l'application le fait (réglages d'apparence et du module, quelques données d'exemple
    /// pour les listes), le met en page et en relève les familles. Null si ce n'est pas possible (autre fil que l'interface, ressources de
    /// l'application absentes) : l'inspecteur propose alors tous les paramètres, comme avant.
    /// </summary>
    public static WidgetFamilies? ForModule(string moduleId, ModuleAppearance? look, ExtraWidgetSettings? extra)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) return null;
        try
        {
            if (Build(moduleId, look ?? new ModuleAppearance(), extra ?? new ExtraWidgetSettings()) is not { } content) return null;
            content.Measure(new Size(2000, 2000));
            content.Arrange(new Rect(content.DesiredSize));
            content.UpdateLayout();
            return Scan(content).WithKinds(moduleId, look);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.WarnOnce("families:" + moduleId, $"Familles d'éléments du module « {moduleId} » non relevées : tous les réglages sont proposés", ex);
            return null;
        }
    }

    private static FrameworkElement? Build(string id, ModuleAppearance look, ExtraWidgetSettings extra)
    {
        switch (id)
        {
            case "cpu": return new CpuWidgetContent();
            case "gpu": return new GpuWidgetContent();
            case "ram": return new RamWidgetContent();
            case "mouse": return new MouseWidgetContent();
            case "network": return new NetworkWidgetContent();
            case "power": return new PowerWidgetContent();
            case "claude": return new ClaudeWidgetContent();
            case "temperatures": return new TemperatureWidgetContent();
            case "sensorbars": return new SensorBarsWidgetContent();
            case "searchbar": return new SearchBarWidgetContent();
            case "shortcuts": return new ShortcutsDockContent();
            case "clock": return new ClockWidgetContent(extra);
            case "calendar": return new CalendarWidgetContent(extra, new AgendaService());
            case "weather": return new WeatherWidgetContent(extra);
            case "airquality": return new AirQualityWidgetContent(extra);
            case "moon": return new MoonWidgetContent(extra);
            case "sun": return new SunWidgetContent(extra);
            case "disk":
                var disk = new DiskWidgetContent();
                disk.SetGaugeStyle(look.DiskStyle);
                disk.Update(new[] { new DriveUsage("C:", 120, 500, 24) });
                return disk;
            case "media":
                var media = new MediaWidgetContent();
                media.ApplyLook(MediaLook.From(look));
                media.Update(new NowPlayingInfo(true, "Titre", "Artiste", null, true, false));
                return media;
            case "volumemixer":
                var mixer = new VolumeMixerWidgetContent { VolumeShape = look.VolumeStyle };
                mixer.Update(new[] { new AudioSessionInfo(1, "app", "Application", null, 50, false, "device") }, force: true);
                return mixer;
            case "audio":
                var audio = new AudioWidgetContent();
                audio.SetDevices(new[] { new AudioDeviceInfo("1", "Casque", true), new AudioDeviceInfo("2", "Enceintes", false) });
                return audio;
            case "visualizer":
                var visualizer = new VisualizerWidgetContent();
                visualizer.ApplySettings(look.VisualizerStyle, look.VisualizerBars, look.VisualizerSensitivity);
                return visualizer;
            default:
                return null;
        }
    }
}
