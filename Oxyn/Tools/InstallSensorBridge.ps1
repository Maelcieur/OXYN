# Installe (ou met à jour) le pont des capteurs d'OXYN. Lancé par l'installateur avec élévation (une seule demande UAC) :
#   1. copie l'installateur de PawnIO dans un dossier réservé aux administrateurs, vérifie SA SIGNATURE (Authenticode valide,
#      éditeur namazso) puis l'exécute en silence : pilote nécessaire pour lire processeur, carte mère et mémoire ;
#   2. supprime l'ancien pont de température (tâche OXYN-CpuTempBridge / SysDeck-CpuTempBridge, script PowerShell) ;
#   3. copie le pont (Oxyn.SensorBridge.exe) dans un dossier de travail réservé aux administrateurs, VÉRIFIE ses empreintes SHA-256
#      (celles que l'installateur a calculées à sa fabrication : -Expected), puis le copie dans C:\ProgramData\Oxyn\SensorBridge ;
#   4. crée la tâche planifiée « OXYN-SensorBridge » (à l'ouverture de session, privilèges les plus élevés) et la démarre.
# Codes de sortie : 0 réussi ; 10 signature de PawnIO invalide ; 11 empreintes du pont différentes (fichiers modifiés) ; 12 PawnIO
# n'a pas pu s'installer ; 1 autre erreur.
param(
    # Compte qui ouvre la session (DOMAINE\nom), transmis par l'installateur non élevé : une fois élevé,
    # le script pourrait tourner sous un autre compte administrateur.
    [Parameter(Mandatory)][string]$User,
    # Dossier contenant Oxyn.SensorBridge.exe et ses bibliothèques.
    [Parameter(Mandatory)][string]$Source,
    # Installateur officiel de PawnIO (PawnIO_setup.exe).
    [Parameter(Mandatory)][string]$PawnIO,
    # Empreintes attendues des fichiers du pont, calculées à la fabrication de l'installateur : « SHA256:chemin/relatif;… ».
    [Parameter(Mandatory)][string]$Expected
)

$ErrorActionPreference = 'Stop'
trap { try { Add-Content -Path 'C:\ProgramData\Oxyn\install-sensors.log' -Value ('{0:yyyy-MM-dd HH:mm:ss} ERREUR : {1}' -f (Get-Date), $_) -Encoding UTF8 } catch { }; exit 1 }
$taskName = 'OXYN-SensorBridge'
$dir = 'C:\ProgramData\Oxyn'
$bridgeDir = Join-Path $dir 'SensorBridge'
$exe = Join-Path $bridgeDir 'Oxyn.SensorBridge.exe'
$log = Join-Path $dir 'install-sensors.log'

