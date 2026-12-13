; WinCore Manager installer. Built with the pinned Inno Setup 7.1.1 x64 compiler.
; The installer only copies files. It never installs the SensorHost service: the application does that,
; with its own consent step and UAC prompt, when a signed build has the administrative gate open.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z or x.y.z-rc.n
#endif
#ifndef NumericVersion
  #error Pass /DNumericVersion=x.y.z.n
#endif
#ifndef OrderVersion
  #error Pass /DOrderVersion=<zero-padded version order>
#endif
#ifndef SourceDir
  #error Pass /DSourceDir=<published portable folder>
#endif
#ifndef OutputDir
  #error Pass /DOutputDir=<release folder>
#endif

#define AppName "WinCore Manager"
#define AppExe "WinCoreManager.exe"
#define RepositoryUrl "https://github.com/rsehenth/WinCore-Manager"

[Setup]
AppId={{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Lucas Sehnem
AppPublisherURL={#RepositoryUrl}
AppSupportURL={#RepositoryUrl}/issues
AppUpdatesURL={#RepositoryUrl}/releases
AppCopyright=Copyright (c) 2026 Lucas Sehnem
VersionInfoVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
ShowLanguageDialog=yes
LicenseFile=..\LICENSE
PrivilegesRequired=admin
SetupArchitecture=x64
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
AppendDefaultDirName=no
AllowRootDirectory=no
SetupMutex=Global\WinCoreManager.Setup
DisableDirPage=auto
MinVersion=10.0
SetupIconFile=..\src\WinCoreManager\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern dynamic
WizardImageFile=assets\wizard-100.png,assets\wizard-150.png,assets\wizard-200.png
WizardSmallImageFile=assets\wizard-small-100.png,assets\wizard-small-150.png,assets\wizard-small-200.png
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
AllowCancelDuringInstall=no
TimeStampsInUTC=yes
TouchDate=2000-01-01
TouchTime=00:00
RestartApplications=no
SetupLogging=yes
OutputDir={#OutputDir}
OutputBaseFilename=WinCoreManager-{#AppVersion}-win-x64-setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
en.InvalidDestination=Choose a new folder directly inside 64-bit Program Files. Use letters, digits, spaces, hyphens or underscores.
es.InvalidDestination=Elija una carpeta nueva directamente en Archivos de programa de 64 bits. Use letras, números, espacios, guiones o guiones bajos.
ptbr.InvalidDestination=Escolha uma nova pasta diretamente em Arquivos de Programas (64 bits). Use letras, números, espaços, hífens ou sublinhados.
en.UnsafeDestination=This folder already exists or contains a redirected path. Choose a new protected folder.
es.UnsafeDestination=La carpeta ya existe o contiene una ruta redirigida. Elija una carpeta protegida nueva.
ptbr.UnsafeDestination=A pasta já existe ou contém um caminho redirecionado. Escolha uma nova pasta protegida.
en.CloseWinCore=Close every installed WinCore Manager window, including copies running in the notification area, and try again.
es.CloseWinCore=Cierre las instancias instaladas de WinCore Manager, incluidas las que estén en el área de notificación, y vuelva a intentarlo.
ptbr.CloseWinCore=Feche todas as instâncias instaladas do WinCore Manager, inclusive na área de notificação, e tente novamente.
en.InstallFailed=Setup could not prepare the installation. Run the same installer again to resume.
es.InstallFailed=No se pudo preparar la instalación. Ejecute de nuevo el mismo instalador para reanudarla.
ptbr.InstallFailed=A instalação não pôde ser preparada. Execute o mesmo instalador novamente para retomar.
en.ExistingDestination=Use the directory registered for this installation: %1
es.ExistingDestination=Use la carpeta registrada para esta instalación: %1
ptbr.ExistingDestination=Use a pasta registrada para esta instalação: %1
en.Downgrade=This installer is older than the installed copy. Use the current or a newer installer.
es.Downgrade=Este instalador es anterior a la copia instalada. Use el instalador actual o uno más reciente.
ptbr.Downgrade=Este instalador é anterior à versão instalada. Use o instalador atual ou um mais recente.
en.NoInstallation=The update could not find an existing machine installation.
es.NoInstallation=La actualización no encontró una instalación en este equipo.
ptbr.NoInstallation=A atualização não encontrou uma instalação existente neste computador.
en.LegacyInstallation=An installation made by an earlier WinCore Manager setup was found in %1. Uninstall it from Installed apps, then run this installer again. Your profile data is kept.
es.LegacyInstallation=Se encontró en %1 una instalación hecha por un instalador anterior de WinCore Manager. Desinstálela desde Aplicaciones instaladas y vuelva a ejecutar este instalador. Sus datos de perfil se conservan.
ptbr.LegacyInstallation=Foi encontrada em %1 uma instalação feita por um instalador anterior do WinCore Manager. Desinstale-a em Aplicativos instalados e execute este instalador novamente. Os dados do seu perfil são preservados.
en.UnverifiedInstallation=Setup could not verify that this folder belongs to this WinCore Manager installation. Nothing was removed.
es.UnverifiedInstallation=No se pudo comprobar que esta carpeta pertenece a esta instalación de WinCore Manager. No se quitó nada.
ptbr.UnverifiedInstallation=Não foi possível comprovar que esta pasta pertence a esta instalação do WinCore Manager. Nada foi removido.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs touch; \
  Excludes: "\settings.json,\WinCoreManager.package.sha256,\WinCoreManager.package.sha256.sig,\Data,\Recovery,\WinCoreManager.Update.exe,\RECUPERACAO-RECOVERY.md"

[Icons]
Name: "{commonprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{commondesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[UninstallDelete]
Type: files; Name: "{app}\WinCoreManager.installing"
Type: files; Name: "{app}\WinCoreManager.installed"
Type: dirifempty; Name: "{app}"

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--setup-finish"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser unchecked; Check: CanLaunchAfterSetup

[Code]
const
  DeploymentKey = 'Software\WinCoreManager\Deployment';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1';
  Marker = 'WinCoreManager.installed';
  Pending = 'WinCoreManager.installing';
  InstalledStartup = 'WinCoreManager.Installed';
  RunSubkey = '\Software\Microsoft\Windows\CurrentVersion\Run';
  StartupApprovalSubkey = '\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  InvalidHandle = -1;
  { DestinationError modes }
  ModeInstall = 0;
  ModeUpdate = 1;
  ModeUninstall = 2;

var
  Lease: THandle;
  UpdateSignal: THandle;
  ApplicationUpdate: Boolean;

function OpenLease(const Name: string; Access, Share: Cardinal; Security: NativeUInt; Creation, Flags: Cardinal;
  Template: THandle): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function ReleaseLease(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function Attributes(const Name: string): Integer;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function CreateSignal(Security: NativeUInt; ManualReset, InitialState: Integer; const Name: string): THandle;
  external 'CreateEventW@kernel32.dll stdcall';

function IsUpdateId(const Value: string): Boolean;
var
  I: Integer;
begin
  Result := Length(Value) = 32;
  if Result then
    for I := 1 to 32 do
      if Pos(Value[I], '0123456789abcdef') = 0 then Result := False;
end;

function SafeTree(const Directory: string): Boolean;
var
  Item: TFindRec;
  Name: string;
begin
  Result := False;
  if (Attributes(Directory) and FILE_ATTRIBUTE_REPARSE_POINT) <> 0 then exit;
  if FindFirst(AddBackslash(Directory) + '*', Item) then
  try
    repeat
      if (Item.Name <> '.') and (Item.Name <> '..') then
      begin
        if (Item.Attributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0 then exit;
        if (Item.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Name := AddBackslash(Directory) + Item.Name;
          if not SafeTree(Name) then exit;
        end;
      end;
    until not FindNext(Item);
  finally
    FindClose(Item);
  end;
  Result := True;
end;

function HasMarker(const Directory: string): Boolean;
var
  MarkerAttributes: Integer;
begin
  MarkerAttributes := Attributes(AddBackslash(Directory) + Marker);
  Result := (MarkerAttributes <> -1) and
    ((MarkerAttributes and (FILE_ATTRIBUTE_DIRECTORY or FILE_ATTRIBUTE_REPARSE_POINT)) = 0);
end;

function DestinationError(const Directory: string; Mode: Integer): string;
var
  Name, Owned, Registered, ProgramFiles: string;
  I, RootAttributes: Integer;
begin
  Result := CustomMessage('InvalidDestination');
  ProgramFiles := ExpandConstant('{commonpf64}');
  RootAttributes := Attributes(ProgramFiles);
  if (RootAttributes = -1) or ((RootAttributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0) or
     (CompareText(ExtractFileDir(Directory), ProgramFiles) <> 0) then exit;
  Name := ExtractFileName(Directory);
  if (Length(Name) = 0) or (Length(Name) > 80) or (Trim(Name) <> Name) then exit;
  for I := 1 to Length(Name) do
    if Pos(Name[I], 'abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 _-') = 0 then exit;
  { Reject DOS device paths before creating anything. }
  if (CompareText(Name, 'CON') = 0) or (CompareText(Name, 'PRN') = 0) or
     (CompareText(Name, 'AUX') = 0) or (CompareText(Name, 'NUL') = 0) or
     ((Length(Name) = 4) and ((CompareText(Copy(Name, 1, 3), 'COM') = 0) or
                             (CompareText(Copy(Name, 1, 3), 'LPT') = 0))) then exit;

  Owned := '';
  Registered := '';
  RegQueryStringValue(HKLM64, DeploymentKey, 'Path', Owned);
  RegQueryStringValue(HKLM64, UninstallKey, 'Inno Setup: App Path', Registered);
  if (Owned = '') and (Registered <> '') then
  begin
    { Deployment\Path is gone (an interrupted uninstall removes registry entries before [UninstallDelete]). Only the
      admin-only marker that this installer generation creates in the registered folder proves the Inno entry is ours. }
    if not HasMarker(Registered) then
    begin
      if Mode = ModeUninstall then
        Result := CustomMessage('UnverifiedInstallation')
      else
        Result := FmtMessage(CustomMessage('LegacyInstallation'), [Registered]);
      exit;
    end;
    Owned := Registered;
  end;
  if (Owned <> '') and (CompareText(Directory, Owned) <> 0) then
  begin
    Result := FmtMessage(CustomMessage('ExistingDestination'), [Owned]);
    exit;
  end;
  Result := CustomMessage('UnsafeDestination');
  if (Registered <> '') and (CompareText(Registered, Owned) <> 0) then exit;
  if (Attributes(Directory) <> -1) then
  begin
    if (Owned = '') or not DirExists(Directory) or not SafeTree(Directory) then exit;
  end;
  if (Mode <> ModeInstall) and ((Owned = '') or not DirExists(Directory)) then
  begin
    if Mode = ModeUninstall then
      Result := CustomMessage('UnverifiedInstallation')
    else
      Result := CustomMessage('NoInstallation');
    exit;
  end;
  Result := '';
end;

function InitializeSetup: Boolean;
var
  Index: Integer;
  Id: string;
begin
  Lease := InvalidHandle;
  UpdateSignal := 0;
  Id := '';
  for Index := 1 to ParamCount do
  begin
    if CompareText(ParamStr(Index), '/WINCOREUPDATE') = 0 then ApplicationUpdate := True;
    if CompareText(Copy(ParamStr(Index), 1, 17), '/WINCOREUPDATEID=') = 0 then Id := Copy(ParamStr(Index), 18, 32);
  end;
  { The application waits for this event before closing. Only an elevated Setup creates it, so a refused UAC prompt
    leaves the application open. }
  if ApplicationUpdate and IsAdmin and IsUpdateId(Id) then
    UpdateSignal := CreateSignal(0, 1, 1, 'Local\WinCoreManager.UpdateSetup.' + Id);
  Result := True;
end;

function SetupMode: Integer;
begin
  if ApplicationUpdate then
    Result := ModeUpdate
  else
    Result := ModeInstall;
end;

function CanLaunchAfterSetup: Boolean;
begin
  Result := not ApplicationUpdate;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Error: string;
begin
  Result := True;
  if CurPageID <> wpSelectDir then exit;
  Error := DestinationError(WizardDirValue, SetupMode);
  if Error = '' then exit;
  Result := False;
  SuppressibleMsgBox(Error, mbError, MB_OK, IDOK);
end;

function PrepareInstallation: string;
var
  Directory, PreviousVersion: string;
  Attempt: Integer;
begin
  Directory := WizardDirValue;
  Result := DestinationError(Directory, SetupMode);
  if Result <> '' then exit;
  if RegQueryStringValue(HKLM64, DeploymentKey, 'Version', PreviousVersion) and
     (CompareText(PreviousVersion, '{#OrderVersion}') > 0) then
  begin
    Result := CustomMessage('Downgrade');
    exit;
  end;

  Result := CustomMessage('InstallFailed');
  if not RegWriteStringValue(HKLM64, DeploymentKey, 'Path', Directory) then exit;
  if not ForceDirectories(Directory) or not SafeTree(Directory) then exit;

  { OPEN_ALWAYS with generic write. Every live app holds a read handle without write/delete sharing. }
  for Attempt := 0 to 299 do
  begin
    Lease := OpenLease(AddBackslash(Directory) + Marker, $40000000, 0, 0, 4, $00200080, 0);
    if (Lease <> InvalidHandle) or not ApplicationUpdate then break;
    Sleep(100);
  end;
  if Lease = InvalidHandle then
  begin
    Result := CustomMessage('CloseWinCore');
    exit;
  end;
  if not SaveStringToFile(AddBackslash(Directory) + Pending, '{#AppVersion}', False) then
  begin
    ReleaseLease(Lease);
    Lease := InvalidHandle;
    exit;
  end;
  Result := '';
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
begin
  Result := PrepareInstallation;
  { Silent runs suppress the message box; the log keeps the reason for support and the lifecycle test. }
  if Result <> '' then Log('Installation refused: ' + Result);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  if not RegWriteStringValue(HKLM64, DeploymentKey, 'Version', '{#OrderVersion}') or
     not DeleteFile(ExpandConstant('{app}\') + Pending) then
    RaiseException(CustomMessage('InstallFailed'));
  if Lease <> InvalidHandle then ReleaseLease(Lease);
  Lease := InvalidHandle;
  if not ApplicationUpdate then exit;
  { The application starts Setup without elevation, so the original user is the standard token that asked for the
    update. The app's --setup-finish entry exits at once if that token turns out to be privileged. }
  try
    if ExecAsOriginalUser(ExpandConstant('{app}\{#AppExe}'), '--setup-finish', ExpandConstant('{app}'),
       SW_SHOWNORMAL, ewNoWait, ResultCode) then
      Log('Reopened WinCore Manager as the original user.')
    else
      Log('Could not reopen WinCore Manager after the update.');
  except
    Log('Could not reopen WinCore Manager after the update: ' + GetExceptionMessage);
  end;
end;

procedure DeinitializeSetup;
begin
  if Lease <> InvalidHandle then ReleaseLease(Lease);
  if UpdateSignal <> 0 then ReleaseLease(UpdateSignal);
end;

function InitializeUninstall: Boolean;
var
  Error, Directory: string;
begin
  Lease := InvalidHandle;
  Directory := ExpandConstant('{app}');
  Error := DestinationError(Directory, ModeUninstall);
  if Error = '' then
  begin
    { Share deletion with the uninstaller, while excluding readers until the uninstall finishes. }
    Lease := OpenLease(AddBackslash(Directory) + Marker, $40000000, 4, 0, 3, $00200080, 0);
    if Lease = InvalidHandle then Error := CustomMessage('CloseWinCore');
  end;
  Result := Error = '';
  if not Result then
  begin
    Log('Uninstallation refused: ' + Error);
    SuppressibleMsgBox(Error, mbError, MB_OK, IDOK);
  end;
end;

procedure RemoveInstalledStartup;
var
  Profiles: TArrayOfString;
  I: Integer;
  Command, Expected, ProfileRun: string;
begin
  Expected := '"' + ExpandConstant('{app}\{#AppExe}') + '" --windows-startup';
  if not RegGetSubkeyNames(HKU, '', Profiles) then
  begin
    Log('Could not enumerate loaded profiles for startup cleanup.');
    exit;
  end;
  for I := 0 to GetArrayLength(Profiles) - 1 do
  begin
    { Only loaded user hives. Compare the literal command and never touch the portable value. }
    if (Pos('S-1-', Profiles[I]) <> 1) or (Pos('_', Profiles[I]) <> 0) then continue;
    ProfileRun := Profiles[I] + RunSubkey;
    if not RegQueryStringValue(HKU, ProfileRun, InstalledStartup, Command) then continue;
    if CompareText(Command, Expected) <> 0 then continue;
    if not RegDeleteValue(HKU, ProfileRun, InstalledStartup) then
      Log('Could not remove the installed startup entry.')
    else if RegValueExists(HKU, Profiles[I] + StartupApprovalSubkey, InstalledStartup) then
      if not RegDeleteValue(HKU, Profiles[I] + StartupApprovalSubkey, InstalledStartup) then
        Log('Could not remove the installed startup approval value.');
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  { From here an interruption leaves a partial folder: the app refuses to start it and Setup can repair it. }
  if Step = usUninstall then
    if not SaveStringToFile(ExpandConstant('{app}\') + Pending, 'uninstall', False) then
      Log('Could not mark the uninstallation as pending.');
  if Step = usPostUninstall then
  begin
    RemoveInstalledStartup;
    RegDeleteKeyIfEmpty(HKLM64, DeploymentKey);
  end;
end;

procedure DeinitializeUninstall;
begin
  if Lease <> InvalidHandle then ReleaseLease(Lease);
end;

[Registry]
Root: HKLM64; Subkey: "Software\WinCoreManager\Deployment"; ValueType: none; Flags: uninsdeletekeyifempty
Root: HKLM64; Subkey: "Software\WinCoreManager\Deployment"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletevalue
Root: HKLM64; Subkey: "Software\WinCoreManager\Deployment"; ValueType: string; ValueName: "Version"; ValueData: "{#OrderVersion}"; Flags: uninsdeletevalue
