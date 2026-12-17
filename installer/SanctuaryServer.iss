; Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
; Project Sanctuary Server Windows Installer (Inno Setup 6.x)
; Build via:
;   pwsh -File publish.ps1 -Version 2.1.0
;   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DAppVersion=2.1.0 /DStageDir=..\dist\win-x64 /DOutDir=..\dist installer\SanctuaryServer.iss

#ifndef AppVersion
  #define AppVersion "2.3.0"
#endif
#ifndef StageDir
  #define StageDir "..\dist\win-x64"
#endif
#ifndef OutDir
  #define OutDir "..\dist"
#endif

[Setup]
AppId={{7A4E2F91-8D3C-4B65-A912-3F8C6E5B2D40}
AppName=Project Sanctuary Server
AppVersion={#AppVersion}
AppVerName=Project Sanctuary Server {#AppVersion}
AppPublisher=Barrer Software (Ash Forge)
AppPublisherURL=https://ash-forge.com
AppSupportURL=https://github.com/ash-forge/sanctuary-server/issues
AppUpdatesURL=https://github.com/ash-forge/sanctuary-server/releases
VersionInfoCompany=Barrer Software (Ash Forge)
VersionInfoDescription=Project Sanctuary Server Setup - 100% Local Sovereign Fantasy & Companion AI Server
VersionInfoCopyright=Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
VersionInfoProductName=Project Sanctuary Server
VersionInfoProductTextVersion={#AppVersion}
VersionInfoVersion={#AppVersion}.0
DefaultDirName={autopf}\Sanctuary Server
DefaultGroupName=Project Sanctuary Server
AllowNoIcons=yes
DisableWelcomePage=no
OutputDir={#OutDir}
OutputBaseFilename=SanctuaryServer-Setup-v{#AppVersion}-win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dark
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesEnvironment=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
BeveledLabel=Ash Forge | Barrer Software (ash-forge.com)
WelcomeLabel1=Welcome to [name] Setup
WelcomeLabel2=This will install [name/ver] on your computer.%n%nProject Sanctuary Server is a 100% standalone, unrestricted, zero-telemetry Fantasy & Companion AI Server — bundling:%n• Sanctuary Server + 25 Studio-Lit Companions + Sovereign Model Hub (huggingface.co/haven-ai-companion)%n• Haven C++ Engine (haven-server.exe) — Bare-metal ISO C++20 LLM, Vision & 64-bit HMB%n• Haven Diffusion Engine (haven-diff-server.exe) — Clean-room SD1.5 / SDXL / FLUX + Multi-LoRA%n• Haven Neural Voice Engine (haven-voice-server.exe) — Local Kokoro-82M neural speech%n%nNo Haven Server, .NET, or Python installation is required.

[Types]
Name: "full"; Description: "Full Standalone Sanctuary (Recommended — All 3 Bare-Metal Engines)"
Name: "custom"; Description: "Custom Installation (Choose Bundled Engines)"; Flags: iscustom

[Components]
Name: "core"; Description: "Project Sanctuary Server — Web UI, 25 Companions, 64-bit HMB & Model Hub"; Types: full custom; Flags: fixed
Name: "llm"; Description: "Haven C++ LLM Engine (haven-server.exe)"; Types: full
Name: "diffusion"; Description: "Haven Diffusion Image Engine (haven-diff-server.exe)"; Types: full
Name: "voice"; Description: "Haven Neural Voice Engine (haven-voice-server.exe)"; Types: full

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "addtopath"; Description: "Add sanctuary-server to PATH"; GroupDescription: "System Integration:"

[Files]
Source: "{#StageDir}\sanctuary-server.exe"; DestDir: "{app}"; Components: core; Flags: ignoreversion
Source: "{#StageDir}\appsettings.json"; DestDir: "{app}"; Components: core; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#StageDir}\appsettings.example.json"; DestDir: "{app}"; Components: core; Flags: ignoreversion
Source: "{#StageDir}\README.md"; DestDir: "{app}"; Components: core; Flags: ignoreversion
Source: "{#StageDir}\wwwroot\*"; DestDir: "{app}\wwwroot"; Components: core; Flags: ignoreversion recursesubdirs createallsubdirs

; Bundled Bare-Metal ISO C++20 Engines + LLVM-MinGW UCRT Runtime DLLs (Zero-CLI Standalone Sanctuary)
Source: "{#StageDir}\bin\*.dll"; DestDir: "{app}\bin"; Components: llm or diffusion or voice; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#StageDir}\bin\haven-server.exe"; DestDir: "{app}\bin"; Components: llm; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#StageDir}\bin\haven-diff-server.exe"; DestDir: "{app}\bin"; Components: diffusion; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#StageDir}\bin\haven-voice-server.exe"; DestDir: "{app}\bin"; Components: voice; Flags: ignoreversion skipifsourcedoesntexist

[Dirs]
Name: "{app}\bin"
Name: "{app}\wwwroot\uploads"; Flags: uninsneveruninstall
Name: "{app}\wwwroot\avatars"; Flags: uninsneveruninstall
Name: "{%USERPROFILE}\HavenSuite\models\llm"
Name: "{%USERPROFILE}\HavenSuite\models\diffusion"
Name: "{%USERPROFILE}\HavenSuite\models\loras"

[Icons]
Name: "{group}\Project Sanctuary Server (Open Web UI)"; Filename: "{app}\sanctuary-server.exe"; Parameters: "--open"; WorkingDir: "{app}"; Comment: "Start Sanctuary Server and open http://127.0.0.1:5200"
Name: "{group}\Project Sanctuary Server (Headless)"; Filename: "{app}\sanctuary-server.exe"; WorkingDir: "{app}"; Comment: "Start Sanctuary Server without auto-opening a browser"
Name: "{group}\Uninstall Project Sanctuary Server"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Project Sanctuary Server"; Filename: "{app}\sanctuary-server.exe"; Parameters: "--open"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\sanctuary-server.exe"; Parameters: "--open"; WorkingDir: "{app}"; Description: "Launch Project Sanctuary Server and open Web UI"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
procedure EnvAddPath(PathToAdd: string);
var
  RootKey: Integer;
  SubKey, Paths: string;
begin
  if IsAdminInstallMode then begin
    RootKey := HKEY_LOCAL_MACHINE;
    SubKey := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment';
  end else begin
    RootKey := HKEY_CURRENT_USER;
    SubKey := 'Environment';
  end;
  if not RegQueryStringValue(RootKey, SubKey, 'Path', Paths) then Paths := '';
  if Pos(';' + Uppercase(PathToAdd) + ';', ';' + Uppercase(Paths) + ';') > 0 then Exit;
  if (Length(Paths) > 0) and (Paths[Length(Paths)] <> ';') then Paths := Paths + ';';
  Paths := Paths + PathToAdd;
  RegWriteExpandStringValue(RootKey, SubKey, 'Path', Paths);
end;

procedure EnvRemovePath(PathToRemove: string);
var
  RootKey, P: Integer;
  SubKey, Paths, UpperPath, UpperTarget: string;
begin
  if IsAdminInstallMode then begin
    RootKey := HKEY_LOCAL_MACHINE;
    SubKey := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment';
  end else begin
    RootKey := HKEY_CURRENT_USER;
    SubKey := 'Environment';
  end;
  if not RegQueryStringValue(RootKey, SubKey, 'Path', Paths) then Exit;
  UpperPath := ';' + Uppercase(Paths) + ';';
  UpperTarget := ';' + Uppercase(PathToRemove) + ';';
  P := Pos(UpperTarget, UpperPath);
  if P = 0 then Exit;
  Delete(Paths, P, Length(PathToRemove) + 1);
  if (Length(Paths) > 0) and (Paths[Length(Paths)] = ';') then Delete(Paths, Length(Paths), 1);
  if (Length(Paths) > 0) and (Paths[1] = ';') then Delete(Paths, 1, 1);
  RegWriteExpandStringValue(RootKey, SubKey, 'Path', Paths);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('addtopath') then
    EnvAddPath(ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    EnvRemovePath(ExpandConstant('{app}'));
end;
