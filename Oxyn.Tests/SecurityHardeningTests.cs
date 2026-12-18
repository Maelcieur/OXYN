using System.IO;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Oxyn.Infrastructure;
using Oxyn.Plugins;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Plugins : permissions, empreinte, approbation, environnement ; catalogue : hôtes et empreinte.</summary>
public class PluginApprovalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"oxyn-plugin-sec-{Guid.NewGuid():N}");

    public PluginApprovalTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "plugin.exe"), "x");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const string Manifest = """
        { "Id": "com.moi.test", "Name": "Test", "Version": "1", "Author": "Moi", "CodePath": "plugin.exe",
          "Permissions": [ "Network", "files", "network", "bizarre" ],
          "Actions": [ { "Id": "com.moi.test.go", "Name": "Go" } ] }
        """;

    [Fact]
    public void Permissions_AreReadNormalizedAndDeduplicated()
    {
        var m = PluginManifest.Parse(Manifest, _dir);
        Assert.True(m.PermissionsDeclared);
        Assert.Equal(new[] { "network", "files", "bizarre" }, m.Permissions);
        var text = PluginPermissions.ConfirmationText(new PluginInstallRequest(m, null));
        Assert.Contains("Internet", text);
        Assert.Contains("Autre : bizarre", text);
    }

    [Fact]
    public void ManifestWithoutPermissions_IsMarkedUndeclared()
    {
        var m = PluginManifest.Parse(Manifest.Replace("\"Permissions\": [ \"Network\", \"files\", \"network\", \"bizarre\" ],", ""), _dir);
        Assert.False(m.PermissionsDeclared);
        Assert.Contains("aucune permission", PluginPermissions.ConfirmationText(new PluginInstallRequest(m, null)));
    }

    [Fact]
    public void Update_NeedsConfirmation_OnlyWhenAuthorOrPermissionsChange()
    {
        var m = PluginManifest.Parse(Manifest, _dir);
        var same = new PluginApproval { Author = "Moi", Permissions = new() { "files", "network", "bizarre" } };
        Assert.False(new PluginInstallRequest(m, same).NeedsConfirmation);
        Assert.True(new PluginInstallRequest(m, null).NeedsConfirmation);
        Assert.True(new PluginInstallRequest(m, new PluginApproval { Author = "Autre", Permissions = same.Permissions }).AuthorChanged);
        Assert.True(new PluginInstallRequest(m, new PluginApproval { Author = "Moi", Permissions = new() { "files" } }).PermissionsChanged);
    }

    [Fact]
    public void Fingerprint_ChangesWithCode_NotWithData()
    {
        File.WriteAllText(Path.Combine(_dir, "manifest.json"), Manifest);
        var before = PluginFingerprint.Compute(_dir);
        File.WriteAllText(Path.Combine(_dir, "data.txt"), "cache");
        File.WriteAllText(Path.Combine(_dir, "image.png"), "png");
        Assert.Equal(before, PluginFingerprint.Compute(_dir));   // données écrites par le plugin : ignorées
        File.WriteAllText(Path.Combine(_dir, "evil.js"), "boom");
        var withCode = PluginFingerprint.Compute(_dir);
        Assert.NotEqual(before, withCode);
        File.WriteAllText(Path.Combine(_dir, "plugin.exe"), "y");
        Assert.NotEqual(withCode, PluginFingerprint.Compute(_dir));
    }

    [Fact]
    public void Environment_DropsSecretsAndOxynVariables()
    {
        var env = new Dictionary<string, string?>
        {
            ["PATH"] = "x", ["GITHUB_TOKEN"] = "s", ["My_Password"] = "s", ["OXYN_DATA_DIR"] = "d", ["SYSDECK_X"] = "d", ["TEMP"] = "t"
        };
        PluginEnvironment.Scrub(env);
        Assert.Equal(new[] { "PATH", "TEMP" }, env.Keys.OrderBy(k => k));
    }

    [Fact]
    public void Catalog_OnlyGitHubDownloads_AndDigestIsRead()
    {
        Assert.True(PluginCatalog.IsTrustedDownloadUrl("https://github.com/a/b/releases/download/v1/p.oxynplugin"));
        Assert.False(PluginCatalog.IsTrustedDownloadUrl("https://exemple.com/a/b/releases/download/v1/p.oxynplugin"));
        Assert.False(PluginCatalog.IsTrustedDownloadUrl("http://github.com/a/b/releases/download/v1/p.oxynplugin"));
        Assert.False(PluginCatalog.IsTrustedDownloadUrl("https://github.com/a/b/archive/main.zip"));
        var release = PluginCatalog.ParseRelease("""{"tag_name":"v1","assets":[{"name":"a.oxynplugin","browser_download_url":"https://x/s","digest":"sha256:ABC"}]}""")!;
        Assert.Equal("ABC", release.Sha256);
    }

    [Fact]
    public async Task Download_RefusesForeignHost()
    {
        var release = new CatalogRelease("v1", "a.oxynplugin", "https://exemple.com/a.oxynplugin", 10);
        await Assert.ThrowsAsync<CatalogException>(() => PluginCatalog.DownloadAsync(release, CancellationToken.None));
    }
}

