; Installer di CWKey-YO9VA (CWKey di IZ0JNY con Yaesu FTDX10) per Windows (Inno Setup 6): sceglie la lingua (italiano o inglese) e la scrive per il programma.
; iscc /DMyVersion=0.5.0 /DSrcDir=..\..\publish packaging\windows\CWKey.iss

#ifndef MyVersion
  #define MyVersion "0.0.0"
#endif
#ifndef SrcDir
  #define SrcDir "..\..\publish"
#endif

[Setup]
AppId={{FA37342B-04E2-4C0B-8E10-1AF89621EDD3}
AppName=CWKey-YO9VA
AppVersion={#MyVersion}
AppVerName=CWKey-YO9VA {#MyVersion}
AppPublisher=YO9VA (CWKey: IZ0JNY)
AppPublisherURL=https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10
AppSupportURL=https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10/issues
AppUpdatesURL=https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10/releases
DefaultDirName={autopf}\CWKey-YO9VA
; AppId e cartella propri: si installa accanto al CWKey ufficiale senza toccarlo
UsePreviousAppDir=no
DefaultGroupName=CWKey-YO9VA
DisableProgramGroupPage=yes
LicenseFile=..\..\LICENSE
OutputDir=..\..\dist-installer
OutputBaseFilename=CWKey-YO9VA-Setup
SetupIconFile=..\icon.ico
UninstallDisplayIcon={app}\CWKey.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ShowLanguageDialog=yes
UsePreviousLanguage=no

[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
it.LaunchApp=Avvia CWKey-YO9VA
en.LaunchApp=Start CWKey-YO9VA
it.DesktopIcon=Icona sul desktop
en.DesktopIcon=Desktop icon
it.Manual=Manuale di CWKey
en.Manual=CWKey manual

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SrcDir}\CWKey.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SrcDir}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\docs\CWKey-Manuale.pdf"; DestDir: "{app}"; Languages: it; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\..\docs\CWKey-Manual.pdf"; DestDir: "{app}"; Languages: en; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\..\docs\CWKey-Manual-ES.pdf"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\..\docs\CWKey-Manual-FR.pdf"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\..\docs\CWKey-Manual-DE.pdf"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\..\docs\CWKey-Manual-RU.pdf"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[INI]
; lingua scelta nell'installer: CWKey la usa finché non se ne sceglie un'altra in ⚙
Filename: "{app}\language.ini"; Section: "CWKey"; Key: "language"; String: "{language}"; Flags: uninsdeletesection

[Icons]
Name: "{autoprograms}\CWKey-YO9VA"; Filename: "{app}\CWKey.exe"
Name: "{autoprograms}\{cm:Manual}"; Filename: "{app}\CWKey-Manuale.pdf"; Languages: it
Name: "{autoprograms}\{cm:Manual}"; Filename: "{app}\CWKey-Manual.pdf"; Languages: en
Name: "{autodesktop}\CWKey-YO9VA"; Filename: "{app}\CWKey.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\CWKey.exe"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\language.ini"
