using System.IO;
using Oxyn.ConsoleMode;
using Oxyn.Infrastructure;
using Oxyn.Services.ConsoleMode;
using Xunit;

namespace Oxyn.Tests;

public class ConsoleAuditTests
{
    // ---------- Détection des jeux ----------

    [Fact]
    public void Steam_Manifest_Parsed_And_Tools_Ignored()
    {
        const string acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"620\"\n\t\"name\"\t\t\"Portal 2\"\n\t\"StateFlags\"\t\t\"4\"\n\t\"installdir\"\t\t\"Portal 2\"\n}";
        var g = GameDetector.ParseSteamManifest(acf, @"D:\Lib");
        Assert.NotNull(g);
        Assert.Equal("620", g!.SteamAppId);
        Assert.Equal("steam://rungameid/620", g.LaunchUri);
        Assert.Equal(@"D:\Lib\steamapps\common\Portal 2", g.InstallDir);

        Assert.Null(GameDetector.ParseSteamManifest(acf.Replace("\"4\"", "\"1026\""), @"D:\Lib"));   // pas fini d'installer
        Assert.Null(GameDetector.ParseSteamManifest(acf.Replace("620", "228980").Replace("Portal 2\"\n\t\"StateFlags", "Steamworks Common Redistributables\"\n\t\"StateFlags"), @"D:\Lib"));
    }

    [Fact]
    public void Steam_Libraries_FromVdf_NoDuplicates()
    {
        const string vdf = "\"libraryfolders\"\n{\n\"0\"\n{\n\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n}\n\"1\"\n{\n\"path\"\t\t\"D:\\\\Jeux\\\\Steam\"\n}\n}";
        var libs = GameDetector.SteamLibraries(@"C:\Program Files (x86)\Steam", vdf);
        Assert.Equal(2, libs.Count);
        Assert.Contains(@"D:\Jeux\Steam", libs);
    }

    [Fact]
    public void Epic_Manifest_Parsed_Dlc_And_Tools_Ignored()
    {
        const string json = "{\"DisplayName\":\"Fortnite\",\"AppName\":\"Fortnite\",\"CatalogNamespace\":\"fn\",\"CatalogItemId\":\"4fe7\",\"InstallLocation\":\"D:\\\\Epic\\\\Fortnite\",\"LaunchExecutable\":\"FortniteLauncher.exe\",\"AppCategories\":[\"public\",\"games\",\"applications\"],\"bIsIncompleteInstall\":false}";
        var g = GameDetector.ParseEpicManifest(json);
        Assert.NotNull(g);
        Assert.Equal("Epic", g!.Source);
        Assert.StartsWith("com.epicgames.launcher://apps/fn%3A4fe7%3AFortnite", g.LaunchUri);
        Assert.Null(GameDetector.ParseEpicManifest(json.Replace("\"games\"", "\"addons\"")));
        Assert.Null(GameDetector.ParseEpicManifest(json.Replace("false", "true")));
        Assert.Null(GameDetector.ParseEpicManifest(json.Replace("\"AppCategories\"", "\"MainGameAppName\":\"Autre\",\"AppCategories\"")));
    }

    [Fact]
    public void Gog_Entry_Parsed_Dlc_Ignored()
    {
        var values = new Dictionary<string, string>
        {
            ["gameID"] = "1207658924", ["gameName"] = "Witcher", ["exe"] = @"D:\GOG\W\w.exe", ["path"] = @"D:\GOG\W", ["launchParam"] = "-x",
        };
        var g = GameDetector.ParseGogEntry(values);
        Assert.NotNull(g);
        Assert.Equal(@"D:\GOG\W", g!.WorkingDir);
        Assert.Equal("-x", g.Arguments);
        values["dependsOn"] = "123";
        Assert.Null(GameDetector.ParseGogEntry(values));
    }

    [Fact]
    public void PublisherId_MatchesMicrosoftKnownValue()
    {
        Assert.Equal("8wekyb3d8bbwe", GameDetector.PublisherId("CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US"));
    }

