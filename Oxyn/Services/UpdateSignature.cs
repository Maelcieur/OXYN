using System.IO;
using System.Security.Cryptography;

namespace Oxyn.Services;

/// <summary>Résultat de la vérification de la signature d'un installateur.</summary>
public enum SignatureStatus
{
    /// <summary>Signature valide : l'installateur a bien été signé avec la clé privée d'OXYN.</summary>
    Valid,
    /// <summary>Aucune signature fournie avec la release.</summary>
    Missing,
    /// <summary>Signature illisible, ou qui ne correspond pas au fichier (fichier modifié, autre clé).</summary>
    Invalid
}

/// <summary>
/// Signature des mises à jour : ECDSA P-256 / SHA-256, sans certificat Authenticode payant. La clé privée reste sur le PC de
/// publication (Oxyn\Secrets\update-signing.key, hors du dépôt) ; la clé publique est intégrée ici. Le fichier
/// <c>OxynSetup.exe.sig</c> (64 octets r||s en base64) est livré dans OXYN.zip, à côté de OxynSetup.exe
/// (voir Tools\SignRelease.ps1).
/// </summary>
public static class UpdateSignature
{
    /// <summary>Nom du fichier de signature, à côté de l'installateur.</summary>
    public const string FileSuffix = ".sig";

    /// <summary>Clé publique (X puis Y, 64 octets en base64). Changer de clé exige une version installée à la main.</summary>
    public const string PublicKey = "RNA7n67fz5kMn/UFh/SGLmOVjZNsIfHOd5Wl1kkkx76Iqy/5St16v6qdULBBk7hYRTPG2aIrLU5prXq0UOVs/Q==";

    /// <summary>Vérifie la signature (texte base64) d'un fichier. <paramref name="publicKey"/> : clé de test ; par défaut celle d'OXYN.</summary>
    public static SignatureStatus Verify(string filePath, string? signatureText, string? publicKey = null)
    {
        if (string.IsNullOrWhiteSpace(signatureText)) return SignatureStatus.Missing;
        try
        {
            var signature = Convert.FromBase64String(signatureText.Trim());
            if (signature.Length != 64) return SignatureStatus.Invalid;
            var key = Convert.FromBase64String(publicKey ?? PublicKey);
            if (key.Length != 64) return SignatureStatus.Invalid;

            using var ecdsa = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = key[..32], Y = key[32..] }
            });
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hash = SHA256.HashData(stream);
            return ecdsa.VerifyHash(hash, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                ? SignatureStatus.Valid
                : SignatureStatus.Invalid;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return SignatureStatus.Invalid;
        }
    }

    /// <summary>Lit le fichier de signature qui accompagne <paramref name="filePath"/> (« .sig » à côté) ; null s'il n'existe pas.</summary>
    public static string? ReadSibling(string filePath)
    {
        var path = filePath + FileSuffix;
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException) { return null; }
    }
}
