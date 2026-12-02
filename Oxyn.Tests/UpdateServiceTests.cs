using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

public class UpdateServiceTests
{
    private const string Download = "https://github.com/Maelcieur/OXYN/releases/download/V2.6.0/";

    private static string Release(string tag, string assets, bool prerelease = false) =>
        $$"""{"tag_name":"{{tag}}","draft":false,"prerelease":{{(prerelease ? "true" : "false")}},"published_at":"2026-12-01T10:00:00Z","assets":[{{assets}}]}""";

    private static string Asset(string name, string url, long size = 100, string? digest = null) =>
        $$"""{"name":"{{name}}","browser_download_url":"{{url}}","size":{{size}}{{(digest is null ? "" : $",\"digest\":\"{digest}\"")}}}""";

    [Fact]
    public void ParseRelease_ReadsVersionZipAndDigest()
    {
        var u = UpdateService.ParseRelease(Release("V2.6.0", Asset("OXYN.zip", Download + "OXYN.zip", 1234, "sha256:ABCDEF")));
        Assert.NotNull(u);
        Assert.Equal(new Version(2, 6, 0), u!.Version);
        Assert.Equal("OXYN.zip", u.AssetName);
        Assert.Equal(1234, u.Size);
        Assert.Equal("ABCDEF", u.Sha256);
    }

    [Fact]
    public void ParseRelease_PrefersZip_ThenSetup()
    {
        var both = Release("V2.6.0", Asset(UpdateService.SetupName, Download + UpdateService.SetupName) + "," + Asset("OXYN.zip", Download + "OXYN.zip"));
        Assert.Equal("OXYN.zip", UpdateService.ParseRelease(both)!.AssetName);
        var setupOnly = Release("V2.6.0", Asset(UpdateService.SetupName, Download + UpdateService.SetupName));
        Assert.Equal(UpdateService.SetupName, UpdateService.ParseRelease(setupOnly)!.AssetName);
    }

    [Fact]
    public void ParseRelease_RejectsForeignUrls_Prereleases_AndMissingAssets()
    {
        Assert.Null(UpdateService.ParseRelease(Release("V2.6.0", Asset("OXYN.zip", "https://exemple.com/OXYN.zip"))));
        Assert.Null(UpdateService.ParseRelease(Release("V2.6.0", Asset("OXYN.zip", "http://github.com/Maelcieur/OXYN/releases/download/V2.6.0/OXYN.zip"))));
        Assert.Null(UpdateService.ParseRelease(Release("V2.6.0", Asset("OXYN.zip", "https://github.com/autre/OXYN/releases/download/V2.6.0/OXYN.zip"))));
        Assert.Null(UpdateService.ParseRelease(Release("V2.6.0", Asset("OXYN.zip", Download + "OXYN.zip"), prerelease: true)));
        Assert.Null(UpdateService.ParseRelease(Release("V2.6.0", "")));
        Assert.Null(UpdateService.ParseRelease(Release("pas-une-version", Asset("OXYN.zip", Download + "OXYN.zip"))));
    }

    [Fact]
    public void IsNewer_ComparesVersions()
    {
        var u = UpdateService.ParseRelease(Release("V2.6.0", Asset("OXYN.zip", Download + "OXYN.zip")))!;
        Assert.True(UpdateService.IsNewer(u, new Version(2, 5, 0)));
        Assert.False(UpdateService.IsNewer(u, new Version(2, 6, 0)));
        Assert.False(UpdateService.IsNewer(u, new Version(2, 6, 0, 0)));
        Assert.False(UpdateService.IsNewer(u, new Version(3, 0, 0)));
    }

    [Theory]
    [InlineData("V2.5.0", 2, 5, 0)]
    [InlineData("v2.5", 2, 5, 0)]
    [InlineData("2.5.1.0", 2, 5, 1)]
    public void TryParse_ReadsTags(string tag, int major, int minor, int build)
    {
        Assert.True(UpdateService.TryParse(tag, out var v));
        Assert.Equal(new Version(major, minor, build), v);
    }
}
