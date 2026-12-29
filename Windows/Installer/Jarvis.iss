; Installs Jarvis for one user, without administrator rights. Built with Inno Setup: ISCC /DArch=x64 /DVersion=0.1.0 /DFiles=<folder> Jarvis.iss
#ifndef Arch
  #define Arch "x64"
#endif

[Setup]
AppId={{6B1C9C52-3F5E-4D0B-9A55-7C0F5D1B7E21}
AppName=Jarvis
AppVersion={#Version}
AppPublisher=Jarvis
DefaultDirName={localappdata}\Programs\Jarvis
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableDirPage=yes
#if Arch == "arm64"
ArchitecturesAllowed=arm64
#else
ArchitecturesAllowed=x64compatible
#endif
ArchitecturesInstallIn64BitMode={#Arch == "arm64" ? "arm64" : "x64compatible"}
MinVersion=10.0.19041
OutputBaseFilename=Jarvis-Setup-{#Arch}
SetupIconFile=..\Jarvis.App\Jarvis.ico
UninstallDisplayIcon={app}\Jarvis.exe
UninstallDisplayName=Jarvis
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
; A running Jarvis is asked to close first.
CloseApplications=yes
RestartApplications=no

[Files]
Source: "{#Files}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Jarvis"; Filename: "{app}\Jarvis.exe"

[Run]
Filename: "{app}\Jarvis.exe"; Description: "Start Jarvis"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /im Jarvis.exe /f"; Flags: runhidden; RunOnceId: "CloseJarvis"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Jarvis\work"
Type: filesandordirs; Name: "{localappdata}\Jarvis\ask"
Type: filesandordirs; Name: "{localappdata}\Jarvis\jobs"
Type: filesandordirs; Name: "{localappdata}\Jarvis\models"
Type: dirifempty; Name: "{localappdata}\Jarvis"

[Code]
procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Jarvis');
  if Step = usPostUninstall then
    if DirExists(ExpandConstant('{userappdata}\Jarvis')) then
      { Said silently, the answer is no: nobody was asked. }
      if SuppressibleMsgBox('Delete your Jarvis settings and what it has remembered too?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
        DelTree(ExpandConstant('{userappdata}\Jarvis'), True, True, True);
end;
