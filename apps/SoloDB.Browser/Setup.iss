#define Product "SoloDB Browser"
#define Host "SoloDB.Browser.exe"
#define Running "SoloDB.Browser.Windows.Running"

[Setup]
AppId=SoloDB.Browser
AppName={#Product}
AppVersion={#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}
VersionInfoProductName={#Product}
DefaultDirName={autopf}\{#Product}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=yes
SetupIconFile=solodb-browser.ico
#if Ver >= EncodeVer(7,0,0)
SetupArchitecture=x64
#endif
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
DisableProgramGroupPage=yes
DisableDirPage=auto
WizardStyle=modern
UninstallDisplayIcon={app}\{#Host}
AppMutex={code:RunningMutex}
SetupMutex=SoloDB.Browser.Windows.Setup
CloseApplications=no
RestartApplications=no
OutputBaseFilename=SoloDB-Browser-Setup-x64
Compression=lzma2/fast
SolidCompression=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#Product}"; Filename: "{app}\{#Host}"
Name: "{autodesktop}\{#Product}"; Filename: "{app}\{#Host}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Host}"; Description: "Open {#Product}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\SoloDB.Browser.Updates\*.setup.exe"
Type: files; Name: "{app}\SoloDB.Browser.Updates\*.partial"
Type: files; Name: "{app}\SoloDB.Browser.Updates\*.ready.json"
Type: files; Name: "{app}\SoloDB.Browser.Updates\pending.txt"
Type: dirifempty; Name: "{app}\SoloDB.Browser.Updates"

[Code]
function RunningMutex(Param: String): String;
begin
  Result := '{#Running}';
  if IsAdminInstallMode then Result := 'Global\' + Result;
end;

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

function InitializeSetup: Boolean;
var
  Attempt: Integer;
begin
  Result := True;
  if IsUpdate then begin
    { The last window has completed its close checks. Wait for process teardown. }
    for Attempt := 1 to 100 do begin
      if not CheckForMutexes(RunningMutex('')) then exit;
      Sleep(100);
    end;
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  InstalledHi, InstalledLo, NewHi, NewLo: Cardinal;
begin
  Result := '';
  if GetVersionNumbers(ExpandConstant('{app}\{#Host}'), InstalledHi, InstalledLo) then begin
    if not GetVersionNumbers(ExpandConstant('{srcexe}'), NewHi, NewLo) then
      Result := 'Setup has no product version.'
    else if (InstalledHi > NewHi) or ((InstalledHi = NewHi) and
        ((InstalledLo > NewLo) or (IsUpdate and (InstalledLo = NewLo)))) then
      Result := 'SoloDB Browser already has this version or a newer one.';
  end else if IsUpdate then
    Result := 'The previous SoloDB Browser installation could not be found.';
end;
