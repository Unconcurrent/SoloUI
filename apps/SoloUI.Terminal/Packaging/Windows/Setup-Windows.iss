#ifndef ReleaseMedia
  #error Set ReleaseMedia to the paired SoloTerm Windows ZIP.
#endif
#ifndef ReleaseVersion
  #error Set ReleaseVersion to the SoloTerm product version.
#endif

[Setup]
AppId=SoloUI.SoloTerm.Setup
AppName=Sologub's Terminal
AppVersion={#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}
VersionInfoProductVersion={#ReleaseVersion}
VersionInfoProductName=SoloTerm
SetupArchitecture=x64
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
DefaultDirName={commonpf}\Sologub's Terminal
CreateAppDir=no
Uninstallable=no
PrivilegesRequired=admin
DisableDirPage=yes
DisableProgramGroupPage=yes
CloseApplications=no
RestartApplications=no
OutputBaseFilename=SoloTerm-Setup-x64
WizardStyle=modern

[Files]
Source: "{#ReleaseMedia}"; DestDir: "{tmp}"; DestName: "soloterm-win-x64.zip"; Flags: dontcopy
Source: "Setup-Install.ps1"; DestDir: "{tmp}"; Flags: dontcopy

[Code]
function NativePowerShell: String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  ResultFile: String;
  Failure: TArrayOfString;
  Index: Integer;
begin
  ExtractTemporaryFile('soloterm-win-x64.zip');
  ExtractTemporaryFile('Setup-Install.ps1');
  ResultFile := ExpandConstant('{tmp}\soloterm-install-result.txt');
  if not Exec(NativePowerShell, '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\Setup-Install.ps1') + '" -Archive "' +
    ExpandConstant('{tmp}\soloterm-win-x64.zip') + '" -ResultFile "' + ResultFile + '"',
    ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then begin
    Result := 'Could not start Windows PowerShell. ' + SysErrorMessage(Code);
    exit;
  end;
  if Code = 0 then begin
    Result := '';
    exit;
  end;
  if LoadStringsFromFile(ResultFile, Failure) and (GetArrayLength(Failure) > 0) then begin
    Result := Failure[0];
    for Index := 1 to GetArrayLength(Failure) - 1 do
      Result := Result + #13#10 + Failure[Index];
  end else
    Result := Format('SoloTerm setup stopped with exit code %d.', [Code]);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Command: String;
  Notices: TArrayOfString;
  Index: Integer;
  Message: String;
begin
  if CurStep <> ssPostInstall then
    exit;
  { The picker is per-user; hand it back to the user who opened Setup. }
  Command := '$ErrorActionPreference=''Stop''; ' +
    '$active=(Get-ItemProperty -LiteralPath ''HKLM:\Software\SoloUI\SoloTerm'').Installation[0]; ' +
    '& (Join-Path $active ''Install-Windows.ps1'') -Operation RefreshPicker';
  if not ExecAsOriginalUser(NativePowerShell, '-NoLogo -NoProfile -ExecutionPolicy Bypass -Command "' +
    Command + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    SuppressibleMsgBox('SoloTerm was installed. Enable its default-terminal picker in SoloTerm Settings.', mbInformation, MB_OK, IDOK);
  if LoadStringsFromFile(ExpandConstant('{tmp}\soloterm-install-result.txt'), Notices) and (GetArrayLength(Notices) > 0) then begin
    Message := 'SoloTerm was installed. Setup reported:';
    for Index := 0 to GetArrayLength(Notices) - 1 do
      Message := Message + #13#10 + Notices[Index];
    Log(Message);
    SuppressibleMsgBox(Message, mbInformation, MB_OK, IDOK);
  end;
end;
