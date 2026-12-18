using System.IO;
using System.Text.Json;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// L'Île et les coins d'écran ont été retirés : une configuration ou un profil d'avant qui les contient se charge sans erreur,
/// les entrées de ces modules sont effacées et le reste est intact.
/// </summary>
[Collection("ConfigFile")]
public sealed class RetiredModulesTests : IDisposable
{
    public RetiredModulesTests() => Clean();

    public void Dispose() => Clean();

    private static void Clean()
    {
        foreach (var file in Directory.GetFiles(AppPaths.DataDir, "config*"))
            try { File.Delete(file); } catch { /* au mieux */ }
    }

    private const string OldConfig = """
    {
      "Island": { "Modes": ["music", "status"], "CompactWidth": 240, "Shape": "Notch", "Pages": [ { "Id": "page:1", "Name": "Ma page" } ] },
      "ScreenCorners": { "Radius": 20, "Screens": [1] },
      "Alerts": { "CpuEnabled": true, "Destination": "Island" },
      "Deck": { "Modules": { "island": {}, "screencorners": {}, "cpu": {} }, "Pages": [ { "Name": "P", "Elements": [ { "Id": "island" }, { "Id": "cpu" } ] } ] },
      "Layout": [
        { "Id": "island", "X": 10, "Y": 0, "Visible": true },
        { "Id": "screencorners", "X": 0, "Y": 0, "Visible": true },
        { "Id": "cpu", "X": 40, "Y": 50, "Visible": true }
      ],
      "FamilyParts": { "island": ["x"], "cpu": ["ring"] },
      "Modules": {
        "island": { "MediaLayout": "Banner", "Design": { "Layout": "Classic", "Blocks": [ { "Id": "a", "Type": "Ring", "Page": "music" } ] } },
        "screencorners": {},
        "cpu": { "Design": { "Layout": "Classic", "Blocks": [
          { "Id": "b1", "Type": "Ring" },
          { "Id": "b2", "Type": "Widget", "Source": "widget:clock" },
          { "Id": "b3", "Type": "Action", "Source": "act:lock" },
          { "Id": "b4", "Type": "Notifications" } ] } }
      }
    }
    """;

    [Fact]
    public void AnOldConfigWithTheIsland_LoadsCleanly_AndIsRewrittenWithoutIt()
    {
        File.WriteAllText(AppPaths.ConfigFile, OldConfig);
        var store = new ConfigStore();
        var config = store.Load();

        Assert.DoesNotContain("island", config.Modules.Keys);
        Assert.DoesNotContain("screencorners", config.Modules.Keys);
        Assert.Equal(new[] { "cpu" }, config.Layout.Select(p => p.Id));
        Assert.Equal(new[] { "cpu" }, config.FamilyParts.Keys);
        Assert.Equal(new[] { "b1" }, config.Modules["cpu"].Design!.Blocks.Select(b => b.Id)); // widget, action et notifications retirés
        Assert.Equal(new[] { "cpu" }, config.Deck.Modules.Keys);
        Assert.Equal(new[] { "cpu" }, config.Deck.Pages[0].Elements.Select(e => e.Id));
        Assert.True(config.Alerts.CpuEnabled); // le reste est intact

        store.Save(config);
        var text = File.ReadAllText(AppPaths.ConfigFile);
        Assert.DoesNotContain("\"Island\"", text);
        Assert.DoesNotContain("\"ScreenCorners\"", text);
        Assert.DoesNotContain("\"island\"", text);
        Assert.DoesNotContain("\"Destination\"", text);
    }

    [Fact]
    public void AnOldProfileWithTheIsland_IsCleaned()
    {
        var json = """
        {
          "Name": "Ancien",
          "Modules": { "island": {}, "screencorners": {}, "cpu": {} },
          "DeckModules": { "island": {}, "ram": {} },
          "Layout": [ { "Id": "island", "X": 0, "Y": 0, "Visible": true }, { "Id": "ram", "X": 1, "Y": 2, "Visible": true } ],
          "Extras": { "Island": { "Modes": ["music"] }, "ScreenCorners": { "Radius": 10 }, "Alerts": { "Destination": "Both" } }
        }
        """;
        var profile = JsonSerializer.Deserialize<Profile>(json)!;
        profile.Normalize();
        Assert.Equal(new[] { "cpu" }, profile.Modules.Keys);
        Assert.Equal(new[] { "ram" }, profile.DeckModules.Keys);
        Assert.Equal(new[] { "ram" }, profile.Layout.Select(w => w.Id));
    }
}
