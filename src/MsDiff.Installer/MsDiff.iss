; MsDiffのインストーラーの定義（Inno Setup）。bat\package.bat から使う
;   AppVersion      版。src\Directory.Build.props の Version が渡される
;   WithoutDotNet   .NETを含めないときだけ定義される

#ifndef AppVersion
  #error bat\package.bat を実行してください
#endif

#ifdef WithoutDotNet
  #define FileNameSuffix "-NoDotNet"
#else
  #define FileNameSuffix ""
#endif

[Setup]
; 更新とアンインストールで、同じアプリと見分けるための番号。変えないこと
AppId={{56A2A4C0-EDDD-492F-8813-4296A0CF31D0}
AppName=MsDiff
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
; 管理者の権限がなくても使えるように、利用者ごとのフォルダ（%LOCALAPPDATA%\Programs）に入れる
PrivilegesRequired=lowest
DefaultDirName={autopf}\MsDiff
; 更新のときに古いファイルを消すので（InstallDelete）、ほかのファイルがあるフォルダを選べないようにする
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\..\publish\installer
OutputBaseFilename=MsDiff-{#AppVersion}-Setup{#FileNameSuffix}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\MsDiff.App\AppIcon\MsDiff.ico
UninstallDisplayName=MsDiff
UninstallDisplayIcon={app}\MsDiff.exe

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

; 前の版のファイルを消してから入れる。.NETを含む版の後に含まない版を入れたとき、前の.NETが残っていると起動できない
[InstallDelete]
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\createdump.exe"
Type: filesandordirs; Name: "{app}\Assets"
Type: filesandordirs; Name: "{app}\ja"

[Files]
Source: "..\..\publish\installer\files\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MsDiff"; Filename: "{app}\MsDiff.exe"
Name: "{autodesktop}\MsDiff"; Filename: "{app}\MsDiff.exe"; Tasks: desktopicon

[Run]
#ifdef WithoutDotNet
Filename: "{app}\MsDiff.exe"; Description: "{cm:LaunchProgram,MsDiff}"; Flags: nowait postinstall skipifsilent; Check: HasDotNet
#else
Filename: "{app}\MsDiff.exe"; Description: "{cm:LaunchProgram,MsDiff}"; Flags: nowait postinstall skipifsilent
#endif

#ifdef WithoutDotNet
[Code]
// .NET 10 デスクトップ ランタイムが入っているか。場所は、MsDiff.exeが起動時に探すのと同じ順で調べる
function HasDotNet: Boolean;
var
  Folder: String;
  FindRec: TFindRec;
begin
  Result := False;
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Folder) then
    Folder := ExpandConstant('{commonpf64}\dotnet');
  if FindFirst(AddBackslash(Folder) + 'shared\Microsoft.WindowsDesktop.App\10.*', FindRec) then
  begin
    try
      repeat
        // 名前に「-」が付くものは正式版ではないので、数えない
        if Pos('-', FindRec.Name) = 0 then
          Result := True;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup: Boolean;
var
  Text: String;
  ErrorCode: Integer;
begin
  Result := True;
  if HasDotNet then
    Exit;

  Text := 'MsDiffを使うには、「.NET 10 デスクトップ ランタイム（x64）」が必要です。このPCには見つかりませんでした。' + #13#10 + #13#10 +
    'Microsoftのダウンロードのページを開きますか？' + #13#10 +
    '「いいえ」を選んでも、MsDiffのインストールは続けられます。';
  if SuppressibleMsgBox(Text, mbConfirmation, MB_YESNO, IDNO) = IDYES then
    ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;
#endif
