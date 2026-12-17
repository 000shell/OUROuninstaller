; Inno Setup script for OUROuninstaller. Built by tools/build-release.ps1:
;   ISCC /DAppVersion=1.0 /DPublishDir=<published app> /DOutputDir=<out> installer\OUROuninstaller.iss

#ifndef AppVersion
  #error AppVersion is not defined
#endif
#ifndef PublishDir
  #error PublishDir is not defined
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

[Setup]
; Program.GetInstalledRegKey looks for this GUID to know it runs from an installed copy
AppId={{E20112BE-D16C-48DD-B3A2-A819C3B4FB21}
AppName=OUROuninstaller
AppVersion={#AppVersion}
AppVerName=OUROuninstaller {#AppVersion}
AppPublisher=mzeera
AppPublisherURL=https://github.com/000shell/OUROuninstaller
AppSupportURL=https://github.com/000shell/OUROuninstaller/issues
AppUpdatesURL=https://github.com/000shell/OUROuninstaller/releases
DefaultDirName={autopf}\OUROuninstaller
DefaultGroupName=OUROuninstaller
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
OutputDir={#OutputDir}
OutputBaseFilename=OUROuninstaller-{#AppVersion}-setup
SetupIconFile=..\source\BulkCrapUninstaller\Resources\logo.ico
UninstallDisplayIcon={app}\OUROuninstaller.exe
UninstallDisplayName=OUROuninstaller
LicenseFile=..\Licence.txt
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; The app holds this mutex while it runs (EntryPoint.MUTEX_NAME): setup asks to close it first
AppMutex=Global\OURO-singleinstance
CloseApplications=yes
VersionInfoVersion={#AppVersion}
VersionInfoProductName=OUROuninstaller

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\OUROuninstaller"; Filename: "{app}\OUROuninstaller.exe"
Name: "{autodesktop}\OUROuninstaller"; Filename: "{app}\OUROuninstaller.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OUROuninstaller.exe"; Description: "{cm:LaunchProgram,OUROuninstaller}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Files the app writes next to itself: settings, caches and logs
Type: files; Name: "{app}\OUROuninstaller.settings"
Type: files; Name: "{app}\OUROuninstaller.settings.bak"
Type: files; Name: "{app}\*.log"
Type: files; Name: "{app}\*Cache.xml"
Type: dirifempty; Name: "{app}"
