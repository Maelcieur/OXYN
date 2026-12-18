#define MyAppName "OXYN"
#define MyAppVersion "2.9.0"
#define MyAppPublisher "Fenix"
#define MyAppExeName "Oxyn.exe"
; Empreintes du pont des capteurs et du script d'installation, calculées par Tools\MakeBridgeManifest.ps1 (à lancer avant ISCC).
#include "output\BridgeHashes.iss"

[Setup]
AppId={{DAFC493C-D04F-4A9C-8B9A-AED16CD8DF67}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
; Version lue par la mise à jour intégrée d'OXYN (Paramètres > Général).
VersionInfoVersion={#MyAppVersion}
VersionInfoProductVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
; Même AppId que SysDeck (ancien nom) : OXYN remplace l'installation existante, mais dans son propre dossier.
UsePreviousAppDir=no
UsePreviousGroup=no
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
; Installation par utilisateur : aucune élévation admin n'est demandée, ni à
; l'installation ni au lancement (le compte Windows courant est un compte
; standard, pas administrateur).
PrivilegesRequired=lowest
OutputDir=output
OutputBaseFilename=OxynSetup
Compression=lzma2
SolidCompression=yes
SetupIconFile=..\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"; GroupDescription: "Raccourcis :"
Name: "startupicon"; Description: "Lancer OXYN au démarrage de Windows"; GroupDescription: "Options :"; Flags: unchecked
; Décochée par défaut : pilote noyau (PawnIO) et programme lancé avec les droits administrateur à chaque ouverture de session.
Name: "sensors"; Description: "Tous les capteurs : températures, ventilateurs, tensions (installe le pilote PawnIO, demande une autorisation administrateur)"; GroupDescription: "Options :"; Flags: unchecked

[Files]
Source: "..\bin\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Pont des capteurs : copié dans ProgramData et lancé par une tâche planifiée élevée (voir [Code]).
Source: "..\..\Oxyn.SensorBridge\bin\Release\net472\*"; DestDir: "{app}\SensorBridge"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\Tools\InstallSensorBridge.ps1"; DestDir: "{app}\Tools"; Flags: ignoreversion
; Installateur officiel du pilote PawnIO (namazso, signé), lancé en silence par InstallSensorBridge.ps1.
; Sa signature (éditeur namazso) est vérifiée par InstallSensorBridge.ps1 avant exécution.
Source: "PawnIO\PawnIO_setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Tasks: sensors

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Désinstaller {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[InstallDelete]
; Restes de l'ancien nom (SysDeck) : dossier du programme et raccourcis. Les réglages (%AppData%\SysDeck) ne sont
; PAS supprimés : OXYN les déplace lui-même vers %AppData%\Oxyn au premier lancement.
Type: filesandordirs; Name: "{localappdata}\Programs\SysDeck"
Type: filesandordirs; Name: "{userprograms}\SysDeck"
Type: files; Name: "{userdesktop}\SysDeck.lnk"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "SysDeck"; Flags: deletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "OXYN"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: startupicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Lancer {#MyAppName}"; Flags: nowait postinstall skipifsilent
; Mise à jour depuis OXYN (installation silencieuse) : OXYN est relancé tout seul.
Filename: "{app}\{#MyAppExeName}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

; Plus de [UninstallRun] pour le pont des capteurs : la suppression (tâche et dossier élevés) est faite par CurUninstallStepChanged,
; seulement s'il y a quelque chose à supprimer (sinon aucune demande d'administrateur) et en contrôlant le résultat.

[Code]
procedure InstallSensorBridge();
var
  Params, Script: String;
  ResultCode: Integer;
begin
  // Compte de la session (domaine\nom), lu avant l'élévation : élevé, le script pourrait tourner
  // sous un autre compte administrateur.
  Script := ExpandConstant('{app}\Tools\InstallSensorBridge.ps1');
  // Le script s'exécute avec les droits administrateur depuis un dossier modifiable par l'utilisateur : son empreinte, connue de
  // l'installateur à la fabrication, est contrôlée juste avant. Le script contrôle à son tour le pont (-Expected) et PawnIO.
  if not SameText(GetSHA256OfFile(Script), '{#BridgeScriptHash}') then
  begin
    MsgBox('Le script d''installation des capteurs a été modifié depuis la fabrication de l''installateur : le pont des capteurs n''est pas installé.' + #13#10 +
      'OXYN fonctionne quand même, sans la température du processeur ni les capteurs de la carte mère.', mbError, MB_OK);
    Exit;
  end;

  Params := '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + Script + '" -User "' +
    ExpandConstant('{%USERDOMAIN}\{%USERNAME}') + '" -Source "' +
    ExpandConstant('{app}\SensorBridge') + '" -PawnIO "' +
    ExpandConstant('{tmp}\PawnIO_setup.exe') + '" -Expected "{#BridgeExpected}"';

  if not ShellExec('runas', 'powershell.exe', Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    MsgBox('Le pont des capteurs n''a pas été installé : l''autorisation administrateur a été refusée.' + #13#10 +
      'OXYN fonctionne quand même, sans la température du processeur ni les capteurs de la carte mère ; ' +
      'relancez l''installation pour réessayer.', mbError, MB_OK)
  else if ResultCode = 10 then
    MsgBox('Le pilote PawnIO n''est pas installé : la signature de son installateur est invalide. Le pont des capteurs n''est pas installé.' + #13#10 +
      '(détails : C:\ProgramData\Oxyn\install-sensors.log)', mbError, MB_OK)
  else if ResultCode = 11 then
    MsgBox('Les fichiers du pont des capteurs ne correspondent pas à ceux de l''installateur : ils ne sont pas installés.' + #13#10 +
      '(détails : C:\ProgramData\Oxyn\install-sensors.log)', mbError, MB_OK)
  else if ResultCode = 12 then
    MsgBox('Le pilote PawnIO n''a pas pu être installé : le pont des capteurs n''est pas installé.' + #13#10 +
      '(détails : C:\ProgramData\Oxyn\install-sensors.log)', mbError, MB_OK)
  else if ResultCode <> 0 then
    MsgBox('Le pont des capteurs n''a pas pu être installé (erreur ' + IntToStr(ResultCode) + ').' + #13#10 +
      'OXYN fonctionne quand même, sans la température du processeur ni les capteurs de la carte mère ; ' +
      'relancez l''installation pour réessayer (détails : C:\ProgramData\Oxyn\install-sensors.log).',
      mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Pas pendant une mise à jour silencieuse : elle demanderait une autorisation administrateur sans prévenir.
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('sensors') and not WizardSilent then
    InstallSensorBridge();
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  // Ferme toute instance en cours avant de copier les fichiers, pour éviter
  // une erreur de fichier verrouillé si OXYN tourne déjà.
  Exec('taskkill.exe', '/IM {#MyAppExeName} /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/IM SysDeck.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);   // ancien nom
  Result := '';
end;

// ---------- Désinstallation ----------

function BridgeTaskExists(Name: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\schtasks.exe'), '/Query /TN ' + Name, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
    and (ResultCode = 0);
end;

// Le pont des capteurs existe-t-il ? (tâche élevée, ancienne tâche de température, ou dossier de ProgramData)
function BridgeInstalled(): Boolean;
begin
  Result := BridgeTaskExists('OXYN-SensorBridge') or BridgeTaskExists('OXYN-CpuTempBridge')
    or DirExists('C:\ProgramData\Oxyn\SensorBridge');
end;

procedure RemoveSensorBridge();
var
  ResultCode: Integer;
begin
  // Création élevée, donc suppression élevée : une seule demande d'autorisation, et seulement s'il y a quelque chose à supprimer.
  if not BridgeInstalled() then Exit;
  if not ShellExec('runas', ExpandConstant('{cmd}'),
       '/c schtasks /End /TN OXYN-SensorBridge & taskkill /IM Oxyn.SensorBridge.exe /F & schtasks /Delete /TN OXYN-SensorBridge /F & ' +
       'schtasks /Delete /TN OXYN-CpuTempBridge /F & rmdir /s /q "C:\ProgramData\Oxyn\SensorBridge"',
       '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    MsgBox('L''autorisation administrateur a été refusée : le pont des capteurs d''OXYN est resté installé ' +
      '(tâche planifiée « OXYN-SensorBridge » lancée à chaque ouverture de session avec les droits les plus élevés).' + #13#10 + #13#10 +
      'Pour le supprimer : ouvrez un terminal en administrateur et tapez  schtasks /Delete /TN OXYN-SensorBridge /F  ' +
      'puis supprimez le dossier C:\ProgramData\Oxyn\SensorBridge.', mbError, MB_OK)
  else if BridgeTaskExists('OXYN-SensorBridge') then
    MsgBox('La tâche « OXYN-SensorBridge » n''a pas pu être supprimée. Supprimez-la en administrateur : schtasks /Delete /TN OXYN-SensorBridge /F',
      mbError, MB_OK);
  // Le pilote PawnIO reste installé : d'autres logiciels peuvent s'en servir (désinstallable à part).
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir, LegacyDir: String;
begin
  if CurUninstallStep = usUninstall then
    RemoveSensorBridge();

  if CurUninstallStep = usPostUninstall then
  begin
    // Données de l'utilisateur (réglages, jetons chiffrés, profils, journaux) : gardées par défaut, supprimées sur demande.
    DataDir := ExpandConstant('{userappdata}\Oxyn');
    LegacyDir := ExpandConstant('{userappdata}\SysDeck');
    if (DirExists(DataDir) or DirExists(LegacyDir)) and not UninstallSilent then
      if MsgBox('Supprimer aussi tes données OXYN (réglages, profils, jetons de connexion, journaux) ?' + #13#10 + #13#10 +
           DataDir + #13#10 + 'Si tu réinstalles OXYN plus tard, tu les retrouveras en répondant Non.',
           mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
        DelTree(LegacyDir, True, True, True);
      end;
  end;
end;
