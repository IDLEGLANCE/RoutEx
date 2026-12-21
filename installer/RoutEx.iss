; RoutEx Installer (Inno Setup 6)
; Built with build-installer.ps1, which also passes the version from the project file (/DAppVersion=YY.MM.N).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

#define AppName "RoutEx"
#define AppExe  "RoutEx.exe"

[Setup]
; Unique ID: it allows updates over an existing installation. Never change it.
AppId={{24992165-D2FF-45E2-8040-7B2B7D1E1286}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#AppVersion}.0
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Per user only, without administrator rights and without a choice between current user and all users.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=Output
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\RoutEx\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra
SolidCompression=yes
; Forced dark wizard in the RoutEx night-violet colors (independent of the Windows theme).
WizardStyle=modern dark
WizardBackColor=#0E0B14
WizardImageBackColor=#0E0B14
WizardSmallImageBackColor=#0E0B14
; RoutEx logo: small top right on every page, large on the finish page.
WizardImageFile=assets\large-164.png,assets\large-192.png,assets\large-246.png,assets\large-328.png
WizardSmallImageFile=assets\small-58.png,assets\small-72.png,assets\small-87.png,assets\small-116.png
; If RoutEx is running (also in the tray), it is closed for the update and started again afterwards.
CloseApplications=yes
RestartApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; The autostart entry of the app is removed on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "{#AppName}"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  ModePage: TInputOptionWizardPage;
  UninstallExe: String;
  Finished: Boolean;

// Closes a running copy (also one in the tray) so that its files can be replaced or removed.
procedure StopApp;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp;
  Result := '';
end;

// Finds the uninstaller of an existing installation (same GUID as AppId above).
function FindInstalledUninstaller(var Path: String): Boolean;
var
  Key: String;
begin
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{24992165-D2FF-45E2-8040-7B2B7D1E1286}_is1';
  Result := RegQueryStringValue(HKCU, Key, 'UninstallString', Path)
    or RegQueryStringValue(HKLM, Key, 'UninstallString', Path);
  if Result then
  begin
    Path := RemoveQuotes(Path);
    Result := FileExists(Path);
  end;
end;

// First wizard page when {#AppName} is already installed: update, or uninstall with or without its data.
procedure InitializeWizard;
begin
  if FindInstalledUninstaller(UninstallExe) then
  begin
    ModePage := CreateInputOptionPage(wpWelcome, '{#AppName} is already installed',
      'What do you want to do?', 'Choose an action, then click Next.', True, False);
    ModePage.Add('Update {#AppName} to version {#AppVersion}');
    ModePage.Add('Uninstall {#AppName} and delete all data (settings and saved devices)');
    ModePage.SelectedValueIndex := 0;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
  Parameters: String;
begin
  Result := True;
  if (ModePage <> nil) and (CurPageID = ModePage.ID) and (ModePage.SelectedValueIndex > 0) then
  begin
    if MsgBox('This permanently deletes your {#AppName} settings and saved devices. Continue?',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then
    begin
      Result := False;
      Exit;
    end;
    StopApp;
    Parameters := '/SILENT /DELETEDATA=1';
    // The uninstaller copies itself and carries on alone, so do not wait for it.
    Exec(UninstallExe, Parameters, '', SW_SHOWNORMAL, ewNoWait, Code);
    Finished := True;
    Result := False;
    WizardForm.Close;
  end;
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if Finished then
  begin
    Cancel := True;
    Confirm := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DeleteData: Boolean;
  I: Integer;
begin
  if CurUninstallStep = usUninstall then
    StopApp;
  if CurUninstallStep = usPostUninstall then
  begin
    DeleteData := ExpandConstant('{param:DELETEDATA|0}') = '1';
    if (not DeleteData) and (not UninstallSilent) then
      DeleteData := MsgBox('Also delete your {#AppName} settings?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    if DeleteData then
    begin
      // Retry briefly: a virus scanner or the exiting app may still hold a file for a moment.
      for I := 1 to 10 do
      begin
        if DelTree(ExpandConstant('{localappdata}\{#AppName}'), True, True, True) then Break;
        Sleep(300);
      end;
    end;
  end;
end;