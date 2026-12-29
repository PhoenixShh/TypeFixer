#define AppName "TypeFixer"
#ifndef AppVersion
  #define AppVersion "1.10.1"
#endif
#define AppExeName "TypeFixer.exe"

[Setup]
AppId={{8E3B0D4F-2C6A-4D9B-9F5E-6A1B7C2D8E4F}
AppName=TypeFixer
AppVersion={#AppVersion}
AppVerName=TypeFixer {#AppVersion}
AppPublisher=TypeFixer
AppComments=TypeFixer — fast local text conversion, OCR and typing tools
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=TypeFixer
VersionInfoProductVersion={#AppVersion}.0
VersionInfoDescription=TypeFixer Setup
DefaultDirName={localappdata}\Programs\TypeFixer
DefaultGroupName=TypeFixer
UsePreviousAppDir=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\..\dist\installer
OutputBaseFilename=TypeFixer-{#AppVersion}-win64-setup
SetupIconFile=..\..\assets\TypeFixer.ico
UninstallDisplayIcon={app}\TypeFixer.exe
UninstallDisplayName=TypeFixer
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
AllowNoIcons=yes
AppMutex=TypeFixer.SingleInstance.v1
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
#ifdef SignEnabled
SignTool=typesign
SignedUninstaller=yes
SignToolRetryCount=3
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\TypeFlow.exe"
Type: files; Name: "{app}\TypeFlow.portable"
Type: files; Name: "{app}\TypeFixer.exe"
Type: files; Name: "{app}\TypeFixer.portable"
Type: files; Name: "{userprograms}\TypeFixer.lnk"
Type: files; Name: "{userprograms}\TypeFlow.lnk"
Type: files; Name: "{userdesktop}\TypeFixer.lnk"
Type: files; Name: "{userdesktop}\TypeFlow.lnk"

[Files]
#ifdef PortableExe
Source: "{#PortableExe}"; DestDir: "{app}"; Flags: ignoreversion
#else
Source: "..\..\dist\portable\TypeFixer-{#AppVersion}-win64-portable\TypeFixer.exe"; DestDir: "{app}"; Flags: ignoreversion
#endif
Source: "..\..\packaging\README-INSTALLED.txt"; DestDir: "{app}"; DestName: "README.txt"; Flags: ignoreversion
Source: "..\..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\TypeFixer"; Filename: "{app}\TypeFixer.exe"; WorkingDir: "{app}"; Comment: "TypeFixer — fast local text conversion, OCR and typing tools"
Name: "{userdesktop}\TypeFixer"; Filename: "{app}\TypeFixer.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\TypeFixer.exe"; Description: "Launch TypeFixer"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "TypeFixer"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TypeFixer"; ValueData: """{app}\TypeFixer.exe"""; Flags: uninsdeletevalue; Check: MigrateStartupEntry
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "TypeFixer"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "TypeFlow"; Flags: uninsdeletevalue

[Code]
var
  HadStartupEntry: Boolean;

function HasRunValue(const Name: String): Boolean;
var
  Value: String;
begin
  Result := RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', Name, Value) and (Trim(Value) <> '');
end;

function MigrateStartupEntry: Boolean;
begin
  Result := HadStartupEntry;
end;

function IsLegacyOrSameDisplayName(const Value: String): Boolean;
begin
  Result := (Pos('TypeFixer', Value) > 0) or (Pos('TypeFixer', Value) > 0) or (Pos('TypeFlow', Value) > 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  UninstallKey, UninstallString, DisplayName, OldUninstaller: String;
  QuotePos, ResultCode: Integer;
begin
  Result := '';
  HadStartupEntry := HasRunValue('TypeFixer') or HasRunValue('TypeFixer') or HasRunValue('TypeFlow');
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E3B0D4F-2C6A-4D9B-9F5E-6A1B7C2D8E4F}_is1';
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayName', DisplayName) then
    Exit;
  if not IsLegacyOrSameDisplayName(DisplayName) then
    Exit;
  if not RegQueryStringValue(HKCU, UninstallKey, 'UninstallString', UninstallString) then
    Exit;
  OldUninstaller := Trim(UninstallString);
  if (Length(OldUninstaller) > 0) and (OldUninstaller[1] = '"') then
  begin
    Delete(OldUninstaller, 1, 1);
    QuotePos := Pos('"', OldUninstaller);
    if QuotePos > 0 then
      OldUninstaller := Copy(OldUninstaller, 1, QuotePos - 1);
  end
  else
  begin
    QuotePos := Pos(' ', OldUninstaller);
    if QuotePos > 0 then
      OldUninstaller := Copy(OldUninstaller, 1, QuotePos - 1);
  end;
  if not FileExists(OldUninstaller) then
    Exit;
  if not Exec(OldUninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := 'Could not start the previous version uninstaller.';
    Exit;
  end;
  if ResultCode <> 0 then
    Result := 'The previous version uninstaller failed with code ' + IntToStr(ResultCode) + '.';
end;
