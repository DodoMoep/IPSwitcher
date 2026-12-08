; Installer for IPSwitcher. Compiled by Build-Release.ps1, which passes the values defined here as /D options.
#ifndef AppVersion
  #error Use Build-Release.ps1 to create the installer.
#endif

#if Architecture == "arm64"
  #define Allowed "arm64"
#else
  #define Allowed "x64compatible"
#endif

[Setup]
; Never change the ID: it connects updates and the uninstaller with existing installations.
AppId={{6E0B8C52-6C0B-4F0E-9F43-2A1C6D7E5B90}
AppName=IPSwitcher
AppVersion={#AppVersion}
AppVerName=IPSwitcher {#AppVersion}
VersionInfoVersion={#NumericVersion}
DefaultDirName={autopf}\IPSwitcher
DefaultGroupName=IPSwitcher
DisableProgramGroupPage=yes
; Only a folder that normal users cannot write to protects the elevated helper. See docs/SECURITY.md.
PrivilegesRequired=admin
ArchitecturesAllowed={#Allowed}
ArchitecturesInstallIn64BitMode={#Allowed}
MinVersion=10.0.22000
OutputDir={#OutputDir}
OutputBaseFilename=IPSwitcher-Setup-v{#AppVersion}-{#Architecture}
SetupIconFile=..\src\IPSwitcher.App\Assets\IPSwitcher.ico
UninstallDisplayIcon={app}\IPSwitcher.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
; The autostart entry below belongs to the user who runs the uninstaller.
UsedUserAreasWarning=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

; Used up to 1.1.0-rc.2. The library may not be redistributed, and an update would leave it behind.
[InstallDelete]
Type: files; Name: "{app}\microsoft.management.infrastructure*.dll"
Type: files; Name: "{app}\Microsoft.Windows.SDK.NET.dll"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\IPSwitcher"; Filename: "{app}\IPSwitcher.exe"
Name: "{autodesktop}\IPSwitcher"; Filename: "{app}\IPSwitcher.exe"; Tasks: desktopicon

[Registry]
; The app creates this value itself if the user wants it. The installer only makes sure that it disappears again.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "IPSwitcher"; Flags: dontcreatekey uninsdeletevalue

[Run]
; Not elevated: the app asks for administrator rights only when it changes something.
Filename: "{app}\IPSwitcher.exe"; Description: "{cm:LaunchProgram,IPSwitcher}"; Flags: nowait postinstall skipifsilent runasoriginaluser
