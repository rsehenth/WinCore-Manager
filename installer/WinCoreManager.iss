; WinCore Manager installer (Inno Setup 6.7 or newer). Built by tools\New-PortableRelease.ps1.
; The installer only copies files. It never installs the SensorHost service: the application does that,
; with its own consent step and UAC prompt, when a signed build has the administrative gate open.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z-rc.n
#endif
#ifndef NumericVersion
  #error Pass /DNumericVersion=x.y.z.n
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
LicenseFile=..\LICENSE
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\src\WinCoreManager\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern dynamic
WizardImageFile=assets\wizard-100.png,assets\wizard-150.png,assets\wizard-200.png
WizardSmallImageFile=assets\wizard-small-100.png,assets\wizard-small-150.png,assets\wizard-small-200.png
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
OutputDir={#OutputDir}
OutputBaseFilename=WinCoreManager-{#AppVersion}-win-x64-setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[CustomMessages]
en.StartMenuIcon=Create a Start menu shortcut
ptbr.StartMenuIcon=Criar atalho no menu Iniciar
en.AdvancedTitle=Advanced features
ptbr.AdvancedTitle=Recursos avançados
en.AdvancedSubtitle=Optional hardware monitoring component
ptbr.AdvancedSubtitle=Componente opcional de monitoramento de hardware
en.AdvancedText=WinCore Manager can configure a helper component for advanced hardware monitoring. That step asks for Windows administrator approval on its own, separately from this installation. You can use the program without it, with some limitations.%n%nNot available in this version: the helper components do not have a production Authenticode signature yet, so this installer does not install any service or driver.
ptbr.AdvancedText=O WinCore Manager pode configurar um componente auxiliar para monitoramento avançado de hardware. Essa etapa pede autorização de administrador do Windows à parte, separada desta instalação. Você pode usar o programa sem ele, com algumas limitações.%n%nAinda não disponível nesta versão: os componentes auxiliares não têm assinatura Authenticode de produção, por isso este instalador não instala serviço nem driver.
en.AdvancedConfigure=Configure advanced features
ptbr.AdvancedConfigure=Configurar recursos avançados
en.AdvancedSkip=Continue without configuring
ptbr.AdvancedSkip=Continuar sem configurar
en.AdvancedUnavailable=Advanced features cannot be configured in this version yet.%n%nNothing will be installed with administrator rights. WinCore Manager will show the option again when it first opens, and it stays available in Settings.
ptbr.AdvancedUnavailable=Os recursos avançados ainda não podem ser configurados nesta versão.%n%nNada será instalado com permissão de administrador. O WinCore Manager mostrará a opção de novo na primeira abertura, e ela continua disponível em Configurações.
en.SharedFolder=This folder is outside Program Files, so other users of this computer may be able to modify the program. Program Files is recommended for an all-users installation.%n%nUse this folder anyway?
ptbr.SharedFolder=Esta pasta fica fora de Arquivos de Programas, então outros usuários do computador podem conseguir alterar o programa. Para instalar para todos, o recomendado é Arquivos de Programas.%n%nUsar esta pasta mesmo assim?
en.RemoveData=Your settings, history, quarantined leftovers and backups of changes made by WinCore Manager are kept in:%n%n%1%n%nDelete them too? You will no longer be able to undo changes that depend on these backups.%n%nChoose No to keep them.
ptbr.RemoveData=Suas configurações, histórico, resíduos em quarentena e backups de alterações feitas pelo WinCore Manager ficam em:%n%n%1%n%nExcluir também? Não será mais possível desfazer alterações que dependem desses backups.%n%nEscolha Não para mantê-los.

[Tasks]
Name: "startmenuicon"; Description: "{cm:StartMenuIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Left out: the portable marker, the portable self-update manifest and its updater and recovery tool.
; An installed copy keeps its data in %LOCALAPPDATA%\WinCoreManager and is updated by running a newer installer.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; \
  Excludes: "\settings.json,\WinCoreManager.package.sha256,\Data,\Recovery,\WinCoreManager.Update.exe,\RECUPERACAO-RECOVERY.md"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: startmenuicon
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; postinstall entries run as the original user, so the interface never starts elevated.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  AdvancedPage: TInputOptionWizardPage;

procedure InitializeWizard;
begin
  AdvancedPage := CreateInputOptionPage(wpSelectTasks, CustomMessage('AdvancedTitle'),
    CustomMessage('AdvancedSubtitle'), CustomMessage('AdvancedText'), True, False);
  AdvancedPage.Add(CustomMessage('AdvancedConfigure'));
  AdvancedPage.Add(CustomMessage('AdvancedSkip'));
  if GetPreviousData('AdvancedFeatures', 'deferred') = 'requested' then
    AdvancedPage.SelectedValueIndex := 0
  else
    AdvancedPage.SelectedValueIndex := 1;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  { Recorded for a future signed build; the application asks again on first launch either way. }
  if AdvancedPage.SelectedValueIndex = 0 then
    SetPreviousData(PreviousDataKey, 'AdvancedFeatures', 'requested')
  else
    SetPreviousData(PreviousDataKey, 'AdvancedFeatures', 'deferred');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and IsAdminInstallMode and
     (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf}'))), Lowercase(AddBackslash(WizardDirValue))) <> 1) then
    Result := SuppressibleMsgBox(CustomMessage('SharedFolder'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) = IDYES
  else if (CurPageID = AdvancedPage.ID) and (AdvancedPage.SelectedValueIndex = 0) then
    SuppressibleMsgBox(CustomMessage('AdvancedUnavailable'), mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  { Personal data is removed only by explicit choice. An elevated uninstall may run under another account,
    so it never touches any profile. Silent uninstalls always keep the data. }
  if (CurUninstallStep <> usPostUninstall) or IsAdminInstallMode or UninstallSilent then
    exit;
  DataDir := ExpandConstant('{localappdata}\WinCoreManager');
  if DirExists(DataDir) and
     (MsgBox(FmtMessage(CustomMessage('RemoveData'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    DelTree(DataDir, True, True, True);
end;
