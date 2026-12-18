# Prépare l'installateur : calcule les empreintes SHA-256 du pont des capteurs et de InstallSensorBridge.ps1 et les écrit dans
# Oxyn\installer\output\BridgeHashes.iss (inclus par Oxyn.iss). L'installateur les contrôle avant d'installer le pont avec les
# droits administrateur : un pont ou un script modifié après la fabrication est refusé.
# À lancer APRÈS « dotnet build Oxyn.SensorBridge -c Release » et AVANT ISCC (le script d'installation est aussi à relancer
# si InstallSensorBridge.ps1 ou le pont ont changé).
param(
    [string]$BridgeDir = (Join-Path $PSScriptRoot '..\..\Oxyn.SensorBridge\bin\Release\net472'),
    [string]$Script = (Join-Path $PSScriptRoot 'InstallSensorBridge.ps1'),
    [string]$Out = (Join-Path $PSScriptRoot '..\installer\output\BridgeHashes.iss')
)

$ErrorActionPreference = 'Stop'
$BridgeDir = (Resolve-Path -LiteralPath $BridgeDir).Path.TrimEnd('\')
$Script = (Resolve-Path -LiteralPath $Script).Path
$Out = [IO.Path]::GetFullPath($Out)

# Mêmes fichiers que ceux copiés par l'installateur (sans les .pdb), chemins relatifs avec des « / ».
$items = foreach ($file in Get-ChildItem -LiteralPath $BridgeDir -Recurse -File | Where-Object { $_.Extension -ne '.pdb' } | Sort-Object FullName) {
    $relative = $file.FullName.Substring($BridgeDir.Length + 1).Replace('\', '/')
    '{0}:{1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash, $relative
}
if (-not $items) { throw "Aucun fichier dans $BridgeDir : compile d'abord le pont (dotnet build Oxyn.SensorBridge -c Release)." }
$scriptHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $Script).Hash.ToLowerInvariant()

New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null
$content = @(
    '; Généré par Tools\MakeBridgeManifest.ps1 : ne pas modifier à la main.',
    ('#define BridgeExpected "{0}"' -f ($items -join ';')),
    ('#define BridgeScriptHash "{0}"' -f $scriptHash)
) -join "`r`n"
[IO.File]::WriteAllText($Out, $content + "`r`n", (New-Object System.Text.UTF8Encoding($true)))
Write-Host "$(@($items).Count) fichier(s) du pont + script : empreintes écrites dans $Out"
