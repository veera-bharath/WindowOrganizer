#ifndef AppVersion
#define AppVersion "1.0.0"
#endif
#define PublishDir AddBackslash(SourcePath) + "publish"
#define AppIcon AddBackslash(SourcePath) + "src\WindowOrganizer\Assets\window-organizer.ico"

[Setup]
AppId={{C70124B1-542A-4E74-93FC-29C0452EC0FA}
AppName=Window Organizer
AppVersion={#AppVersion}
AppPublisher=Window Organizer
DefaultDirName={localappdata}\Programs\Window Organizer
DefaultGroupName=Window Organizer
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
ChangesEnvironment=yes
UninstallDisplayIcon={app}\windows-organizer.exe
SetupIconFile={#AppIcon}
OutputDir={#PublishDir}
OutputBaseFilename=WindowOrganizerSetup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Files]
Source: "{#PublishDir}\windows-organizer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\default-profiles.json"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Window Organizer"; Filename: "{app}\windows-organizer.exe"
Name: "{autoprograms}\Uninstall Window Organizer"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Window Organizer"; Filename: "{app}\windows-organizer.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\windows-organizer.exe"; Description: "Launch Window Organizer"; Flags: postinstall nowait skipifsilent

[Code]
const
  WM_SETTINGCHANGE = $001A;
  WindowHandleBroadcast = $FFFF;
  SMTO_ABORTIFHUNG = $0002;

function SendMessageTimeout(hWnd: LongWord; Msg: LongWord; wParam: LongWord;
  lParam: String; fuFlags: LongWord; uTimeout: LongWord;
  var lpdwResult: LongWord): LongWord;
  external 'SendMessageTimeoutW@user32.dll stdcall';

procedure NotifyEnvironmentChanged;
var
  ResultCode: LongWord;
begin
  SendMessageTimeout(WindowHandleBroadcast, WM_SETTINGCHANGE, 0, 'Environment',
    SMTO_ABORTIFHUNG, 5000, ResultCode);
end;

procedure AddApplicationToUserPath;
var
  ExistingPath: String;
  ApplicationPath: String;
begin
  ApplicationPath := ExpandConstant('{app}');
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', ExistingPath) then
    ExistingPath := '';

  if Pos(';' + Lowercase(ApplicationPath) + ';',
    ';' + Lowercase(ExistingPath) + ';') = 0 then
  begin
    if ExistingPath <> '' then
      ExistingPath := ExistingPath + ';';
    RegWriteExpandStringValue(HKCU, 'Environment', 'Path',
      ExistingPath + ApplicationPath);
    NotifyEnvironmentChanged;
  end;
end;

procedure RemoveApplicationFromUserPath;
var
  ExistingPath: String;
  ApplicationPath: String;
  NewPath: String;
  RemainingPath: String;
  Entry: String;
  Separator: Integer;
begin
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', ExistingPath) then
    Exit;

  ApplicationPath := Lowercase(ExpandConstant('{app}'));
  RemainingPath := ExistingPath;
  NewPath := '';
  while RemainingPath <> '' do
  begin
    Separator := Pos(';', RemainingPath);
    if Separator = 0 then
    begin
      Entry := RemainingPath;
      RemainingPath := '';
    end
    else
    begin
      Entry := Copy(RemainingPath, 1, Separator - 1);
      Delete(RemainingPath, 1, Separator);
    end;

    if Lowercase(Trim(Entry)) <> ApplicationPath then
    begin
      if NewPath <> '' then
        NewPath := NewPath + ';';
      NewPath := NewPath + Entry;
    end;
  end;

  if NewPath <> ExistingPath then
  begin
    if NewPath = '' then
      RegDeleteValue(HKCU, 'Environment', 'Path')
    else
      RegWriteExpandStringValue(HKCU, 'Environment', 'Path', NewPath);
    NotifyEnvironmentChanged;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    AddApplicationToUserPath;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RemoveApplicationFromUserPath;
end;
