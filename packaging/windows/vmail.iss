; Installer di VMail per Windows 10/11 (Inno Setup 6).
; Compilare con:  iscc /DAppVersion=1.1.0 /DSourceDir=..\..\dist\win-x64 /DArch=x64 packaging\windows\vmail.iss
; (packaging\windows\build.ps1 esegue publish + iscc in un colpo solo)

#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\dist\win-x64"
#endif
#ifndef Arch
  #define Arch "x64"
#endif

[Setup]
AppId={{6E0B5D8F-3C1A-4F7E-9B6D-2A5C8E1F4D70}
AppName=VMail
AppVersion={#AppVersion}
AppVerName=VMail {#AppVersion}
AppPublisher=_dpDev
AppPublisherURL=https://github.com/dariopacifici/VMail
AppSupportURL=https://github.com/dariopacifici/VMail/issues
DefaultDirName={autopf}\VMail
DefaultGroupName=VMail
DisableProgramGroupPage=yes
; Installazione per l'utente corrente senza diritti di amministratore (si può scegliere "per tutti").
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed={#Arch}compatible
ArchitecturesInstallIn64BitMode={#Arch}compatible
MinVersion=10.0.17763
OutputDir=..\..\dist
OutputBaseFilename=VMail-Setup-{#AppVersion}-win-{#Arch}
SetupIconFile=..\vmail.ico
UninstallDisplayIcon={app}\VMail.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Avvia VMail all'accesso a Windows (consigliato per posticipa e invio programmato)"; GroupDescription: "Avvio:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\VMail"; Filename: "{app}\VMail.exe"; AppUserModelID: "dpDev.VMail"; Comment: "Client per Gmail"
Name: "{autodesktop}\VMail"; Filename: "{app}\VMail.exe"; Tasks: desktopicon; AppUserModelID: "dpDev.VMail"
Name: "{userstartup}\VMail"; Filename: "{app}\VMail.exe"; Tasks: autostart

[Registry]
; Mittente delle notifiche toast (VMail lo registra comunque anche da solo all'avvio).
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\dpDev.VMail"; ValueType: string; ValueName: "DisplayName"; ValueData: "VMail"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\dpDev.VMail"; ValueType: string; ValueName: "IconUri"; ValueData: "{app}\vmail.png"

[Run]
Filename: "{app}\VMail.exe"; Description: "{cm:LaunchProgram,VMail}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/C taskkill /IM VMail.exe /F"; Flags: runhidden; RunOnceId: "StopVMail"
