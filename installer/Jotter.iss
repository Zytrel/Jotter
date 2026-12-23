; Inno Setup script for the Jotter installer (free tool: https://jrsoftware.org/isinfo.php).
; Built by installer/build-installer.ps1, which passes AppVersion, Configuration (Debug or Release) and SourceDir.
#ifndef AppVersion
  #error AppVersion must be passed with /DAppVersion=... (use installer/build-installer.ps1, which reads version.properties)
#endif
#ifndef Configuration
  #error Configuration must be passed with /DConfiguration=Debug or /DConfiguration=Release (use installer/build-installer.ps1)
#endif
#ifndef SourceDir
  #error SourceDir must be passed with /DSourceDir=... (use installer/build-installer.ps1, which publishes into it)
#endif

[Setup]
AppId={{6C1F4B7E-3A52-4D8B-9E0A-A1B2C3D4E5F6}
AppName=Jotter
AppVersion={#AppVersion}
AppPublisher=Zytrel
DefaultDirName={autopf}\Jotter
DefaultGroupName=Jotter
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
OutputDir=Output
OutputBaseFilename=Jotter-Setup-v{#AppVersion}-{#Configuration}
SetupIconFile=..\Jotter.App\Assets\Jotter.ico
UninstallDisplayIcon={app}\Jotter.App.exe
Compression=lzma2/ultra64
LZMADictionarySize=65536
LZMANumFastBytes=273
LZMAUseSeparateProcess=yes
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.JotterRunning=Jotter is running (possibly in the notification area) and will be closed now.
german.JotterRunning=Jotter läuft noch (eventuell im Infobereich) und wird jetzt beendet.
english.JotterStillRunning=Jotter could not be closed. Exit it (right-click the tray icon, then Exit) and try again.
german.JotterStillRunning=Jotter konnte nicht beendet werden. Beende es (Rechtsklick auf das Tray-Symbol, dann Beenden) und versuche es erneut.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

; Versions before 1.1.4 used CUDA. Its files (about 670 MB) must not stay behind: Whisper.net would find and prefer them.
; Only these names in Jotter's own program folder; settings, models and recordings are elsewhere.
[InstallDelete]
Type: filesandordirs; Name: "{app}\runtimes\cuda"
Type: files; Name: "{app}\ggml-cuda*.dll"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Jotter"; Filename: "{app}\Jotter.App.exe"
Name: "{autodesktop}\Jotter"; Filename: "{app}\Jotter.App.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Jotter.App.exe"; Description: "{cm:LaunchProgram,Jotter}"; Flags: nowait postinstall skipifsilent
; Jotter's own update starts the installer silently with /RESTARTJOTTER and expects the new version to open again afterwards.
Filename: "{app}\Jotter.App.exe"; Flags: nowait; Check: RestartJotterRequested

[Code]
function OpenEvent(dwDesiredAccess: DWORD; bInheritHandle: BOOL; lpName: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(hEvent: THandle): BOOL;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

function RestartJotterRequested(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/RESTARTJOTTER') = 0 then Result := True;
end;

function JotterRunning(): Boolean;
begin
  Result := CheckForMutexes('Jotter.SingleInstance');
end;

procedure WaitForJotterExit(Seconds: Integer);
var
  I: Integer;
begin
  for I := 1 to Seconds * 4 do
  begin
    if not JotterRunning() then exit;
    Sleep(250);
  end;
end;

// The helper with the local models ends with Jotter; one that is left over must not keep its files locked.
procedure EndLocalAI();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Jotter.LocalAI.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// Asks a running Jotter to quit (it finishes cleanly), and ends the process if that does not work: versions before
// Alpha3 do not listen for the request, and closing their window only hides it in the tray.
function CloseJotter(): Boolean;
var
  Handle: THandle;
  ResultCode: Integer;
begin
  Result := True;
  if not JotterRunning() then
  begin
    EndLocalAI();
    exit;
  end;
  if SuppressibleMsgBox(CustomMessage('JotterRunning'), mbInformation, MB_OKCANCEL, IDOK) <> IDOK then
  begin
    Result := False;
    exit;
  end;
  Handle := OpenEvent($0002, False, 'Jotter.Quit');
  if Handle <> 0 then
  begin
    SetEvent(Handle);
    CloseHandle(Handle);
    WaitForJotterExit(30);
  end;
  if JotterRunning() then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Jotter.App.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    WaitForJotterExit(10);
  end;
  EndLocalAI();
  Sleep(500);   // let Windows release the program files
  Result := not JotterRunning();
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if CloseJotter() then Result := '' else Result := CustomMessage('JotterStillRunning');
end;

// Older versions shipped google-client.json next to the exe; the client is now compiled in, and that stale file would shadow it.
// Only the file Jotter itself shipped (it holds the old built-in client id) goes: one the user put there is kept.
procedure CurStepChanged(CurStep: TSetupStep);
var
  ClientFile: String;
  Text: AnsiString;
begin
  if CurStep <> ssInstall then exit;
  ClientFile := ExpandConstant('{app}\google-client.json');
  if FileExists(ClientFile) and LoadStringFromFile(ClientFile, Text) and
     (Pos('256996675323-dgnuc8rjcrrjalhtkap3gdi2qtpu4mqo', String(Text)) > 0) then
    DeleteFile(ClientFile);
end;

function InitializeUninstall(): Boolean;
begin
  Result := CloseJotter();
end;

// Settings, models and logs under %AppData% / %LocalAppData% are kept on uninstall.
