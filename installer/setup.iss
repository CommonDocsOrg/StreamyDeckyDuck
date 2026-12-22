; Makes the setup program. Run make-installer.ps1, which builds the app first and passes Source and Output.
; Name and Id can be changed too, to test it beside a copy that is in use.
#define Version "0.0.1"
#define ShownVersion "Super Alpha 0.01"
#define Repository "https://github.com/CommonDocsOrg/StreamyDeckyDuck"
#ifndef Name
  #define Name "StreamyDeckyDuck"
#endif
#ifndef Commit
  #define Commit "unknown"
#endif
#ifndef Id
  #define Id "7B0B5B0E-6E0B-4C39-9B0C-3C1D0F6E5D51"
#endif

[Setup]
AppId={{{#Id}}
AppName={#Name}
AppVersion={#ShownVersion}
AppVerName={#Name} {#ShownVersion}
AppPublisher=StreamyDeckyDuck contributors
AppPublisherURL={#Repository}
AppComments=Built from commit {#Commit}
AppCopyright=Copyright (C) 2026 StreamyDeckyDuck contributors
VersionInfoVersion={#Version}
VersionInfoDescription={#Name} setup
; There is no room for all 40 characters here. AppComments has them.
VersionInfoProductTextVersion={#ShownVersion}, commit {#Copy(Commit, 1, 12) + Copy(Commit, 41)}
; For this user only, so Windows does not ask for an administrator.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#Name}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=no
UsePreviousTasks=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; The app is asked to close in PrepareToInstall below.
CloseApplications=no
WizardStyle=modern dark
WizardImageFile=side.png
WizardSmallImageFile=small.png
SetupIconFile=duck.ico
UninstallDisplayIcon={app}\StreamyDeckyDuck.exe
Compression=lzma2/ultra64
LZMADictionarySize=262144
LZMAUseSeparateProcess=yes
SolidCompression=yes
OutputDir={#Output}
OutputBaseFilename={#StringChange(Name, " ", "")}-Setup-{#Version}

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel1={#Name}%n{#ShownVersion}
WelcomeLabel2=Runs a 15-key Stream Deck without Elgato's software.%n%nThis is an early test version. Expect rough edges.%n%nIt is an unofficial, free project and has nothing to do with Elgato. Only one program can use the deck, so quit Elgato's Stream Deck app when you want to use this one.

[Tasks]
Name: autostart; Description: "Start with Windows"; Flags: unchecked; Check: NothingStartsWithWindows

[InstallDelete]
; What came with the version before. Plugins that the user added are elsewhere.
Type: filesandordirs; Name: "{app}\plugins\FavoriteFolders"
Type: filesandordirs; Name: "{app}\plugins\NotepadTools"
Type: filesandordirs; Name: "{app}\plugins\PcStats"
Type: filesandordirs; Name: "{app}\plugins\TopApps"
Type: filesandordirs; Name: "{app}\plugins\Weather"
Type: filesandordirs; Name: "{app}\plugin-kit"
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#Name}"; Filename: "{app}\StreamyDeckyDuck.exe"; Comment: "Runs a 15-key Stream Deck"

[Run]
Filename: "{app}\StreamyDeckyDuck.exe"; Description: "Start {#Name} now"; Flags: postinstall nowait skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\installed.txt"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

function Program_: String;
begin
  Result := ExpandConstant('{app}\StreamyDeckyDuck.exe');
end;

{ The entry may also belong to another copy, which must keep it. }
function NothingStartsWithWindows: Boolean;
begin
  Result := not RegValueExists(HKCU, RunKey, '{#Name}');
end;

{ Only closes the copy that is about to be changed. }
function CloseApp: Boolean;
var
  Code: Integer;
begin
  Result := not FileExists(Program_) or (Exec(Program_, '--quit-this', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not CloseApp then
    Result := '{#Name} did not close. Right-click its duck near the clock, choose Quit, and try again.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    { Tells the app to keep settings, logs, counts and added plugins in the user's app data folder. }
    SaveStringToFile(ExpandConstant('{app}\installed.txt'), '{#Name}', False);
    if WizardIsTaskSelected('autostart') then
      RegWriteStringValue(HKCU, RunKey, '{#Name}', '"' + Program_ + '"');
  end;
end;

procedure OfferToRemoveHelper;
var
  Code: Integer;
  Helper: String;
begin
  Helper := ExpandConstant('{app}\plugins\PcStats\helper\StreamyDeckyDuckSensors.exe');
  if FileExists(ExpandConstant('{commonpf64}\StreamyDeckyDuck Sensors\StreamyDeckyDuckSensors.exe')) and FileExists(Helper) then
    if SuppressibleMsgBox('The sensor helper for CPU temperature and fans is installed too. Remove it as well?' + #13#10#13#10 +
        'Windows will ask for your permission. Choose No if another copy of StreamyDeckyDuck on this PC uses it.',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      if not ShellExec('runas', Helper, 'remove', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
        SuppressibleMsgBox('The sensor helper was not removed. To remove it later, install {#Name} again and use Settings > Plugins > PC stats.',
          mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command, Data: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    if not CloseApp then
    begin
      SuppressibleMsgBox('{#Name} did not close. Right-click its duck near the clock, choose Quit, and try again.', mbError, MB_OK, IDOK);
      Abort;
    end;
    OfferToRemoveHelper;
    if RegQueryStringValue(HKCU, RunKey, '{#Name}', Command) and (CompareText(Command, '"' + Program_ + '"') = 0) then
      RegDeleteValue(HKCU, RunKey, '{#Name}');
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    Data := ExpandConstant('{localappdata}\{#Name}');
    if DirExists(Data) then
      if SuppressibleMsgBox('Delete your settings, app counts, logs and added plugins too?' + #13#10#13#10 + Data + #13#10#13#10 +
          'Choose No to keep them for the next time you install it.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
        DelTree(Data, True, True, True);
  end;
end;
