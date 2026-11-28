; Optional Inno Setup installer. Run tools/publish.ps1 first on Windows.
[Setup]
AppId=GNOME-Designer
AppName=GNOME-Designer
AppVersion=0.16.0
DefaultDirName={localappdata}\Programs\GNOME-Designer
DefaultGroupName=GNOME-Designer
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=GNOME-Designer-Setup
Compression=lzma2
SolidCompression=yes

[Files]
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\GNOME-Designer"; Filename: "{app}\GNOME-Designer.exe"

[Run]
Filename: "{app}\GNOME-Designer.exe"; Description: "Launch GNOME-Designer"; Flags: nowait postinstall skipifsilent