    [Fact]
    public void GamePass_Config_Parsed()
    {
        const string xml = "<Game configVersion=\"1\"><Identity Name=\"Microsoft.Test\" Publisher=\"CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US\" Version=\"1.0.0.0\"/>" +
                           "<ShellVisuals DefaultDisplayName=\"ms-resource:Name\"/><ExecutableList><Executable Name=\"g.exe\"/></ExecutableList></Game>";
        var g = GameDetector.ParseMicrosoftGameConfig(xml, "Mon Jeu", @"D:\XboxGames\Mon Jeu");
        Assert.NotNull(g);
        Assert.Equal("Mon Jeu", g!.Title);
        Assert.Equal(@"shell:AppsFolder\Microsoft.Test_8wekyb3d8bbwe!Game", g.LaunchUri);
    }

    [Fact]
    public void NewOnly_SkipsGamesAlreadyInLibrary()
    {
        var library = new[] { new ConsoleGame { Title = "Portal 2", LaunchUri = "steam://rungameid/620" } };
        var detected = new[]
        {
            new DetectedGame("Steam", "620", "Portal 2", LaunchUri: "steam://rungameid/620", SteamAppId: "620"),
            new DetectedGame("Steam", "10", "Autre", LaunchUri: "steam://rungameid/10", SteamAppId: "10"),
        };
        Assert.Equal("10", Assert.Single(GameDetector.NewOnly(detected, library)).Id);
    }

    // ---------- Cache LRU ----------

    [Fact]
    public void Lru_EvictsLeastRecentlyUsed()
    {
        var c = new LruCache<string, int>(10);
        c.Set("a", 1, 4); c.Set("b", 2, 4);
        Assert.True(c.TryGet("a", out _));   // « a » devient le plus récent
        c.Set("c", 3, 4);                    // dépasse 10 : « b » part
        Assert.False(c.TryGet("b", out _));
        Assert.True(c.TryGet("a", out _));
        Assert.True(c.TryGet("c", out _));
        Assert.Equal(8, c.TotalWeight);
    }

    [Fact]
    public void Lru_TooHeavyItemNotKept_And_ReplaceUpdatesWeight()
    {
        var c = new LruCache<string, int>(10);
        c.Set("big", 1, 50);
        Assert.Equal(0, c.Count);
        c.Set("x", 1, 3); c.Set("x", 2, 5);
        Assert.Equal(1, c.Count);
        Assert.Equal(5, c.TotalWeight);
        Assert.True(c.TryGet("x", out var v)); Assert.Equal(2, v);
    }

    // ---------- État persistant ----------

