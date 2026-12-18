# Signe l'installateur d'une release OXYN et prépare OXYN.zip (signature incluse). À lancer APRÈS ISCC, AVANT la publication.
#   .\Oxyn\Tools\SignRelease.ps1                      -> OxynSetup.exe.sig + OXYN.zip dans Oxyn\installer\output
# Signature : ECDSA P-256 / SHA-256 avec Oxyn\Secrets\update-signing.key (créée par NewSigningKey.ps1). La clé publique
# correspondante est dans Services\UpdateSignature.cs : OXYN refuse d'installer en silence une mise à jour dont la
# signature (OxynSetup.exe.sig, à côté de OxynSetup.exe dans OXYN.zip) est absente ou fausse.
# Le zip est écrit avec des « / » dans les noms d'entrée (ne pas le refaire avec Compress-Archive de PowerShell 5.1).
param(
    [string]$Setup = (Join-Path $PSScriptRoot '..\installer\output\OxynSetup.exe'),
    [string]$KeyFile = (Join-Path $PSScriptRoot '..\Secrets\update-signing.key'),
    # Fichiers ajoutés au zip avec l'installateur (README du zip).
    [string[]]$Extra = @(),
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$Setup = [IO.Path]::GetFullPath($Setup)
$KeyFile = [IO.Path]::GetFullPath($KeyFile)
if (-not (Test-Path $Setup)) { throw "Installateur introuvable : $Setup (lance d'abord ISCC)." }
if (-not (Test-Path $KeyFile)) { throw "Clé de signature introuvable : $KeyFile (créée par NewSigningKey.ps1)." }

$privateBlob = [Convert]::FromBase64String(([IO.File]::ReadAllText($KeyFile)).Trim())
$key = [System.Security.Cryptography.CngKey]::Import($privateBlob, [System.Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
$ecdsa = New-Object System.Security.Cryptography.ECDsaCng($key)
try {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($Setup)
    try { $hash = $sha.ComputeHash($stream) } finally { $stream.Dispose() }
    $signature = $ecdsa.SignHash($hash)   # 64 octets : r || s
    if ($signature.Length -ne 64) { throw "Signature inattendue ($($signature.Length) octets)." }
    if (-not $ecdsa.VerifyHash($hash, $signature)) { throw 'La signature produite ne se vérifie pas avec la clé.' }
}
finally { $ecdsa.Dispose(); $key.Dispose() }

$sigPath = $Setup + '.sig'
[IO.File]::WriteAllText($sigPath, [Convert]::ToBase64String($signature), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Signature écrite : $sigPath"
Write-Host ("SHA-256 de l'installateur : " + [BitConverter]::ToString($hash).Replace('-', ''))

if ($NoZip) { return }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath = Join-Path (Split-Path $Setup) 'OXYN.zip'
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
$files = @($Setup, $sigPath) + @($Extra)
# README du zip déjà présents à côté de l'installateur.
foreach ($name in 'README.txt', 'README_FR.txt') {
    $candidate = Join-Path (Split-Path $Setup) $name
    if ((Test-Path $candidate) -and ($files -notcontains $candidate)) { $files += $candidate }
}
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file, 'OXYN/' + [IO.Path]::GetFileName($file), [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $zip.Dispose() }
Write-Host "Archive écrite : $zipPath (à publier comme asset de la release, avec le tag de la version)."
