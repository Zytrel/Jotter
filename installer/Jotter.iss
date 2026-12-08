; Inno Setup script for the Jotter installer (free tool: https://jrsoftware.org/isinfo.php).
; Built by installer/build-installer.ps1, which passes AppVersion, Configuration (Debug or Release) and SourceDir.
#ifndef AppVersion
  #define AppVersion "1.0.0-Alpha3"
#endif
#ifndef Configuration
  #error Configuration must be passed with /DConfiguration=Debug or /DConfiguration=Release (use installer/build-installer.ps1)
#endif
#ifndef SourceDir
  #define SourceDir "..\out-installer"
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
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Jotter"; Filename: "{app}\Jotter.App.exe"
Name: "{autodesktop}\Jotter"; Filename: "{app}\Jotter.App.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Jotter.App.exe"; Description: "{cm:LaunchProgram,Jotter}"; Flags: nowait postinstall skipifsilent

; Settings, models and logs under %AppData% / %LocalAppData% are kept on uninstall.