function Write-InstallLog([string]$message) {
    try { Add-Content -Path $log -Value ('{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $message) -Encoding UTF8 } catch { }
}

New-Item -ItemType Directory -Force -Path $dir | Out-Null

# Arrêt avec un code précis : l'installateur affiche le message qui correspond.
function Stop-Install([int]$code, [string]$message) {
    Write-InstallLog "ÉCHEC : $message"
    exit $code
}

# Dossier de travail réservé aux administrateurs : ce qui y est copié ne peut plus être remplacé par l'utilisateur
# entre la vérification et l'exécution ou la copie.
function New-ProtectedFolder([string]$path) {
    Remove-Item -Path $path -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $path | Out-Null
    & icacls.exe $path /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /Q | Out-Null
}

# Vrai si le dossier contient exactement les fichiers attendus (empreintes SHA-256 ; .pdb ignorés).
function Test-Files([string]$folder, [string]$expectedList) {
    $expected = @{}
    foreach ($item in $expectedList.Split(';', [StringSplitOptions]::RemoveEmptyEntries)) {
        $colon = $item.IndexOf(':')
        if ($colon -ne 64) { return $false }
        $expected[$item.Substring($colon + 1).Replace('/', '\').ToLowerInvariant()] = $item.Substring(0, 64).ToUpperInvariant()
    }
    if ($expected.Count -eq 0) { return $false }
    $root = (Resolve-Path -LiteralPath $folder).Path.TrimEnd('\')
    $seen = @{}
    foreach ($file in Get-ChildItem -LiteralPath $folder -Recurse -File -Force) {
        $relative = $file.FullName.Substring($root.Length + 1).ToLowerInvariant()
        if ($relative.EndsWith('.pdb')) { continue }
        if (-not $expected.ContainsKey($relative)) { Write-InstallLog "Fichier inattendu : $relative"; return $false }
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $file.FullName).Hash -ne $expected[$relative]) { Write-InstallLog "Empreinte différente : $relative"; return $false }
        $seen[$relative] = $true
    }
    foreach ($name in $expected.Keys) {
        if (-not $seen.ContainsKey($name)) { Write-InstallLog "Fichier manquant : $name"; return $false }
    }
    return $true
}

# 1. PawnIO : installé (ou mis à jour) en premier. L'installateur officiel l'inscrit dans Windows, condition pour que
#    LibreHardwareMonitor l'utilise (le pilote seul, sans inscription, donne des températures à 0).
$staging = Join-Path $dir '.staging'
New-ProtectedFolder $staging
$pawnCopy = Join-Path $staging 'PawnIO_setup.exe'
Copy-Item -LiteralPath $PawnIO -Destination $pawnCopy -Force
$signature = Get-AuthenticodeSignature -FilePath $pawnCopy
if ($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Subject -notmatch 'CN=namazso') {
    Remove-Item -Path $staging -Recurse -Force -ErrorAction SilentlyContinue
    Stop-Install 10 "Signature de PawnIO_setup.exe refusée (statut : $($signature.Status), éditeur : $($signature.SignerCertificate.Subject))."
}
$p = Start-Process -FilePath $pawnCopy -ArgumentList '-install', '-silent' -Wait -PassThru
# Registre 64 bits même si ce script tourne dans le PowerShell 32 bits (lancé par l'installateur).
$hklm = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
$registered = $null -ne $hklm.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO')
# Code 183 : PawnIO déjà installé dans cette version.
Write-InstallLog "PawnIO : installateur terminé (code $($p.ExitCode)), inscrit : $registered."
if (-not $registered -and $p.ExitCode -ne 0 -and $p.ExitCode -ne 183) {
    Remove-Item -Path $staging -Recurse -Force -ErrorAction SilentlyContinue
    Stop-Install 12 "PawnIO n'a pas pu être installé (code $($p.ExitCode))."
}
Remove-Item -Path $staging -Recurse -Force -ErrorAction SilentlyContinue

# Le dossier contient un programme exécuté avec les privilèges élevés : réservé aux administrateurs (un compte standard qui
# l'aurait créé avant l'installation ne doit plus pouvoir le remplacer). Les utilisateurs gardent la lecture. Le compte de la
# tâche n'a que le strict nécessaire pour écrire ses fichiers de résultat (sensors.json, journal) : créer des fichiers dans le
# dossier (WD) et modifier ceux qu'il y crée (M, héritage aux FICHIERS seulement) ; aucun droit sur les sous-dossiers,
# donc aucun sur SensorBridge où se trouve le programme.
& icacls.exe $dir /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
& icacls.exe $dir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' "${User}:(RX,WD)" "${User}:(OI)(IO)M" /Q | Out-Null
& icacls.exe "$dir\*" /reset /T /C /Q 2>$null | Out-Null
# Le pont lui-même : seuls les administrateurs et SYSTEM peuvent le modifier (pas même le compte de la session).
New-Item -ItemType Directory -Force -Path $bridgeDir | Out-Null
& icacls.exe $bridgeDir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' /Q | Out-Null

# 2. Ancien pont de température (PowerShell + outil AMD Ryzen Master), y compris celui d'avant le renommage (SysDeck).
foreach ($old in 'OXYN-CpuTempBridge', 'SysDeck-CpuTempBridge') {
    if (Get-ScheduledTask -TaskName $old -ErrorAction SilentlyContinue) {
        Stop-ScheduledTask -TaskName $old -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $old -Confirm:$false -ErrorAction SilentlyContinue
        Write-InstallLog "Ancienne tâche supprimée : $old."
    }
}
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -like '*CpuTempBridge.ps1*' -and $_.CommandLine -notlike '*InstallSensorBridge.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Remove-Item -Path (Join-Path $dir 'CpuTempBridge.ps1'), (Join-Path $dir 'bridge-test.txt'), (Join-Path $dir 'cputemp-bridge.log'), (Join-Path $dir 'cputemp-bridge.log.old') -Force -ErrorAction SilentlyContinue
Get-ChildItem -Path $dir -Filter 'cputemp*.tmp' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'C:\ProgramData\SysDeck' -Recurse -Force -ErrorAction SilentlyContinue

# 3. Pont précédent arrêté avant de remplacer ses fichiers (sinon ils sont verrouillés).
Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
Get-Process -Name 'Oxyn.SensorBridge' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
# Le pont est d'abord copié dans le dossier réservé aux administrateurs, puis vérifié : le dossier source (celui du programme,
# modifiable par l'utilisateur) ne peut plus être changé entre la vérification et la copie finale.
New-ProtectedFolder $staging
& robocopy.exe $Source $staging /MIR /NJH /NJS /NP /NFL /NDL /XF *.pdb | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copie du pont des capteurs impossible (robocopy $LASTEXITCODE)." }
if (-not (Test-Files $staging $Expected)) {
    Remove-Item -Path $staging -Recurse -Force -ErrorAction SilentlyContinue
    Stop-Install 11 'Les fichiers du pont des capteurs ne correspondent pas à ceux de l''installateur (modifiés ?) : installation refusée.'
}
& robocopy.exe $staging $bridgeDir /MIR /NJH /NJS /NP /NFL /NDL /XF *.pdb | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copie du pont des capteurs impossible (robocopy $LASTEXITCODE)." }
Remove-Item -Path $staging -Recurse -Force -ErrorAction SilentlyContinue

# 4. Tâche planifiée : à l'ouverture de session, élevée, sans limite de durée, une seule instance, y compris sur batterie.
$action = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $bridgeDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $User
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -Hidden
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal `
    -Settings $settings -Force | Out-Null

# Démarrage immédiat : les capteurs sont disponibles sans attendre la prochaine ouverture de session.
Start-ScheduledTask -TaskName $taskName
Write-InstallLog "Pont des capteurs installé ($exe) et démarré."
