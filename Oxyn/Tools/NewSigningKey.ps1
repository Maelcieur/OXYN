# Génère la paire de clés ECDSA P-256 qui signe les mises à jour d'OXYN (une seule fois, sur le PC de publication).
#   - clé PRIVÉE : Oxyn\Secrets\update-signing.key (dossier exclu de git ; à sauvegarder hors du dépôt, JAMAIS à publier) ;
#   - clé PUBLIQUE : affichée à l'écran (64 octets X||Y en base64) à coller dans UpdateSignature.PublicKey (Services\UpdateSignature.cs).
# Changer de clé = les versions déjà installées refusent les mises à jour signées avec la nouvelle : à ne faire qu'en cas
# de fuite, en publiant alors une version installée à la main (nouvel installateur) qui embarque la nouvelle clé publique.
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\Secrets\update-signing.key'),
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$Out = [IO.Path]::GetFullPath($Out)
if ((Test-Path $Out) -and -not $Force) { throw "La clé existe déjà ($Out). Ajoute -Force pour la remplacer (déconseillé : voir l'en-tête)." }
New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null

$parameters = New-Object System.Security.Cryptography.CngKeyCreationParameters
$parameters.ExportPolicy = [System.Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
$parameters.KeyUsage = [System.Security.Cryptography.CngKeyUsages]::Signing
$key = [System.Security.Cryptography.CngKey]::Create([System.Security.Cryptography.CngAlgorithm]::ECDsaP256, $null, $parameters)
try {
    $private = $key.Export([System.Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
    $public = $key.Export([System.Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
}
finally { $key.Dispose() }

# Écrit sans BOM ni saut de ligne superflu ; seule la clé publique est affichée.
[IO.File]::WriteAllText($Out, [Convert]::ToBase64String($private), (New-Object System.Text.UTF8Encoding($false)))
$xy = $public[8..71]   # BCRYPT_ECCKEY_BLOB : 4 octets de magie, 4 de taille, puis X (32) et Y (32)
Write-Host "Clé privée écrite dans $Out (à sauvegarder, à ne jamais publier)."
Write-Host 'Clé publique (à coller dans UpdateSignature.PublicKey) :'
Write-Host ([Convert]::ToBase64String([byte[]]$xy))
