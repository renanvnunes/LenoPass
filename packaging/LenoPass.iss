; Instalador do LenoPass para Windows (Inno Setup 6).
; Normalmente chamado pelo build-windows.ps1 -Installer, que passa a versão e as pastas:
;   ISCC /DAppVersion=0.1.0 /DSourceDir=..\dist\LenoPass_0.1.0_win-x64 /DOutputDir=..\dist LenoPass.iss
;
; Instala só para o usuário atual (em %LOCALAPPDATA%\Programs, sem pedir administrador); o
; assistente oferece instalar para todos os usuários, se preferir.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\LenoPass_" + AppVersion + "_win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define AppName "LenoPass"
#define AppExe "LenoPass.exe"

[Setup]
; O AppId identifica o app entre versões (atualizar em vez de instalar duplicado): nunca mude
AppId={{AA688AD2-CA68-461F-96DE-5D513FB0C881}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Renan Nunes
AppCopyright=© 2026 Renan Nunes
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalador do {#AppName}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=LenoPass_{#AppVersion}_win-x64-setup
SetupIconFile=LenoPass.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Fecha o LenoPass aberto antes de trocar o executável (Restart Manager do Windows)
CloseApplications=yes

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Gerenciador de senhas"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; Atualização silenciosa (feita pelo próprio app): abre o LenoPass de novo
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent

; As preferências em %APPDATA%\LenoPass ficam na desinstalação (o cofre está no servidor)
