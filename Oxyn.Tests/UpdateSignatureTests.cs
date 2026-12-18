using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Signature des mises à jour : clé de test (jamais la vraie clé), installateur factice.</summary>
public class UpdateSignatureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"oxyn-sig-{Guid.NewGuid():N}");
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _publicKey;

    public UpdateSignatureTests()
    {
        Directory.CreateDirectory(_dir);
        var q = _key.ExportParameters(false).Q;
        _publicKey = Convert.ToBase64String(q.X!.Concat(q.Y!).ToArray());
    }

    public void Dispose()
    {
        _key.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* temporaire */ }
    }

    private string Setup(string content = "installateur factice")
    {
        var path = Path.Combine(_dir, "OxynSetup.exe");
        File.WriteAllText(path, content);
        return path;
    }

    private string Sign(string path, ECDsa? key = null)
        => Convert.ToBase64String((key ?? _key).SignHash(SHA256.HashData(File.ReadAllBytes(path)), DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    [Fact]
    public void Verify_ValidSignature_IsValid()
    {
        var setup = Setup();
        Assert.Equal(SignatureStatus.Valid, UpdateSignature.Verify(setup, Sign(setup), _publicKey));
        Assert.Equal(SignatureStatus.Valid, UpdateSignature.Verify(setup, Sign(setup) + "\r\n", _publicKey)); // saut de ligne final toléré
    }

    [Fact]
    public void Verify_ModifiedFile_IsInvalid()
    {
        var setup = Setup();
        var signature = Sign(setup);
        File.WriteAllText(setup, "installateur factice modifié");
        Assert.Equal(SignatureStatus.Invalid, UpdateSignature.Verify(setup, signature, _publicKey));
    }

    [Fact]
    public void Verify_ForgedSignature_IsInvalid()
    {
        var setup = Setup();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(SignatureStatus.Invalid, UpdateSignature.Verify(setup, Sign(setup, other), _publicKey)); // autre clé privée
        Assert.Equal(SignatureStatus.Invalid, UpdateSignature.Verify(setup, Convert.ToBase64String(new byte[64]), _publicKey));
        Assert.Equal(SignatureStatus.Invalid, UpdateSignature.Verify(setup, "pas du base64 !", _publicKey));
        Assert.Equal(SignatureStatus.Invalid, UpdateSignature.Verify(setup, Convert.ToBase64String(new byte[10]), _publicKey));
    }

    [Fact]
    public void Verify_MissingSignature_IsMissing()
    {
        var setup = Setup();
        Assert.Equal(SignatureStatus.Missing, UpdateSignature.Verify(setup, null, _publicKey));
        Assert.Equal(SignatureStatus.Missing, UpdateSignature.Verify(setup, "  ", _publicKey));
    }

    [Fact]
    public void Verify_SignedWithTestKey_IsRefusedByEmbeddedKey()
    {
        var setup = Setup();
        Assert.Equal(SignatureStatus.Invalid, UpdateSignature.Verify(setup, Sign(setup))); // clé publique d'OXYN par défaut
    }

    private string Zip(string setupName, string? signature)
    {
        var setup = Setup();
        var zipPath = Path.Combine(_dir, "OXYN.zip");
        File.Delete(zipPath);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(setup, "OXYN/" + setupName);
            if (signature is not null)
            {
                var entry = zip.CreateEntry("OXYN/OxynSetup.exe.sig");
                using var writer = new StreamWriter(entry.Open());
                writer.Write(signature);
            }
        }
        File.Delete(setup);
        return zipPath;
    }

    [Fact]
    public void PrepareSetup_ZipWithValidSignature_ExtractsInstaller()
    {
        var reference = Setup();
        var signature = Sign(reference);
        var zip = Zip("OxynSetup.exe", signature);
        var extracted = Path.Combine(_dir, "out");
        Directory.CreateDirectory(extracted);

        var setup = UpdateService.PrepareSetup(zip, extracted, remoteSignature: null, _publicKey);

        Assert.Equal(Path.Combine(extracted, "OxynSetup.exe"), setup);
        Assert.True(File.Exists(setup + ".sig")); // gardée pour la vérification juste avant le lancement
    }

    [Fact]
    public void PrepareSetup_ZipWithoutSignature_Refuses()
    {
        var zip = Zip("OxynSetup.exe", signature: null);
        var extracted = Path.Combine(_dir, "out");
        Directory.CreateDirectory(extracted);

        var ex = Assert.Throws<UpdateSignatureException>(() => UpdateService.PrepareSetup(zip, extracted, null, _publicKey));
        Assert.Equal(SignatureStatus.Missing, ex.Status);
    }

    [Fact]
    public void PrepareSetup_ZipWithForgedSignature_Refuses()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var reference = Setup();
        var zip = Zip("OxynSetup.exe", Sign(reference, other));
        var extracted = Path.Combine(_dir, "out");
        Directory.CreateDirectory(extracted);

        var ex = Assert.Throws<UpdateSignatureException>(() => UpdateService.PrepareSetup(zip, extracted, null, _publicKey));
        Assert.Equal(SignatureStatus.Invalid, ex.Status);
    }

    [Fact]
    public void PrepareSetup_SignaturePublishedSeparately_IsUsed()
    {
        var reference = Setup();
        var signature = Sign(reference);
        var zip = Zip("OxynSetup.exe", signature: null);
        var extracted = Path.Combine(_dir, "out");
        Directory.CreateDirectory(extracted);

        Assert.True(File.Exists(UpdateService.PrepareSetup(zip, extracted, remoteSignature: signature, _publicKey)));
    }

    [Fact]
    public void ParseRelease_ReadsSeparateSignatureAsset_FromGitHubOnly()
    {
        const string download = "https://github.com/Maelcieur/OXYN/releases/download/V2.9.0/";
        static string Asset(string name, string url) => $$"""{"name":"{{name}}","browser_download_url":"{{url}}","size":10}""";
        string Release(string signatureUrl) =>
            $$"""{"tag_name":"V2.9.0","draft":false,"prerelease":false,"assets":[{{Asset("OXYN.zip", download + "OXYN.zip")}},{{Asset("OxynSetup.exe.sig", signatureUrl)}}]}""";

        Assert.Equal(download + "OxynSetup.exe.sig", UpdateService.ParseRelease(Release(download + "OxynSetup.exe.sig"))!.SignatureUrl);
        Assert.Null(UpdateService.ParseRelease(Release("https://exemple.com/OxynSetup.exe.sig"))!.SignatureUrl);
    }

    [Theory]
    [InlineData("https://github.com/Maelcieur/OXYN/releases/download/V2/OXYN.zip", true)]
    [InlineData("https://objects.githubusercontent.com/abc", true)]
    [InlineData("https://release-assets.githubusercontent.com/abc", true)]
    [InlineData("http://objects.githubusercontent.com/abc", false)]
    [InlineData("https://evil.example/OXYN.zip", false)]
    [InlineData("https://github.com.evil.example/OXYN.zip", false)]
    public void TrustedDownloadHost_OnlyGitHub(string url, bool trusted)
        => Assert.Equal(trusted, UpdateService.IsTrustedDownloadHost(new Uri(url)));
}
