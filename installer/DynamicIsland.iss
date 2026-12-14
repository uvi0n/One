; One for Windows — installer (Inno Setup 6).
;
;   dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true -o publish/DynamicIsland
;   iscc /DAppVer=1.2.1 installer\DynamicIsland.iss          -> dist\DynamicIsland-1.2.1-setup.exe
;
; Per-user install (no admin rights), Start-menu entry, optional desktop icon and autostart,
; a proper entry in Windows "Installed apps". One leaves user data and shared hooks intact on uninstall.

#ifndef AppVer
  #define AppVer "1.3.0"
#endif
; a beta ("2.3.0-beta.1"): /DAppNum=2.3.0 gives Windows the numbers it wants for the file version
#ifndef AppNum
  #define AppNum AppVer
#endif
#ifndef PublishRoot
  #define PublishRoot "..\publish\DynamicIsland"
#endif
#ifndef OutputRoot
  #define OutputRoot "..\dist"
#endif

[Setup]
AppId={{034B325A-B53B-4855-8245-2904531A2BF6}
AppName=One
AppVersion={#AppVer}
AppVerName=One {#AppVer}
AppPublisher=uvi0n
AppPublisherURL=https://github.com/uvi0n
; AppSupportURL and AppUpdatesURL are set when a verified uvi0n release channel opens.
VersionInfoVersion={#AppNum}
DefaultDirName={localappdata}\Programs\uvi0n.One
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputRoot}
OutputBaseFilename=One-{#AppVer}-setup
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\DynamicIsland.exe
UninstallDisplayName=One
WizardStyle=modern
WizardImageFile=wizard.bmp
WizardSmallImageFile=wizard-small.bmp
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto
; The packaging pipeline sets this to the aggregate notices of the exact bundled payload.
; A normal update retains previously granted opt-ins; no system services are enabled here.
#ifdef DependencyNotices
InfoBeforeFile={#DependencyNotices}
#endif
LicenseFile=..\LICENSE

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
en.AutoStart=Start One with Windows
ru.AutoStart=Запускать One вместе с Windows
uk.AutoStart=Запускати One разом із Windows
es.AutoStart=Iniciar One con Windows
de.AutoStart=One mit Windows starten
pt.AutoStart=Iniciar o One com o Windows
en.Extras=Extras:
ru.Extras=Дополнительно:
uk.Extras=Додатково:
es.Extras=Extras:
de.Extras=Extras:
pt.Extras=Extras:

[Tasks]
Name: "autostart"; Description: "{cm:AutoStart}"; GroupDescription: "{cm:Extras}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:Extras}"; Flags: unchecked

[Files]
Source: "{#PublishRoot}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\One"; Filename: "{app}\DynamicIsland.exe"
Name: "{autodesktop}\One"; Filename: "{app}\DynamicIsland.exe"; Tasks: desktopicon

[Registry]
; same value the app's own "Start with Windows" switch uses, so both stay in sync
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "uvi0n.One"; \
  ValueData: """{app}\DynamicIsland.exe"""; Tasks: autostart; Check: ShouldSetAutostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\DynamicIsland.exe"; Description: "{cm:LaunchProgram,One}"; Flags: nowait postinstall skipifsilent
; auto-update (setup.exe /SILENT /RELAUNCH=1): start the new version straight away
Filename: "{app}\DynamicIsland.exe"; Flags: nowait; Check: ShouldRelaunch

; Uninstall only setup-owned files/links and the One Run value; retain profiles and shared hooks.

[Code]
var
  ExistingOneInstall: Boolean;

procedure InitializeWizard();
begin
  ExistingOneInstall := GetPreviousData('OneInstall', '') = '1';
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'OneInstall', '1');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Target: String;
begin
  Result := '';
  Target := RemoveBackslashUnlessRoot(ExpandFileName(ExpandConstant('{app}')));
  { Never overwrite legacy Atoll, even if the user or a stale updater passed /DIR. }
  if CompareText(Target, RemoveBackslashUnlessRoot(ExpandFileName(ExpandConstant('{localappdata}\Programs\DynamicIsland')))) = 0 then
    Result := 'This folder belongs to the previous Atoll application. Choose a separate folder for One.'
  else if FileExists(AddBackslash(Target) + 'DynamicIsland.exe') and not ExistingOneInstall then
    Result := 'One did not create this installation. Choose an empty folder.';
end;

function ShouldSetAutostart(): Boolean;
begin
  { A silent upgrade must not re-enable a choice that was changed from within One. }
  Result := not WizardSilent or not ExistingOneInstall or
    RegValueExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'uvi0n.One');
end;
function ShouldRelaunch(): Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

{ Setup uses Restart Manager for files it is actually replacing. Uninstall must
  never terminate an unrelated portable copy by executable name. }
function InitializeUninstall(): Boolean;
var
  Attempt: Integer;
begin
  for Attempt := 1 to 12 do
  begin
    if not CheckForMutexes('uvi0n.One.SingleInstance') then
    begin
      Result := True;
      Exit;
    end;
    Sleep(250);
  end;
  if not UninstallSilent then
    MsgBox('Close One before uninstalling.', mbInformation, MB_OK);
  Result := False;
end;
