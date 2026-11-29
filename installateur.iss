; Script Inno Setup : crée Sanctuary_Setup.exe à partir de publish\Sanctuary.exe
#define AppName "Sanctuary"
#define AppVer "4.0.0"

[Setup]
AppId={{6F2B8D1C-3A54-4E0B-9C57-5A1E8B7D2F10}
AppName={#AppName}
AppVersion={#AppVer}
AppPublisher=Sanctuary
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=installateur
OutputBaseFilename=Sanctuary_Setup
SetupIconFile=app.ico
UninstallDisplayIcon={app}\Sanctuary.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
DisableProgramGroupPage=yes

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"; Flags: unchecked

[Files]
Source: "publish\Sanctuary.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Sanctuary"; Filename: "{app}\Sanctuary.exe"
Name: "{group}\Désinstaller Sanctuary"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Sanctuary"; Filename: "{app}\Sanctuary.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Sanctuary.exe"; Description: "Lancer Sanctuary"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill"; Parameters: "/f /im Sanctuary.exe"; Flags: runhidden; RunOnceId: "KillSanctuary"
