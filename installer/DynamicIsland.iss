; One for Windows — installer (Inno Setup 6).
;
;   dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true -o publish/DynamicIsland
;   iscc /DAppVer=1.2.1 installer\DynamicIsland.iss          -> dist\DynamicIsland-1.2.1-setup.exe
;
; Per-user install (no admin rights), Start-menu entry, optional desktop icon and autostart,
; a proper entry in Windows "Installed apps", and an uninstaller that also removes the Claude Code
; hooks and autostart, and offers to delete settings, notes and chat logins.

#ifndef AppVer
  #define AppVer "1.3.0"
#endif
; a beta ("2.3.0-beta.1"): /DAppNum=2.3.0 gives Windows the numbers it wants for the file version
#ifndef AppNum
  #define AppNum AppVer
#endif

[Setup]
AppId={{0383B8E8-8E52-41AF-9655-83F580EF93E0}
AppName=One
AppVersion={#AppVer}
AppVerName=One {#AppVer}
AppPublisher=uvi0n
AppPublisherURL=https://github.com/uvi0n
; AppSupportURL and AppUpdatesURL are set when a verified uvi0n release channel opens.
VersionInfoVersion={#AppNum}
DefaultDirName={localappdata}\Programs\One
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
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
en.DeleteData=Also delete your settings, notes and chat logins?
ru.DeleteData=Удалить также настройки, заметки и вход в чаты?
uk.DeleteData=Видалити також налаштування, нотатки та вхід у чати?
es.DeleteData=¿Eliminar también los ajustes, las notas y las sesiones de chat?
de.DeleteData=Auch Einstellungen, Notizen und Chat-Anmeldungen löschen?
pt.DeleteData=Excluir também configurações, notas e logins dos chats?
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
Source: "..\publish\DynamicIsland\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\One"; Filename: "{app}\DynamicIsland.exe"
Name: "{autodesktop}\One"; Filename: "{app}\DynamicIsland.exe"; Tasks: desktopicon

[Registry]
; same value the app's own "Start with Windows" switch uses, so both stay in sync
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "uvi0n.One"; \
  ValueData: """{app}\DynamicIsland.exe"""; Tasks: autostart; Flags: uninsdeletevalue

; No legacy Atoll files or shortcuts are removed.
; [InstallDelete]
; shortcuts from before the rename
; Legacy Start-menu shortcut preserved.
; Legacy Desktop shortcut preserved.

[Run]
Filename: "{app}\DynamicIsland.exe"; Description: "{cm:LaunchProgram,One}"; Flags: nowait postinstall skipifsilent
; auto-update (setup.exe /SILENT /RELAUNCH=1): start the new version straight away
Filename: "{app}\DynamicIsland.exe"; Flags: nowait; Check: ShouldRelaunch

[UninstallRun]
; the app removes its Claude Code hooks and autostart entry itself
Filename: "{app}\DynamicIsland.exe"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "Cleanup"

; Inno removes its own tracked files. Leave unrelated user files in the install directory alone.

[Code]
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

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
    if MsgBox(CustomMessage('DeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{userappdata}\One'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\One'), True, True, True);
    end;
end;
