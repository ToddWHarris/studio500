; Copyright (c) Bartlow Enterprises Ltd.
; Studio 500 Windows installer (Inno Setup 6). Installs the release layout made by dev/package-release.sh:
;   Studio500.Launcher.exe, Logic\, Emulator\, Server\, View\ (when the package has it)
; Machine Sim and Setup are modes of Logic (Studio500.Desktop.exe --machine-sim / --admin), so there is no Sim folder;
; the Machine Sim shortcut starts Logic\Studio500.Desktop.exe --machine-sim.
;
; Build (Windows, Inno Setup 6 installed), from this folder:
;   ISCC.exe /DAppVersion=2026.12.8 /DStageDir=C:\path\to\Studio500-2026.12.8-win-x64 studio500.iss
; or run dev/package-release.sh first: it writes studio500-version.iss (AppVersion and StageDir) beside the archives;
; copy it next to this script and run ISCC.exe studio500.iss.
;
; Uninstall removes only the files this installer copied. It never deletes the user's settings or data:
; %APPDATA%\Studio500, %LOCALAPPDATA%\Studio500, %USERPROFILE%\Bartlow\Projects and anything else the apps write.
; Do not add [UninstallDelete] entries for those folders.
;
; Signing: the installer and the apps are not signed yet, so Windows SmartScreen shows "Windows protected your PC"
; (More info > Run anyway) when the downloaded setup .exe is run, and again for each unsigned app the first time it
; is started from a downloaded zip. To sign later, see the SignTool lines in [Setup] below.

#ifndef AppVersion
  #if FileExists(AddBackslash(SourcePath) + "studio500-version.iss")
    #include "studio500-version.iss"
  #endif
#endif
#ifndef AppVersion
  #error AppVersion is not set. Pass /DAppVersion=... or put the studio500-version.iss from dev/package-release.sh beside this script.
#endif
#ifndef StageDir
  #define StageDir AddBackslash(SourcePath) + "..\..\..\release-staging\stage\Studio500-" + AppVersion + "-win-x64"
#endif
#if !FileExists(AddBackslash(StageDir) + "Studio500.Launcher.exe")
  #error StageDir does not hold Studio500.Launcher.exe. Run dev/package-release.sh --keep-stage, or pass /DStageDir=...
#endif
#define RepoRoot AddBackslash(SourcePath) + "..\..\.."
#define IconDir AddBackslash(SourcePath) + "..\icons"

[Setup]
; Fixed AppId: keep it the same in every release so upgrades replace the old install.
AppId={{7EB64347-4880-4EEB-9D13-7C0388BFDC6B}
AppName=Studio 500
AppVersion={#AppVersion}
AppVerName=Studio 500 {#AppVersion}
AppPublisher=Bartlow Enterprises Ltd.
AppCopyright=Copyright (c) Bartlow Enterprises Ltd.
VersionInfoCompany=Bartlow Enterprises Ltd.
VersionInfoProductName=Studio 500
; Per-user install by default (no admin rights); the dialog offers "Install for all users" (needs admin).
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsedUserAreasWarning=no
; {autopf} is %LOCALAPPDATA%\Programs for a per-user install and Program Files for all users.
DefaultDirName={autopf}\Studio500
DefaultGroupName=Studio 500
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
SetupIconFile={#RepoRoot}\src\Studio500.Launcher\Assets\studio500-launcher.ico
UninstallDisplayIcon={app}\Studio500.Launcher.exe
UninstallDisplayName=Studio 500
OutputDir={#AddBackslash(SourcePath)}output
OutputBaseFilename=Studio500-{#AppVersion}-win-x64-setup
#if FileExists(RepoRoot + "\LICENSE")
LicenseFile={#RepoRoot}\LICENSE
#else
  #pragma message "No LICENSE file at the repository root: the installer has no license page."
#endif
; Code signing (later). Define a sign tool in the Inno Setup IDE (Tools > Configure Sign Tools) or on the ISCC
; command line, for example:
;   ISCC.exe "/Ssigntool=$qC:\Program Files (x86)\Windows Kits\10\bin\x64\signtool.exe$q sign /fd sha256 /tr http://timestamp.example /td sha256 /f cert.pfx /p PASSWORD $f" ...
; then uncomment the next two lines. The apps' .exe files should be signed before packaging (in dev/package-release.sh).
;SignTool=signtool
;SignedUninstaller=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut for the Studio 500 Launcher"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
; The whole release layout. Settings and data are not here: the apps keep them in per-user folders.
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#IconDir}\studio500-view.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
Source: "{#IconDir}\studio500-machine-sim.ico"; DestDir: "{app}\icons"; Flags: ignoreversion

[Icons]
Name: "{group}\Studio 500 Launcher"; Filename: "{app}\Studio500.Launcher.exe"; WorkingDir: "{app}"
Name: "{group}\Studio 500 Logic"; Filename: "{app}\Logic\Studio500.Desktop.exe"; WorkingDir: "{app}\Logic"
Name: "{group}\Studio 500 Machine Sim"; Filename: "{app}\Logic\Studio500.Desktop.exe"; Parameters: "--machine-sim"; WorkingDir: "{app}\Logic"; IconFilename: "{app}\icons\studio500-machine-sim.ico"
Name: "{group}\Studio 500 Emulator"; Filename: "{app}\Emulator\Studio500Emulator.Ui.exe"; WorkingDir: "{app}\Emulator"
Name: "{group}\Studio 500 Server"; Filename: "{app}\Server\Studio500.Server.Tray.exe"; WorkingDir: "{app}\Server"
#if FileExists(AddBackslash(StageDir) + "View\Studio500.View.exe")
Name: "{group}\Studio 500 View"; Filename: "{app}\View\Studio500.View.exe"; WorkingDir: "{app}\View"; IconFilename: "{app}\icons\studio500-view.ico"
#endif
Name: "{group}\Uninstall Studio 500"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Studio 500 Launcher"; Filename: "{app}\Studio500.Launcher.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Studio500.Launcher.exe"; Description: "Start the Studio 500 Launcher"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

; No [UninstallDelete] and no [Code] that removes folders: user settings and data stay after uninstall.
