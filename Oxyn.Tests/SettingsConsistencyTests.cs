using System.IO;
using System.Text.RegularExpressions;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// Garde-fous de la revue des réglages (REVUE-REGLAGES.md) : un réglage n'est modifié que par un seul contrôle, un libellé ne désigne
/// qu'une chose, une opacité s'affiche en pour cent. Toute exception est listée ici en toutes lettres, avec sa raison.
/// </summary>
public class SettingsConsistencyTests
{
    private static string Xaml()
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "Oxyn", "Windows", "SettingsWindow.xaml")))
            folder = Path.GetDirectoryName(folder);
        Assert.NotNull(folder);
        return File.ReadAllText(Path.Combine(folder!, "Oxyn", "Windows", "SettingsWindow.xaml"));
    }

    // ---------- Catalogue ----------

    [Fact]
    public void CatalogLabels_AreUnique()
    {
        // Même libellé = même notion. Les clés « Module » différentes ne justifient pas deux fois le même texte : l'utilisateur le voit
        // sans le nom du module dans la recherche.
        var duplicates = StyleCatalog.All.GroupBy(p => p.Label).Where(g => g.Count() > 1).Select(g => g.Key + " : " + string.Join(", ", g.Select(p => p.Key))).ToList();
        Assert.Empty(duplicates);
    }

    [Fact]
    public void Opacities_AreStoredFromZeroToOne_AndShownInPercent()
    {
        foreach (var p in StyleCatalog.All.Where(p => p.Type == StyleType.Number && p.Label.StartsWith("Opacité", StringComparison.Ordinal)))
        {
            Assert.True(p.Min >= 0 && p.Max <= 1 && p.Unit.Length == 0, $"{p.Key} : une opacité va de 0 à 1 sans unité enregistrée");
            Assert.True(InspectorProperty.IsPercentProperty(p), p.Key);
        }
        // Le mot « Intensité » est réservé aux multiplicateurs (×), plus aux opacités.
        Assert.DoesNotContain(StyleCatalog.All, p => p.Label.StartsWith("Intensité", StringComparison.Ordinal) && p.Unit != "×");
        var sources = new InspectorSources { Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "cpu", Extra = new ExtraWidgetSettings() };
        var opacity = InspectorModel.ForModule(sources).Find("card.opacity")!;
        Assert.True(opacity.IsPercent);
        Assert.Equal("%", opacity.Unit);
        Assert.Equal("88 %", opacity.Format(0.88));
        Assert.Equal(88, opacity.ToDisplay(0.88));
        Assert.Equal(0.5, opacity.FromDisplay(50), 6);
        Assert.True(opacity.Set(0.5));
        Assert.Equal(0.5, sources.Module!.Style.GetNumber("card.opacity")); // toujours enregistrée de 0 à 1
    }

    [Fact]
    public void DurationsAndSizes_UseTheSameUnits()
    {
        foreach (var p in StyleCatalog.All.Where(p => p.Type == StyleType.Number))
        {
            if ((p.Label.StartsWith("Durée", StringComparison.Ordinal) || p.Label.StartsWith("Période", StringComparison.Ordinal)) && p.Unit != "×") Assert.Contains(p.Unit, new[] { "s", "h" }); // jamais « ms »
            Assert.NotEqual("ms", p.Unit);
            Assert.NotEqual("pixels", p.Unit);
        }
    }

    // ---------- Un seul contrôle par réglage ----------

    /// <summary>Inspecteur : dans une même rubrique d'un même élément, aucun libellé n'apparaît deux fois.</summary>
    [Fact]
    public void AnInspector_NeverShowsTheSameLabelTwice()
    {
        var problems = new List<string>();
        void Check(string where, InspectorModel model)
        {
            foreach (var group in model.Properties.GroupBy(p => p.Label).Where(g => g.Count() > 1))
                problems.Add($"{where} : « {group.Key} » ({string.Join(", ", group.Select(p => p.Key))})");
        }
        foreach (var id in new[] { "cpu", "gpu", "ram", "network", "media", "weather", "clock", "calendar", "temperatures", "sensorbars", "searchbar", "alerts", "deck", "console", "shortcuts", "visualizer", "moon", "sun", "airquality", "disk", "volumemixer", "audio" })
        {
            var deck = new Oxyn.Deck.DeckSettings();
            deck.Migrate();
            var sources = new InspectorSources
            {
                Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = id, Config = new AppConfig(), Extra = new ExtraWidgetSettings(),
                SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings(), Deck = deck, Console = new ConsoleSettings()
            };
            Check(id + " / Carte", InspectorModel.ForModule(sources));
            foreach (var key in new[] { "ring", "graph", "list", "text:name", "button:next", "progress", "disc", "spectrum", "icon", "controls", "music.cover", "music.play", "music.title", "status.ring:cpu", "control.tile:wifi" })
                Check($"{id} / {key}", InspectorModel.ForElement(sources, key));
        }
        Check("Thème", InspectorModel.ForGlobal(new InspectorSources { Theme = StyleAdapters.CreateDefault(), Extra = new ExtraWidgetSettings() }));
        Assert.Empty(problems);
    }

    /// <summary>
    /// Page Paramètres : deux contrôles nommés qui partagent le même gestionnaire modifient la même donnée. Seules les exceptions
    /// ci-dessous sont permises, chacune avec sa raison.
    /// </summary>
    private static readonly Dictionary<string, string> SharedHandlerAllowed = new()
    {
        // Même réglage « Verrouiller les widgets » : raccourci en bas du menu ET page Système (à décider : n'en garder qu'un).
        ["LockWidgets_Changed"] = "LockWidgetsCheck, LockWidgetsPageCheck",
        // Curseurs de la page Switch (luminosité, FPS, veille, transition) : un gestionnaire commun mais une donnée par curseur.
        ["DeckSlider_Changed"] = "sliders de l'écran Switch",
        // Interrupteurs d'une même page de réglages qui lisent leur propre contrôle (sender).
        ["ConsoleCheck_Changed"] = "interrupteurs du mode console",
        // Grille et repères de l'aperçu : deux options d'affichage de la même grille d'aide (pas des données du style), un gestionnaire qui lit les deux.
        ["PreviewGrid_Changed"] = "grille et repères de l'aperçu",
    };

    [Fact]
    public void TheSettingsPage_HasNoTwoControlsForTheSameSetting()
    {
        var xaml = Xaml();
        var byHandler = new Dictionary<string, List<string>>();
        foreach (Match m in Regex.Matches(xaml, @"<(?:CheckBox|Slider|ComboBox|ToggleButton)\b[^>]*?x:Name=""(?<name>\w+)""[^>]*?>", RegexOptions.Singleline))
        {
            var tag = m.Value;
            foreach (Match h in Regex.Matches(tag, @"(?<![A-Za-z])(?:Checked|Unchecked|Click|ValueChanged|SelectionChanged)=""(?<handler>\w+)"""))
            {
                if (!byHandler.TryGetValue(h.Groups["handler"].Value, out var list)) byHandler[h.Groups["handler"].Value] = list = new();
                if (!list.Contains(m.Groups["name"].Value)) list.Add(m.Groups["name"].Value);
            }
        }
        var shared = byHandler.Where(p => p.Value.Count > 1 && !SharedHandlerAllowed.ContainsKey(p.Key) && !p.Key.EndsWith("_Changed_Any", StringComparison.Ordinal)).ToList();
        // Un gestionnaire partagé qui lit « sender » sert plusieurs réglages distincts : seuls ceux qui n'en lisent pas sont suspects.
        var suspects = shared.Where(p => p.Value.Count > 1).Select(p => p.Key + " -> " + string.Join(", ", p.Value)).ToList();
        Assert.True(suspects.Count == 0, "Contrôles qui partagent un gestionnaire (donc probablement une donnée) : " + string.Join(" ; ", suspects));
    }

    [Fact]
    public void SettingsPageLabels_DoNotRepeatACatalogLabel()
    {
        var xaml = Xaml();
        var labels = Regex.Matches(xaml, @"SettingRow\b[^>]*?\bLabel=""([^""]+)""").Select(m => m.Groups[1].Value).ToHashSet();
        var catalog = StyleCatalog.All.Select(p => p.Label).ToHashSet();
        Assert.Empty(labels.Intersect(catalog));
    }
}
