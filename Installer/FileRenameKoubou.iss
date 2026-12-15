; 一括リネーム工房 (無料版) Inno Setup スクリプト
; 先に build.ps1 で publish\ を作ってから、このファイルをコンパイルする。
; 動作には .NET 10 Desktop Runtime (x64) が必要。

#define MyAppName "一括リネーム工房 (無料版)"
#define MyAppVersion "1.0.0"
#define MyAppExeName "FileRenameKoubou.exe"
#define MyAppPublisher "oogamiyuta"

[Setup]
AppId={{BCC7CC99-D8A6-42D0-A875-F566ECF2EC23}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\FileRenameKoubou
DefaultGroupName={#MyAppName}
OutputBaseFilename=FileRenameKoubou-Setup
Compression=lzma
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "デスクトップにアイコンを作成する"; GroupDescription: "追加タスク:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} を起動する"; Flags: nowait postinstall skipifsilent
