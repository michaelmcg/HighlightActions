; Built by build/release.ps1. Required /D defines: AppVersion, SourceDir, OutputDir, Publisher, Url, Website, IconFile. Optional: LicenseFile, Sign.
#define AppName "Highlight Actions"
#define Exe "HighlightActions.exe"
#ifndef LicenseFile
#define LicenseFile AddBackslash(SourcePath) + "TERMS.txt"
#endif

[Setup]
; Never change AppId: it is how an update finds the installed copy.
AppId={{3500C681-1764-47C6-A950-E999B784111F}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#Publisher}
AppPublisherURL={#Url}
AppSupportURL={#Website}
AppUpdatesURL={#Url}/releases
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
; For the current user only, so no administrator rights are needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\HighlightActions
DisableProgramGroupPage=yes
; Allow choosing a folder on fresh installs; reuse the existing folder on updates.
DisableDirPage=auto
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SourceDir={#SourceDir}
OutputDir={#OutputDir}
OutputBaseFilename=HighlightActions-{#AppVersion}-Setup
SetupIconFile={#IconFile}
LicenseFile={#LicenseFile}
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#AppName}
WizardStyle=modern dynamic
; Made by tools/Demo. Setup picks the size that fits the scaling of the screen.
#define Images AddBackslash(SourcePath) + "images\"
WizardImageFile={#Images}side-386.png,{#Images}side-515.png,{#Images}side-643.png,{#Images}side-772.png,{#Images}side-824.png,{#Images}side-953.png,{#Images}side-1055.png
WizardImageFileDynamicDark={#Images}side-dark-386.png,{#Images}side-dark-515.png,{#Images}side-dark-643.png,{#Images}side-dark-772.png,{#Images}side-dark-824.png,{#Images}side-dark-953.png,{#Images}side-dark-1055.png
WizardSmallImageFile={#Images}corner-*.png
WizardSmallImageFileDynamicDark={#Images}corner-*.png
WizardSmallImageBackColor=none
DisableWelcomePage=no
Compression=lzma2/max
SolidCompression=yes
; The app is closed below, in a way that lets it clean up first.
CloseApplications=no
; Otherwise an upgrade would turn startup on again after the user turned it off in the app.
UsePreviousTasks=no
#ifdef Sign
SignTool=codesign
SignedUninstaller=yes
#endif

[Messages]
SetupWindowTitle=%1 Setup
WelcomeLabel1=Welcome to {#AppName}
WelcomeLabel2=Highlight text in almost any app, click the icon that appears, and run one of your PowerToys Advanced Paste actions on it.%n%nThis installs version {#AppVersion} for your Windows account only. It does not need administrator rights.
WizardLicense=Terms and license
LicenseLabel=What happens to your text, and the license of the app.
LicenseLabel3=Read the terms and the license. You must accept them to install {#AppName}.
WizardSelectDir=Folder
SelectDirDesc=Where do you want to install {#AppName}?
WizardSelectTasks=Options
SelectTasksDesc=You can change these later.
SelectTasksLabel2=Choose the options you want, then click Next.
WizardReady=Ready to install
ReadyLabel1=Setup has everything it needs to install {#AppName}.
FinishedHeadingLabel={#AppName} is installed
FinishedLabel=To try it, highlight some text in any app and click the icon that appears.%n%nThe app stays in the notification area, next to the clock. Right-click its icon there to pause the app or change the settings.
FinishedLabelNoIcons=To try it, highlight some text in any app and click the icon that appears.%n%nThe app stays in the notification area, next to the clock. Right-click its icon there to pause the app or change the settings.
ClickFinish=

[Tasks]
Name: "startup"; Description: "Start {#AppName} automatically when I sign in to Windows"; Flags: unchecked
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Files]
Source: "*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[InstallDelete]
; Files of an older version that this one no longer has.
Type: files; Name: "{app}\*.dll"; Check: IsUpdate

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "HighlightActions"; ValueData: """{app}\{#Exe}"""; Flags: uninsdeletevalue; Tasks: startup
Root: HKCU; Subkey: "Software\HighlightActions"; ValueType: dword; ValueName: "ShowWelcome"; ValueData: "1"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#Exe}"; Parameters: "--welcome"; Description: "Start {#AppName}"; Flags: postinstall nowait skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall';
  PowerToysRelativeCli = 'WinUI3Apps\PowerToys.AdvancedPaste.Cli.exe';
  PowerToysInstallUrl = 'https://learn.microsoft.com/windows/powertoys/install';
  PowerToysSettingsArg = '--open-settings=AdvancedPaste';
  PowerToysSettingsUri = 'powertoys://open_settings/';

var
  PowerToysPage: TWizardPage;
  PowerToysStatusLabel: TNewStaticText;
  PowerToysDetailLabel: TNewStaticText;
  PowerToysActionBtn: TNewButton;
  PowerToysRefreshBtn: TNewButton;
  PowerToysCliPath: String;

function IsUpdate: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\{#Exe}'));
end;

function CloseApp: Boolean;
var
  Code: Integer;
begin
  if not FileExists(ExpandConstant('{app}\{#Exe}')) then
    Result := True
  else
    { 1 and 2 mean that a copy is running. Any other result comes from a damaged copy, which must not block a repair. }
    Result := not Exec(ExpandConstant('{app}\{#Exe}'), '--exit', '', SW_HIDE, ewWaitUntilTerminated, Code) or ((Code <> 1) and (Code <> 2));
end;

function FindPowerToysCliInHive(const RootKey: Integer): String;
var
  Names: TArrayOfString;
  I: Integer;
  SubKey, DisplayName, Location, Candidate: String;
begin
  Result := '';
  if not RegGetSubkeyNames(RootKey, UninstallKey, Names) then
    exit;
  for I := 0 to GetArrayLength(Names) - 1 do
  begin
    SubKey := UninstallKey + '\' + Names[I];
    if RegQueryStringValue(RootKey, SubKey, 'DisplayName', DisplayName) and
       (Pos('powertoys', LowerCase(DisplayName)) = 1) and
       RegQueryStringValue(RootKey, SubKey, 'InstallLocation', Location) then
    begin
      Location := RemoveQuotes(Trim(Location));
      if Location <> '' then
      begin
        Candidate := AddBackslash(Location) + PowerToysRelativeCli;
        if FileExists(Candidate) then
        begin
          Result := Candidate;
          exit;
        end;
      end;
    end;
  end;
end;

function FindPowerToysCli: String;
var
  Candidate: String;
begin
  Result := FindPowerToysCliInHive(HKCU);
  if Result <> '' then exit;

  Result := FindPowerToysCliInHive(HKLM);
  if Result <> '' then exit;

  Candidate := ExpandConstant('{localappdata}\PowerToys\' + PowerToysRelativeCli);
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    exit;
  end;

  Candidate := ExpandConstant('{commonpf64}\PowerToys\' + PowerToysRelativeCli);
  if FileExists(Candidate) then
    Result := Candidate;
end;

function FindPowerToysExe(const CliPath: String): String;
var
  Dir, ParentDir, Candidate: String;
begin
  Result := '';
  if CliPath = '' then exit;

  Dir := ExtractFileDir(CliPath);
  Candidate := AddBackslash(Dir) + 'PowerToys.exe';
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    exit;
  end;

  ParentDir := ExtractFileDir(Dir);
  if ParentDir <> '' then
  begin
    Candidate := AddBackslash(ParentDir) + 'PowerToys.exe';
    if FileExists(Candidate) then
      Result := Candidate;
  end;
end;

procedure UpdatePowerToysPage;
var
  MaxWidth, TopPos: Integer;
begin
  MaxWidth := PowerToysPage.SurfaceWidth;
  PowerToysCliPath := FindPowerToysCli;

  if PowerToysCliPath <> '' then
  begin
    PowerToysStatusLabel.Caption := #$2713 + '  PowerToys Advanced Paste was found';
    if IsDarkInstallMode then PowerToysStatusLabel.Font.Color := $7BD96C else PowerToysStatusLabel.Font.Color := $0F7B0F;
    PowerToysDetailLabel.Caption :=
      'Location: ' + PowerToysCliPath + #13#10#13#10 +
      'Your own actions also need an AI model. You can add one in PowerToys Settings > Advanced Paste.';
    PowerToysActionBtn.Caption := 'Open PowerToys Settings...';
  end
  else
  begin
    PowerToysStatusLabel.Caption := #$2715 + '  PowerToys Advanced Paste was not found';
    if IsDarkInstallMode then PowerToysStatusLabel.Font.Color := $8A8AFF else PowerToysStatusLabel.Font.Color := $1823B4;
    PowerToysDetailLabel.Caption :=
      '{#AppName} needs Microsoft PowerToys, which is free, to run actions.' + #13#10#13#10 +
      'Install PowerToys now and click Check again, or continue and install it later.';
    PowerToysActionBtn.Caption := 'Get PowerToys...';
  end;

  PowerToysStatusLabel.AutoSize := False;
  PowerToysStatusLabel.Width := MaxWidth;
  PowerToysStatusLabel.AutoSize := True;

  TopPos := PowerToysStatusLabel.Top + PowerToysStatusLabel.Height + ScaleY(10);
  PowerToysDetailLabel.Top := TopPos;
  PowerToysDetailLabel.AutoSize := False;
  PowerToysDetailLabel.Width := MaxWidth;
  PowerToysDetailLabel.AutoSize := True;

  TopPos := PowerToysDetailLabel.Top + PowerToysDetailLabel.Height + ScaleY(16);
  PowerToysActionBtn.Top := TopPos;
  PowerToysRefreshBtn.Top := TopPos;
end;

procedure PowerToysActionClick(Sender: TObject);
var
  ExePath: String;
  Code: Integer;
begin
  if PowerToysCliPath <> '' then
  begin
    ExePath := FindPowerToysExe(PowerToysCliPath);
    if (ExePath <> '') and Exec(ExePath, PowerToysSettingsArg, '', SW_SHOWNORMAL, ewNoWait, Code) then
      exit;
    ShellExec('open', PowerToysSettingsUri, '', '', SW_SHOWNORMAL, ewNoWait, Code);
  end
  else
    ShellExec('open', PowerToysInstallUrl, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

procedure PowerToysRefreshClick(Sender: TObject);
begin
  UpdatePowerToysPage;
end;

procedure InitializeWizard;
begin
  PowerToysPage := CreateCustomPage(
    wpLicense,
    'PowerToys',
    '{#AppName} runs its actions with PowerToys Advanced Paste.');

  PowerToysStatusLabel := TNewStaticText.Create(PowerToysPage);
  PowerToysStatusLabel.Parent := PowerToysPage.Surface;
  PowerToysStatusLabel.Left := 0;
  PowerToysStatusLabel.Top := ScaleY(4);
  PowerToysStatusLabel.Width := PowerToysPage.SurfaceWidth;
  PowerToysStatusLabel.WordWrap := True;
  PowerToysStatusLabel.Font.Style := [fsBold];
  { Otherwise the dark style replaces the color of the text. }
  PowerToysStatusLabel.StyleElements := [seClient, seBorder];

  PowerToysDetailLabel := TNewStaticText.Create(PowerToysPage);
  PowerToysDetailLabel.Parent := PowerToysPage.Surface;
  PowerToysDetailLabel.Left := 0;
  PowerToysDetailLabel.Top := ScaleY(30);
  PowerToysDetailLabel.Width := PowerToysPage.SurfaceWidth;
  PowerToysDetailLabel.WordWrap := True;

  PowerToysActionBtn := TNewButton.Create(PowerToysPage);
  PowerToysActionBtn.Parent := PowerToysPage.Surface;
  PowerToysActionBtn.Left := 0;
  PowerToysActionBtn.Width := ScaleX(190);
  PowerToysActionBtn.Height := ScaleY(26);
  PowerToysActionBtn.OnClick := @PowerToysActionClick;

  PowerToysRefreshBtn := TNewButton.Create(PowerToysPage);
  PowerToysRefreshBtn.Parent := PowerToysPage.Surface;
  PowerToysRefreshBtn.Left := PowerToysActionBtn.Left + PowerToysActionBtn.Width + ScaleX(10);
  PowerToysRefreshBtn.Width := ScaleX(110);
  PowerToysRefreshBtn.Height := ScaleY(26);
  PowerToysRefreshBtn.Caption := 'Check again';
  PowerToysRefreshBtn.OnClick := @PowerToysRefreshClick;

  UpdatePowerToysPage;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not CloseApp then
    Result := '{#AppName} is still running and could not be closed automatically (it may be running as administrator or have an open dialog). Please close it and try again.'
  else
    Result := '';
end;

function InitializeUninstall(): Boolean;
var
  Message: String;
begin
  Result := CloseApp;
  if not Result then
  begin
    Message := '{#AppName} is still running and could not be closed automatically (it may be running as administrator or have an open dialog). Please close it and try again.';
    if UninstallSilent then
      Log(Message)
    else
      MsgBox(Message, mbError, MB_OK);
  end;
end;

function HasUninstallSwitch(const SwitchName: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), SwitchName) = 0 then
    begin
      Result := True;
      exit;
    end;
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command, AppDataDir, LocalDataDir, Prompt: String;
  RemoveData: Boolean;
begin
  if Step = usUninstall then
  begin
    { Also removes the startup entry if the user turned it on from inside the app. }
    if RegQueryStringValue(HKCU, RunKey, 'HighlightActions', Command) and
       (CompareText(RemoveQuotes(Command), ExpandConstant('{app}\{#Exe}')) = 0) then
      RegDeleteValue(HKCU, RunKey, 'HighlightActions');
  end
  else if Step = usPostUninstall then
  begin
    AppDataDir := ExpandConstant('{userappdata}\HighlightActions');
    LocalDataDir := ExpandConstant('{localappdata}\HighlightActions');
    { A crash can leave files with the user's text here. }
    if DirExists(LocalDataDir + '\work') then
      DelTree(LocalDataDir + '\work', True, True, True);
    if not DirExists(AppDataDir) and not DirExists(LocalDataDir) then
      exit;

    RemoveData := HasUninstallSwitch('/PURGEDATA');
    if (not RemoveData) and (not UninstallSilent) then
    begin
      Prompt :=
        'Do you also want to remove your {#AppName} settings and logs?' + #13#10#13#10 +
        'Settings: ' + AppDataDir + #13#10 +
        'Logs: ' + LocalDataDir;
      RemoveData := MsgBox(Prompt, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    end;

    if RemoveData then
    begin
      if DirExists(AppDataDir) then
        DelTree(AppDataDir, True, True, True);
      if DirExists(LocalDataDir) then
        DelTree(LocalDataDir, True, True, True);
    end;
  end;
end;
