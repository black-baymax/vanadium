#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef Variant
  #define Variant "full"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\out\stage"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\out\packages"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "Vanadium-" + AppVersion + "-windows-" + Arch + "-" + Variant + "-setup"
#endif

[Setup]
AppId={{3BF2A2A3-46A4-48A0-967C-8C45EDF46B70}
AppName=Vanadium
AppVersion={#AppVersion}
AppVerName=Vanadium {#AppVersion} ({#Variant})
AppPublisher=black-baymax
AppPublisherURL=https://black-baymax.github.io/vanadium/
AppSupportURL=https://github.com/black-baymax/vanadium/issues
AppUpdatesURL=https://github.com/black-baymax/vanadium/releases
DefaultDirName={autopf}\Vanadium
DefaultGroupName=Vanadium
AllowNoIcons=yes
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=yes
SetupIconFile=vanadium.ico
UninstallDisplayIcon={app}\Vanadium.exe
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Vanadium"; Filename: "{app}\Vanadium.exe"
Name: "{group}\{cm:UninstallProgram,Vanadium}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Vanadium"; Filename: "{app}\Vanadium.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Vanadium.exe"; Parameters: "--after-update"; Description: "{cm:LaunchProgram,Vanadium}"; Flags: nowait postinstall
