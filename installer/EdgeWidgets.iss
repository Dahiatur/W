#ifndef MyAppVersion
  #define MyAppVersion "0.13.0"
#endif
#ifndef SelfContained
  #define SelfContained "0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\framework-dependent"
#endif

#if SelfContained == "1"
  #define MySuffix "-self-contained"
#else
  #define MySuffix ""
#endif

[Setup]
AppId={{8E6B2D41-5C93-4E7B-9A41-2F7D3E91C0A4}
AppName=EdgeWidgets
AppVersion={#MyAppVersion}
AppPublisher=EdgeWidgets
DefaultDirName={autopf}\EdgeWidgets
DefaultGroupName=EdgeWidgets
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=EdgeWidgets-Setup-{#MyAppVersion}{#MySuffix}
SetupIconFile=..\src\EdgeWidgets.App\Assets\EdgeWidgets.ico
UninstallDisplayIcon={app}\EdgeWidgets.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
CloseApplicationsFilter=EdgeWidgets.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\extension\*"; DestDir: "{app}\extension"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[UninstallDelete]
Type: files; Name: "{localappdata}\EdgeWidgets\bridge\com.edgewidgets.bridge.json"
Type: dirifempty; Name: "{localappdata}\EdgeWidgets\bridge"
Type: dirifempty; Name: "{localappdata}\EdgeWidgets"

[Icons]
Name: "{autoprograms}\EdgeWidgets"; Filename: "{app}\EdgeWidgets.exe"

[Run]
Filename: "{app}\EdgeWidgets.exe"; Description: "Launch EdgeWidgets"; Flags: nowait postinstall skipifsilent
; One-click updates from the app run the installer with /SILENT /restart=1 and quit; this starts the new version.
Filename: "{app}\EdgeWidgets.exe"; Flags: nowait; Check: RestartRequested

[Code]
function RestartRequested(): Boolean;
begin
  Result := ExpandConstant('{param:restart|0}') = '1';
end;

#if SelfContained != "1"
function IsDotNet10DesktopInstalled(): Boolean;
var
  Names: TArrayOfString;
  FindRec: TFindRec;
  I: Integer;
begin
  Result := False;
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    FindClose(FindRec);
    Result := True;
    Exit;
  end;
  if RegGetValueNames(HKLM, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Copy(Names[I], 1, 3) = '10.' then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
  if RegGetSubkeyNames(HKLM, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Copy(Names[I], 1, 3) = '10.' then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function InitializeSetup(): Boolean;
var
  ErrCode: Integer;
begin
  Result := True;
  if not WizardSilent() and not IsDotNet10DesktopInstalled() then
  begin
    if MsgBox('EdgeWidgets requires the .NET 10 Windows Desktop Runtime (x64), which was not detected.' + #13#10 + #13#10 +
              'Open the Microsoft download page now?', mbConfirmation, MB_YESNO) = IDYES then
    begin
      ShellExec('open', 'https://dotnet.microsoft.com/en-us/download/dotnet/10.0', '', '', SW_SHOW, ewNoWait, ErrCode);
    end;
  end;
end;
#endif

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RunVal: String;
  InstalledExe: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EdgeWidgets', RunVal) then
    begin
      InstalledExe := '"' + ExpandConstant('{app}\EdgeWidgets.exe') + '"';
      if (CompareText(RunVal, InstalledExe) = 0) or (CompareText(RunVal, ExpandConstant('{app}\EdgeWidgets.exe')) = 0) then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EdgeWidgets');
    end;
    // The companion extension's native messaging host registration (written by the manager).
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Edge\NativeMessagingHosts\com.edgewidgets.bridge');
  end;
end;

function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
  ExePath: String;
begin
  Result := True;
  ExePath := ExpandConstant('{app}\EdgeWidgets.exe');
  if FileExists(ExePath) then
    Exec(ExePath, '--close-widgets --install-dir "' + ExpandConstant('{app}') + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
