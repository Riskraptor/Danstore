; DanStore for Windows: setup program (Inno Setup 6).
;
; Built by scripts/package.ps1, which passes the version, the architecture and
; the folder holding the published app:
;   iscc /DAppVersion=1.0.0 /DArch=x64 /DSourceDir=..\artifacts\publish\x64 /DOutputDir=..\artifacts\release DanStore.iss
;
; It installs for the current user (no admin prompt), so DanStore can update
; itself quietly: the app downloads the next setup and runs it with
; /SILENT /UPDATE=1, which closes DanStore, replaces it and starts it again.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish\" + Arch
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\release"
#endif

#define AppName "DanStore"
#define AppExe "DanStore.exe"
#define AppUrl "https://danstore.kavangi.co.ke"
; Must match WindowsDesktop.AppUserModelId in the app: Windows shows an
; unpackaged app's notifications only when a Start menu shortcut carries it.
#define AppUserModelId "DanStore.DanStore"
; Must match WindowsDesktop.StoreLinkProgId: the app reads whether the user
; chose it for Microsoft Store links.
#define StoreLinkProgId "DanStore.StoreLink"

[Setup]
; Never change AppId: Windows uses it to recognise an existing install.
AppId={{6B0E1C52-4F6A-4E7B-9C3D-2D5A8E1F7A40}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/contact
AppUpdatesURL={#AppUrl}/windows
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
; Held while setup runs. DanStore checks for it as it starts, so a setup
; still finishing isn't taken for one that stopped (AppUpdater.SetupMutexName),
; and two setups at once (the daily check and a click) can't run over each other.
SetupMutex=DanStoreSetup
MinVersion=10.0.17763
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-{#AppVersion}-{#Arch}-setup
SetupIconFile=..\src\DanStore.App\Assets\danstore.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
#ifdef SignCode
; package.ps1 defines the "danstore" sign tool (scripts/sign-code.ps1) when a
; code-signing certificate is set up: the setup and its uninstaller are signed.
SignTool=danstore
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallerDir}
#endif
LZMAUseSeparateProcess=yes
CloseApplications=yes
CloseApplicationsFilter={#AppExe}
RestartApplications=no
ChangesAssociations=yes
; The danstore command goes on PATH (see the terminal task): open programs are
; told, so the next terminal knows it.
ChangesEnvironment=yes
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; On unless unticked; an update keeps the choice, and gives it to copies from
; before 1.4.1. Off, the app shows the command's full path instead.
Name: "terminal"; Description: "Use the danstore command in a terminal (adds it to PATH)"; GroupDescription: "Command line:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.dbg"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; AppUserModelID: "{#AppUserModelId}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; AppUserModelID: "{#AppUserModelId}"; Tasks: desktopicon

[Registry]
; danstore:// links (from the website's "Open in DanStore" buttons) open the app.
Root: HKA; Subkey: "Software\Classes\danstore"; ValueType: string; ValueName: ""; ValueData: "URL:DanStore"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\danstore"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\danstore\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKA; Subkey: "Software\Classes\danstore\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; App packages get "Open with DanStore", without taking over the default handler.
Root: HKA; Subkey: "Software\Classes\DanStore.Package"; ValueType: string; ValueName: ""; ValueData: "App package"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\DanStore.Package\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKA; Subkey: "Software\Classes\DanStore.Package\shell\open"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "DanStore"
Root: HKA; Subkey: "Software\Classes\DanStore.Package\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKA; Subkey: "Software\Classes\.msix\OpenWithProgids"; ValueType: none; ValueName: "DanStore.Package"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.msixbundle\OpenWithProgids"; ValueType: none; ValueName: "DanStore.Package"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.appx\OpenWithProgids"; ValueType: none; ValueName: "DanStore.Package"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.appxbundle\OpenWithProgids"; ValueType: none; ValueName: "DanStore.Package"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "DanStore"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".msix"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".msixbundle"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".appx"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".appxbundle"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; Microsoft Store links (ms-windows-store:) can open in DanStore: it is offered
; in Default apps, without taking over. The choice itself (UserChoice) is the
; user's and Windows guards it, so it is never written here.
Root: HKA; Subkey: "Software\Classes\{#StoreLinkProgId}"; ValueType: string; ValueName: ""; ValueData: "URL:Microsoft Store link"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#StoreLinkProgId}"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\{#StoreLinkProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKA; Subkey: "Software\Classes\{#StoreLinkProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
Root: HKA; Subkey: "Software\{#AppName}"; Flags: uninsdeletekeyifempty
Root: HKA; Subkey: "Software\{#AppName}\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\{#AppName}\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Get apps from the Microsoft Store"
Root: HKA; Subkey: "Software\{#AppName}\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\{#AppExe}"",0"
Root: HKA; Subkey: "Software\{#AppName}\Capabilities\URLAssociations"; ValueType: string; ValueName: "ms-windows-store"; ValueData: "{#StoreLinkProgId}"
; The value's name is the page the app's Settings button asks Windows for
; (ms-settings:defaultapps?registeredAppUser=DanStore).
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#AppName}"; ValueData: "Software\{#AppName}\Capabilities"; Flags: uninsdeletevalue

; The app adds this itself ("Finish unfinished downloads when I sign in") and
; removes it when nothing is left; never created here, only cleaned up.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: uninsdeletevalue dontcreatekey

; The name Windows shows on DanStore's notifications (and lets them show
; even if the Start menu shortcut is removed).
Root: HKA; Subkey: "Software\Classes\AppUserModelId\{#AppUserModelId}"; ValueType: string; ValueName: "DisplayName"; ValueData: "{#AppName}"; Flags: uninsdeletekey

[Run]
; A normal install offers to start DanStore; a self-update starts it again,
; unless it ran in the background (/BACKGROUND=1) while DanStore was closed.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: IsSelfUpdate and WizardSilent and not IsBackgroundUpdate

[UninstallRun]
; While "Keep apps up to date" is on, the app keeps a Task Scheduler task of
; this user's that runs it daily and after sign-in. It goes with DanStore:
; the app removes it itself, before its files are deleted.
Filename: "{app}\{#AppExe}"; Parameters: "--remove-update-schedule"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveUpdateSchedule"

[Code]
function HasParam(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
      Result := True;
end;

function IsSelfUpdate: Boolean;
begin
  Result := HasParam('/UPDATE=1');
end;

function IsBackgroundUpdate: Boolean;
begin
  Result := HasParam('/BACKGROUND=1');
end;

// ── The danstore command on PATH ──────────────────────────────────────────
// {app}\bin holds only danstore.exe, so nothing else of DanStore's is on PATH.

function EnvironmentKey: String;
begin
  if IsAdminInstallMode then
    Result := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
  else
    Result := 'Environment';
end;

function SameFolder(Entry, Folder: String): Boolean;
begin
  StringChangeEx(Entry, '"', '', True);
  Result := CompareText(RemoveBackslashUnlessRoot(Trim(Entry)), RemoveBackslashUnlessRoot(Folder)) = 0;
end;

// PATH without this folder. Everything else stays exactly as it was, empty
// entries and all; Found says whether the folder was there.
function PathWithout(const Path, Folder: String; var Found: Boolean): String;
var
  Rest, Entry: String;
  Cut: Integer;
  First: Boolean;
begin
  Result := '';
  Rest := Path;
  First := True;
  Found := False;
  repeat
    Cut := Pos(';', Rest);
    if Cut > 0 then
    begin
      Entry := Copy(Rest, 1, Cut - 1);
      Rest := Copy(Rest, Cut + 1, Length(Rest));
    end
    else
      Entry := Rest;
    if SameFolder(Entry, Folder) then
      Found := True
    else
    begin
      if First then
        Result := Entry
      else
        Result := Result + ';' + Entry;
      First := False;
    end;
  until Cut = 0;
end;

procedure PutCommandOnPath(Wanted: Boolean);
var
  Path, Without, Folder: String;
  Found: Boolean;
begin
  Folder := ExpandConstant('{app}\bin');
  if not RegQueryStringValue(HKA, EnvironmentKey, 'Path', Path) then
  begin
    // There but unreadable: never written over.
    if RegValueExists(HKA, EnvironmentKey, 'Path') then
    begin
      Log('PATH could not be read, so it is left alone');
      Exit;
    end;
    Path := '';
  end;
  Without := PathWithout(Path, Folder, Found);
  if Found = Wanted then
    Exit;
  if Wanted then
  begin
    if (Path <> '') and (Path[Length(Path)] <> ';') then
      Path := Path + ';';
    Path := Path + Folder;
  end
  else
    Path := Without;
  // Expandable text, as Windows keeps PATH: entries like %USERPROFILE%\bin go on working.
  if RegWriteExpandStringValue(HKA, EnvironmentKey, 'Path', Path) then
    Log('PATH updated for the danstore command')
  else
    Log('PATH could not be written');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Before [Run] starts DanStore, which reads PATH to know what command to show.
  if CurStep = ssPostInstall then
    PutCommandOnPath(WizardIsTaskSelected('terminal'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    PutCommandOnPath(False);
end;
