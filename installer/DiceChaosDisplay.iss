; Inno Setup 6 installer script for Dice Chaos Display (Windows x64)
; Builds DiceChaosDisplay-<tag>-setup.exe alongside the portable ZIP archive.

#ifndef MyAppVersion
  #define MyAppVersion "1.1.0-beta.3"
#endif
#ifndef MyAsmVersion
  #define MyAsmVersion "1.1.0.0"
#endif
#ifndef MyAppTag
  #define MyAppTag "v1.1.0-beta.3"
#endif
#ifndef MyPublishDir
  #define MyPublishDir "..\publish\DiceChaosDisplay-v1.1.0-beta.3-win-x64"
#endif
#ifndef MyOutputDir
  #define MyOutputDir "..\Releases"
#endif

[Setup]
; Stable GUID (double opening '{{', single closing '}' per Inno Setup syntax)
AppId={{8E4C7D2B-4A19-4F3B-9C6E-2D5A8B1F3E74}
AppName=Dice Chaos Display
AppVersion={#MyAppVersion}
AppVerName=Dice Chaos Display {#MyAppVersion}
VersionInfoVersion={#MyAsmVersion}
AppPublisher=Dice Chaos
AppPublisherURL=https://dicechaos.com
AppSupportURL=https://github.com/dicechaos/DiceChaosDisplay/issues
AppUpdatesURL=https://github.com/dicechaos/DiceChaosDisplay/releases
DefaultDirName={autopf}\Dice Chaos Display
DefaultGroupName=Dice Chaos Display
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
SetupIconFile=..\Assets\AppIcon.ico
UninstallDisplayIcon={app}\DiceChaosDisplay.exe
OutputDir={#MyOutputDir}
OutputBaseFilename=DiceChaosDisplay-{#MyAppTag}-setup
; Default to per-user install (%LocalAppData%\Programs\Dice Chaos Display) so future in-app self-updates need zero UAC,
; while still allowing power users to choose "Install for all users" in Program Files.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
#if VER >= 0x06030000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#else
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
#endif
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "assoc_dicechaos"; Description: "Associate .dicechaos campaign files with Dice Chaos Display"; GroupDescription: "File associations:"
Name: "assoc_dcvtt"; Description: "Associate .dcvtt multi-floor battlemap bundles with Dice Chaos Display"; GroupDescription: "File associations:"

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Dice Chaos Display"; Filename: "{app}\DiceChaosDisplay.exe"
Name: "{autodesktop}\Dice Chaos Display"; Filename: "{app}\DiceChaosDisplay.exe"; Tasks: desktopicon

[Registry]
; .dicechaos Campaign Files (HKA targets HKCU for per-user installs, HKLM for all-users installs)
Root: HKA; Subkey: "Software\Classes\.dicechaos"; ValueType: string; ValueName: ""; ValueData: "DiceChaosDisplay.Campaign"; Flags: uninsdeletevalue; Tasks: assoc_dicechaos
Root: HKA; Subkey: "Software\Classes\DiceChaosDisplay.Campaign"; ValueType: string; ValueName: ""; ValueData: "Dice Chaos Display Campaign"; Flags: uninsdeletekey; Tasks: assoc_dicechaos
Root: HKA; Subkey: "Software\Classes\DiceChaosDisplay.Campaign\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\DiceChaosDisplay.exe,0"; Tasks: assoc_dicechaos
Root: HKA; Subkey: "Software\Classes\DiceChaosDisplay.Campaign\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\DiceChaosDisplay.exe"" ""%1"""; Tasks: assoc_dicechaos

; .dcvtt Multi-Floor Battlemap Bundles
Root: HKA; Subkey: "Software\Classes\.dcvtt"; ValueType: string; ValueName: ""; ValueData: "DiceChaosDisplay.DcvttBundle"; Flags: uninsdeletevalue; Tasks: assoc_dcvtt
Root: HKA; Subkey: "Software\Classes\DiceChaosDisplay.DcvttBundle"; ValueType: string; ValueName: ""; ValueData: "Dice Chaos Multi-Floor Battlemap (.dcvtt)"; Flags: uninsdeletekey; Tasks: assoc_dcvtt
Root: HKA; Subkey: "Software\Classes\DiceChaosDisplay.DcvttBundle\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\DiceChaosDisplay.exe,0"; Tasks: assoc_dcvtt
Root: HKA; Subkey: "Software\Classes\DiceChaosDisplay.DcvttBundle\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\DiceChaosDisplay.exe"" ""%1"""; Tasks: assoc_dcvtt

[Run]
Filename: "{app}\DiceChaosDisplay.exe"; Description: "{cm:LaunchProgram,Dice Chaos Display}"; Flags: nowait postinstall skipifsilent
