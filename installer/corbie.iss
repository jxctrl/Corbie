#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#ifndef PublishDir
  ; The self-contained publish of Vision.Desktop (tools\Build-Installer.ps1 creates it).
  #define PublishDir "..\artifacts\pc"
#endif

#define AppName "Corbie"
#define AppPublisher "Corbie contributors"
#ifndef AppUrl
  ; tools\Build-Installer.ps1 passes the real address (from src\Vision.Desktop\AppLinks.cs).
  #define AppUrl "https://github.com/jxctrl/Corbie"
#endif
#define AppExe "Corbie.exe"
; The name Teams, Zoom, Discord, Telegram, Google Meet ... list for the virtual camera (the display name of the DirectShow filter's registration).
#define CameraName "Corbie Virtual Camera"
#define FramesPort "5000"
#define DiscoveryPort "5001"

[Setup]
; Not the original Vision's id, so Corbie installs next to it instead of replacing it.
AppId={{D420B81F-DBB1-4C34-8E4A-3CCAC0880397}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=Copyright (C) 2026 Adam Osmański. Modifications Copyright (C) 2026 Corbie contributors.
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\Vision.Desktop\Assets\appicon.ico
LicenseFile=..\LICENSE
OutputDir=..\artifacts
OutputBaseFilename=Corbie-Setup-{#AppVersion}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Administrator rights are needed for exactly two things: registering the DirectShow filter of the virtual camera
; (machine-wide, so Teams, Zoom, Discord and the browsers can see it) and installing the Visual C++ runtime.
PrivilegesRequired=admin
SetupLogging=yes
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} setup
CloseApplications=yes
CloseApplicationsFilter=*.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "czech"; MessagesFile: "compiler:Languages\Czech.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[CustomMessages]
RegisterCamera=Registering the virtual camera...
ConfigureFirewall=Configuring the firewall...
InstallVCRedist=Installing the Microsoft Visual C++ runtime...
UninstallDataQuestion=Also delete your Corbie settings and the saved empty-room pictures (room calibration)?%n%nThey are stored in %1.
polish.RegisterCamera=Rejestruję kamerę wirtualną...
polish.ConfigureFirewall=Konfiguruję zaporę...
polish.InstallVCRedist=Instaluję środowisko uruchomieniowe Microsoft Visual C++...
polish.UninstallDataQuestion=Usunąć też ustawienia Corbie i zapisane zdjęcia pustego pokoju (kalibrację pokoju)?%n%nZnajdują się w %1.
french.RegisterCamera=Enregistrement de la caméra virtuelle...
french.ConfigureFirewall=Configuration du pare-feu...
german.RegisterCamera=Virtuelle Kamera wird registriert...
german.ConfigureFirewall=Firewall wird konfiguriert...
spanish.RegisterCamera=Registrando la cámara virtual...
spanish.ConfigureFirewall=Configurando el firewall...
brazilianportuguese.RegisterCamera=Registrando a câmera virtual...
brazilianportuguese.ConfigureFirewall=Configurando o firewall...
italian.RegisterCamera=Registrazione della fotocamera virtuale...
italian.ConfigureFirewall=Configurazione del firewall...
czech.RegisterCamera=Registrace virtuální kamery...
czech.ConfigureFirewall=Nastavování brány firewall...
turkish.RegisterCamera=Sanal kamera kaydediliyor...
turkish.ConfigureFirewall=Güvenlik duvarı yapılandırılıyor...
japanese.RegisterCamera=仮想カメラを登録しています...
japanese.ConfigureFirewall=ファイアウォールを構成しています...

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; Debug symbols and the DirectML debug layer are only useful to developers.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "softcam.dll,*.pdb,DirectML.Debug.dll,onnxruntime.lib"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#PublishDir}\softcam.dll"; DestDir: "{app}"; Flags: ignoreversion restartreplace uninsrestartdelete
#ifdef RedistFile
; onnxruntime.dll and softcam.dll need the Visual C++ runtime. softcam.dll is loaded by other programs, so it has to be installed system-wide.
Source: "{#RedistFile}"; DestDir: "{tmp}"; DestName: "vc_redist.x64.exe"; Flags: deleteafterinstall; Check: NeedsVCRedist
#endif
Source: "..\tools\Rename-VirtualCamera.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\third_party\softcam\LICENSE"; DestDir: "{app}\licenses"; DestName: "softcam-LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
#ifdef RedistFile
; Before regsvr32: loading softcam.dll fails without the runtime.
Filename: "{tmp}\vc_redist.x64.exe"; Parameters: "/install /quiet /norestart"; \
  StatusMsg: "{cm:InstallVCRedist}"; Flags: waituntilterminated; Check: NeedsVCRedist
#endif
Filename: "{sys}\regsvr32.exe"; Parameters: "/s ""{app}\softcam.dll"""; \
  StatusMsg: "{cm:RegisterCamera}"; Flags: runhidden waituntilterminated
; Video-call apps list the camera as "Corbie Virtual Camera" instead of the stock "DirectShow Softcam". Only the display name changes;
; the filter, its CLSID and the DLL stay the ones the original Vision uses, so both keep working. regsvr32 (above) always resets the
; name, which is why this step runs after it, and why uninstalling re-registers the original Vision's copy (see CurUninstallStepChanged).
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Rename-VirtualCamera.ps1"" -NoElevate -Name ""{#CameraName}"""; \
  Flags: runhidden waituntilterminated

Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Corbie (frames)"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Corbie (discovery)"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; \
  Parameters: "advfirewall firewall add rule name=""Corbie (frames)"" dir=in action=allow protocol=TCP localport={#FramesPort} profile=private program=""{app}\{#AppExe}"""; \
  StatusMsg: "{cm:ConfigureFirewall}"; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; \
  Parameters: "advfirewall firewall add rule name=""Corbie (discovery)"" dir=in action=allow protocol=UDP localport={#DiscoveryPort} profile=private program=""{app}\{#AppExe}"""; \
  Flags: runhidden waituntilterminated

Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[UninstallRun]
; The original Vision registers the very same virtual camera filter: do not take it away from it (see CurUninstallStepChanged).
Filename: "{sys}\regsvr32.exe"; Parameters: "/u /s ""{app}\softcam.dll"""; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterSoftcam"; Check: NoOriginalVisionInstalled
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Corbie (frames)"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveFirewallFrames"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Corbie (discovery)"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveFirewallDiscovery"

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

const
  OriginalVisionKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{1558DABA-E54F-4EA2-8396-BDFACDA4CD25}_is1';

{ Corbie and the original Vision use the same Softcam virtual camera registration. Where the original is installed, or '' }
function OriginalVisionSoftcam: String;
var
  Dir: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM64, OriginalVisionKey, 'InstallLocation', Dir) then
    if FileExists(AddBackslash(Dir) + 'softcam.dll') then
      Result := AddBackslash(Dir) + 'softcam.dll';
end;

function NoOriginalVisionInstalled: Boolean;
begin
  Result := OriginalVisionSoftcam = '';
end;

{ The native libraries were built with the Visual C++ 14.5x toolset and need a runtime at least that new. }
function NeedsVCRedist: Boolean;
var
  Installed, Major, Minor: Cardinal;
begin
  Result := True;
  if RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Installed) and
     RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Major', Major) and
     RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Minor', Minor) then
    Result := not ((Installed = 1) and (Major = 14) and (Minor >= 52));
end;

{ Settings and the empty-room pictures belong to the user: they stay unless the person says otherwise (never in a silent uninstall). }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir, Original: String;
  ResultCode: Integer;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { Our copy of the filter is gone: point the shared registration back at the original Vision's copy. }
    Original := OriginalVisionSoftcam;
    if Original <> '' then
      Exec(ExpandConstant('{sys}\regsvr32.exe'), '/s "' + Original + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    DataDir := ExpandConstant('{userappdata}\Corbie');
    if DirExists(DataDir) and not UninstallSilent then
      if MsgBox(FmtMessage(CustomMessage('UninstallDataQuestion'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;
