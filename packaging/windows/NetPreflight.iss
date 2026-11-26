#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

[Setup]
AppId={{8D6B9E17-6C77-4D62-A089-99C4A3D945E1}
AppName=AI 网络环境自检
AppVersion={#MyAppVersion}
AppVerName=AI 网络环境自检 {#MyAppVersion}
AppPublisher=NetPreflight Contributors
DefaultDirName={localappdata}\Programs\NetPreflight
DefaultGroupName=AI 网络环境自检
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
OutputDir=..\..\artifacts
OutputBaseFilename=NetPreflight-{#MyAppVersion}-win-x64-setup
SetupIconFile=..\..\assets\app.ico
UninstallDisplayIcon={app}\NetPreflight.App.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#else
Name: "english"; MessagesFile: "compiler:Default.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\..\artifacts\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\AI 网络环境自检"; Filename: "{app}\NetPreflight.App.exe"
Name: "{group}\{cm:UninstallProgram,AI 网络环境自检}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\AI 网络环境自检"; Filename: "{app}\NetPreflight.App.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\NetPreflight.App.exe"; Description: "{cm:LaunchProgram,AI 网络环境自检}"; Flags: nowait postinstall skipifsilent