/// <summary>Fichiers JSON illisibles : copies limitées à 3, dernière copie valide restaurable.</summary>
public class JsonFileRecoveryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"oxyn-json-{Guid.NewGuid():N}");

    public JsonFileRecoveryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class Data { public int N { get; set; } }

    [Fact]
    public void CorruptCopies_AreLimitedToThree()
    {
        var path = Path.Combine(_dir, "a.json");
        for (var i = 1; i <= 6; i++)
            File.WriteAllText(Path.Combine(_dir, $"a.corrupt-2026010{i}-000000.json"), "x");
        JsonFile.PruneCorruptCopies(path);
        var left = Directory.GetFiles(_dir, "a.corrupt-*.json").Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.Equal(3, left.Count);
        Assert.Equal("a.corrupt-20260106-000000.json", left[^1]);
    }

    [Fact]
    public void LastValidCopy_IsOfferedThenRestored()
    {
        var path = Path.Combine(_dir, "b.json");
        File.WriteAllText(path, "{\"N\":7}");
        Assert.Equal(7, JsonFile.Load(path, () => new Data()).N);          // lecture réussie : copie .bak
        File.WriteAllText(path, "{ pas du json");
        Assert.Equal(0, JsonFile.Load(path, () => new Data()).N);          // illisible : valeurs par défaut
        Assert.Contains(JsonFile.CorruptedThisSession, c => c.Path == path);
        var pending = JsonFile.PendingRestore(path);
        Assert.NotNull(pending);

        Assert.True(JsonFile.Restore(path));
        Assert.Contains("\"N\":7", File.ReadAllText(path));
        Assert.Null(JsonFile.PendingRestore(path));
        Assert.False(JsonFile.Save(path, new Data { N = 1 }));              // protégé : l'arrêt ne l'écrase pas
    }

    [Fact]
    public void DiscardRestore_RemovesPendingCopy()
    {
        var path = Path.Combine(_dir, "c.json");
        File.WriteAllText(path, "{\"N\":1}");
        JsonFile.Load(path, () => new Data());
        File.WriteAllText(path, "???");
        JsonFile.Load(path, () => new Data());
        Assert.NotNull(JsonFile.PendingRestore(path));
        JsonFile.DiscardRestore(path);
        Assert.Null(JsonFile.PendingRestore(path));
    }
}

public class StartupAndReportTests : IDisposable
{
    private readonly string _key = @"Software\OxynTests\" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(@"Software\OxynTests", throwOnMissingSubKey: false);

    [Fact]
    public void Startup_WritesAndRemovesRunValue()
    {
        var service = new StartupService(_key, @"C:\Program Files\OXYN\Oxyn.exe");
        Assert.False(service.IsEnabled);
        Assert.True(service.SetEnabled(true));
        Assert.True(service.IsEnabled);
        using (var key = Registry.CurrentUser.OpenSubKey(_key))
            Assert.Equal("\"C:\\Program Files\\OXYN\\Oxyn.exe\"", key!.GetValue(StartupService.ValueName));
        Assert.True(service.SetEnabled(false));
        Assert.False(service.IsEnabled);
    }

    [Fact]
    public void CrashReport_HasVersionStackAndLastLines_WithoutUserProfile()
    {
        var log = Path.Combine(Path.GetTempPath(), $"oxyn-log-{Guid.NewGuid():N}.log");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        File.WriteAllLines(log, Enumerable.Range(1, 300).Select(i => $"ligne {i} {profile}"));
        try
        {
            var report = CrashReport.Build(new InvalidOperationException("boum"), "test", log);
            Assert.Contains("boum", report);
            Assert.Contains("ligne 300", report);
            Assert.DoesNotContain("ligne 100 ", report);   // seulement les 200 dernières
            Assert.DoesNotContain(profile, report);
            Assert.Contains("%USERPROFILE%", report);
        }
        finally { File.Delete(log); }
    }

    [Fact]
    public void ObsHost_LocalDetection()
    {
        Assert.True(ObsService.IsLocalHost("127.0.0.1"));
        Assert.True(ObsService.IsLocalHost("localhost"));
        Assert.True(ObsService.IsLocalHost("::1"));
        Assert.False(ObsService.IsLocalHost("192.168.1.20"));
        Assert.False(ObsService.IsLocalHost("pc-salon"));
    }

    [Fact]
    public void ClaudeToken_NotReadWithoutConsent()
    {
        ClaudeUsageService.ConsentProvider = null;
        Assert.False(ClaudeUsageService.ConsentGiven);
        ClaudeUsageService.ConsentProvider = () => true;
        Assert.True(ClaudeUsageService.ConsentGiven);
        ClaudeUsageService.ConsentProvider = null;
    }

    [Fact]
    public void Defaults_AreConservative()
    {
        Assert.False(new SearchBarSettings().Suggestions);
        Assert.False(new PrivacySettings().AllowClaudeToken);
        Assert.False(new PrivacySettings().FirstRunDone);
        Assert.DoesNotContain("moderator:read:followers", TwitchService.Scopes.Split(' '));
    }
}