    [Fact]
    public void State_KeepsSuspendedProcessesAndMinimizedWindows()
    {
        var file = Path.Combine(Path.GetTempPath(), "oxyn-state-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var state = new ConsoleState
            {
                TvTargetId = "tv", SuspendedProcesses = new() { new SuspendedProcess(1234, 99) }, MinimizedWindows = new() { 0x1A2B3C },
            };
            Assert.True(JsonFile.Save(file, state));
            var back = JsonFile.Load<ConsoleState?>(file, () => null)!;
            Assert.Equal(1234, Assert.Single(back.SuspendedProcesses!).Pid);
            Assert.Equal(0x1A2B3C, Assert.Single(back.MinimizedWindows!));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Recover_WithoutState_DoesNothing_Async()
    {
        var service = new ConsoleModeService(statePath: Path.Combine(Path.GetTempPath(), "oxyn-absent-" + Guid.NewGuid().ToString("N") + ".json"));
        Assert.False(service.RestorePending);
        Assert.False(await service.RecoverIfNeededAsync());
    }

    [Fact]
    public void GameSuspender_ResumeRecorded_IgnoresUnknownProcess()
    {
        Assert.Equal(0, GameSuspender.ResumeRecorded(new[] { new SuspendedProcess(int.MaxValue - 5, 0) }));
        Assert.Empty(GameSuspender.Snapshot());
    }

    [Fact]
    public void Recovery_RunCommand_And_Argument()
    {
        Assert.Equal("\"C:\\Oxyn\\Oxyn.exe\" --recover-console", ConsoleRecovery.BuildRunCommand(@"C:\Oxyn\Oxyn.exe"));
        Assert.True(ConsoleRecovery.HasArgument(new[] { "--settings", "--RECOVER-CONSOLE" }));
        Assert.False(ConsoleRecovery.HasArgument(new[] { "--settings" }));
    }

    // ---------- Temps de jeu (cache) ----------

    [Fact]
    public void PlayTime_ApplyTables_FillsByAppIdAndTitleId()
    {
        var steam = new ConsoleGame { LaunchUri = "steam://rungameid/620" };
        var other = new ConsoleGame { LaunchUri = "steam://rungameid/1" };
        var tables = new PlayTimeSources.Tables(DateTime.UtcNow,
            new() { ["620"] = TimeSpan.FromHours(3) }, new());
        PlayTimeSources.ApplyTables(new[] { steam, other }, tables);
        Assert.Equal(TimeSpan.FromHours(3), steam.ExternalPlayTime);
        Assert.Null(other.ExternalPlayTime);
    }

    // ---------- Manettes PlayStation ----------

    private static byte[] Usb(ControllerKind kind, Action<byte[]> set)
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[1] = r[2] = r[3] = r[4] = 128;
        if (kind == ControllerKind.DualSense) r[8] = 0x08; else r[5] = 0x08;   // croix directionnelle au neutre
        set(r);
        return r;
    }

    [Fact]
    public void DualShock4_Usb_Buttons_And_Battery()
    {
        var r = Usb(ControllerKind.DualShock4, b => { b[5] = 0x28; b[6] = 0x21; b[7] = 0x01; b[30] = 0x1B; });   // neutre + croix, L1 + Options, PS ; câble, niveau 11
        var input = GamepadDecoder.ParsePlayStation(r, 64, ControllerKind.DualShock4)!;
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.A));
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.PrevTab));
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.Menu));
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.Guide));
        Assert.Equal(100, input.Input.BatteryPercent);
        Assert.True(input.Input.Wired);
        Assert.NotEqual(0, input.XInput.Buttons & GamepadDecoder.XStart);
    }

    [Fact]
    public void DualShock4_Dpad_And_Triggers()
    {
        var r = Usb(ControllerKind.DualShock4, b => { b[5] = 0x01; b[9] = 255; });   // haut-droite, R2 à fond
        var input = GamepadDecoder.ParsePlayStation(r, 64, ControllerKind.DualShock4)!;
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.Up));
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.Right));
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.VolumeUp));
        Assert.Equal(255, input.XInput.RT);
    }

    [Fact]
    public void DualSense_Usb_Buttons_Battery_And_BluetoothSimple()
    {
        var r = Usb(ControllerKind.DualSense, b => { b[8] = 0x48; b[9] = 0x10; b[53] = 0x15; });   // neutre + rond, Create ; en charge, niveau 5
        var input = GamepadDecoder.ParsePlayStation(r, 64, ControllerKind.DualSense)!;
        Assert.True(input.Input.Buttons.HasFlag(PadButtons.B));
        Assert.Equal(55, input.Input.BatteryPercent);
        Assert.True(input.Input.Charging);
        Assert.NotEqual(0, input.XInput.Buttons & GamepadDecoder.XBack);

        var simple = new byte[10];
        simple[0] = 0x01; simple[1] = simple[2] = simple[3] = simple[4] = 128; simple[5] = 0x18;   // neutre + carré
        var bt = GamepadDecoder.ParsePlayStation(simple, 10, ControllerKind.DualSense)!;
        Assert.True(bt.Input.Buttons.HasFlag(PadButtons.X));
        Assert.Equal(-1, bt.Input.BatteryPercent);
        Assert.False(bt.Input.Wired);
    }

    [Fact]
    public void PlayStation_UnknownReport_ReturnsNull()
    {
        Assert.Null(GamepadDecoder.ParsePlayStation(new byte[] { 0x30, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, 11, ControllerKind.DualShock4));
    }

    [Fact]
    public void ComboDefinitions_StillAvailable()
    {
        Assert.Equal(0x0030, GamepadComboWatcher.MaskOf("ViewMenu"));
    }
}
