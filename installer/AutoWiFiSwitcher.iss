; Inno Setup script for Auto Wi-Fi Switcher.
; Build it through installer\build.ps1 — the script publishes the app first and
; this file reads the version straight out of the published executable.

#define PublishDir "..\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"
#define AppExe PublishDir + "\AutoWiFiSwitcher.exe"

#if !FileExists(AddBackslash(SourcePath) + AppExe)
  #error Publish output not found. Run installer\build.ps1 instead of compiling this file directly.
#endif

#define AppVersion GetVersionNumbersString(AddBackslash(SourcePath) + AppExe)

[Setup]
AppId={{3D6A9B1E-74C2-4F0B-A8E5-1C9D2F6B7A40}
AppName=Auto Wi-Fi Switcher
AppVersion={#AppVersion}
AppVerName=Auto Wi-Fi Switcher {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=Igor Zviagintsev
AppPublisherURL=https://inoy.dev
AppSupportURL=https://github.com/inoyakaigor/auto-wifi-switcher
AppUpdatesURL=https://github.com/inoyakaigor/auto-wifi-switcher/releases/latest
DefaultDirName={autopf}\Igor Zviagintsev\Auto Wi-Fi Switcher
DefaultGroupName=Auto Wi-Fi Switcher
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\AutoWiFiSwitcher.exe
SetupIconFile=..\Assets\app.ico
OutputDir=..\dist
OutputBaseFilename=AutoWiFiSwitcher-{#AppVersion}-setup
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

; Program Files needs elevation; the app itself runs as a normal user.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

; The app sits in the tray for days, so an upgrade or uninstall almost always finds it running.
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.xml"

[Icons]
Name: "{group}\Auto Wi-Fi Switcher"; Filename: "{app}\AutoWiFiSwitcher.exe"
Name: "{group}\Uninstall Auto Wi-Fi Switcher"; Filename: "{uninstallexe}"

[Registry]
; Always start at sign-in: a tray watcher that is not running does nothing.
; HKA, not HKCU: setup is elevated, and if a standard user types an admin's password,
; HKCU is the admin's hive. HKA is HKLM in administrative install mode.
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
    ValueName: "Auto Wi-Fi Switcher"; ValueData: """{app}\AutoWiFiSwitcher.exe"""; \
    Flags: uninsdeletevalue

[Run]
Filename: "{app}\AutoWiFiSwitcher.exe"; Description: "Launch Auto Wi-Fi Switcher"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
; Restart Manager cannot close a tray app with no visible window; end it before files are removed.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM AutoWiFiSwitcher.exe"; Flags: runhidden; RunOnceId: "KillApp"

[Code]
const
  DotNetUrl = 'https://aka.ms/dotnet/10.0/dotnet-runtime-win-x64.exe';
  DotNetFile = 'dotnet-runtime-win-x64.exe';
  WinAppSdkUrl = 'https://aka.ms/windowsappsdk/2.0/latest/windowsappruntimeinstall-x64.exe';
  WinAppSdkFile = 'WindowsAppRuntimeInstall-x64.exe';

var
  DownloadPage: TDownloadWizardPage;

function PathPatternExists(const Pattern: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant(Pattern), FindRec);
  if Result then
    FindClose(FindRec);
end;

{ runtimeconfig.json asks for Microsoft.NETCore.App 10.0.0; any 10.0.x satisfies it. }
function DotNetRuntimeMissing: Boolean;
begin
  Result := not PathPatternExists('{commonpf64}\dotnet\shared\Microsoft.NETCore.App\10.*');
end;

{ The unpackaged app is bootstrapped into the Windows App SDK 2.x framework package. }
function WindowsAppSdkMissing: Boolean;
begin
  Result := not PathPatternExists('{commonpf64}\WindowsApps\Microsoft.WindowsAppRuntime.2_*_x64__8wekyb3d8bbwe');
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), @OnDownloadProgress);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID <> wpReady then
    Exit;
  if not (DotNetRuntimeMissing or WindowsAppSdkMissing) then
    Exit;

  DownloadPage.Clear;
  if DotNetRuntimeMissing then
    DownloadPage.Add(DotNetUrl, DotNetFile, '');
  if WindowsAppSdkMissing then
    DownloadPage.Add(WinAppSdkUrl, WinAppSdkFile, '');

  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      if not DownloadPage.AbortedByUser then
        SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
      Result := False;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

{ Returns '' on success, otherwise the message shown to the user. }
function RunPrerequisite(const FileName, Params, Title: String; var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if not Exec(ExpandConstant('{tmp}\' + FileName), Params, '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := Format('Could not start the %s installer: %s', [Title, SysErrorMessage(ResultCode)]);
    Exit;
  end;
  { 3010 means installed, reboot pending — not a failure. }
  if ResultCode = 3010 then
    NeedsRestart := True
  else if ResultCode <> 0 then
    Result := Format('%s installation failed with exit code %d.', [Title, ResultCode]);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  { An upgrade must not overwrite files of the running tray app. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AutoWiFiSwitcher.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

  Result := '';
  if DotNetRuntimeMissing then
  begin
    Result := RunPrerequisite(DotNetFile, '/install /quiet /norestart', '.NET 10 Runtime', NeedsRestart);
    if Result <> '' then
      Exit;
  end;
  if WindowsAppSdkMissing then
    Result := RunPrerequisite(WinAppSdkFile, '--quiet', 'Windows App Runtime 2.0', NeedsRestart);
end;
