; Inno Setup 6 – Installer für WhisperFlow (Arbeitstitel)
; Grundlage: Installer-Skript der alten App, angepasst: eigener Name und eigene AppId, keine Update-/GitHub-Verweise,
; keine Übernahme von Daten anderer Programme. Eigenständige EXE inkl. .NET-Laufzeit und whisper.cpp (Vulkan + CPU, ohne CUDA).

#define MyAppName "WhisperFlow"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppPublisher "WhisperFlow"
#define MyAppExeName "WhisperFlow.exe"
#ifndef PublishDir
  #define PublishDir "..\.local\publish\win-x64"
#endif
#ifndef AppIdValue
  ; Feste AppId von WhisperFlow – nie ändern, sonst wird bei Updates doppelt installiert.
  #define AppIdValue "{{6E2A9C47-1F3B-4D8E-A5C2-9B7D0E4F1A63}"
#endif
#ifndef DisplaySuffix
  #define DisplaySuffix ""
#endif
#ifndef OutputDir
  #define OutputDir "..\.local\installer"
#endif

[Setup]
; Abnahme-Tests (scripts\Test-Release.ps1) bauen mit eigener AppId, damit eine echte Installation unberührt bleibt.
AppId={#AppIdValue}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes
; Installation ohne Adminrechte (pro Nutzer); auf Wunsch für alle Nutzer
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename=WhisperFlow-Setup-{#MyAppVersion}
SetupIconFile=..\src\WhisperFlow.App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} (lokales Diktat){#DisplaySuffix}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
MinVersion=10.0.19041

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "runtimes\vulkan\linux-x64\*,runtimes\linux-x64\*,runtimes\win-arm64\*,runtimes\win-x86\*,runtimes\osx*\*,*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "Lokales Diktat für Windows – Sprache zu Text, ohne Cloud"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "Lokales Diktat für Windows – Sprache zu Text, ohne Cloud"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} jetzt starten"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\runtimes"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // Autostart-Eintrag, den WhisperFlow selbst setzen kann, immer entfernen
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'WhisperFlow');

    if not UninstallSilent() then
    begin
      DataDir := ExpandConstant('{localappdata}\WhisperFlow');
      if DirExists(DataDir) then
      begin
        if MsgBox('Sollen auch Ihre Daten gelöscht werden?' + #13#10#13#10 +
          'Ordner: ' + DataDir + #13#10 +
          '(Diktatverlauf, Notizen, Wörterbuch, Textbausteine, Einstellungen und heruntergeladene Sprachmodelle)' + #13#10#13#10 +
          'Bei „Nein“ bleiben sie für eine spätere Installation erhalten.',
          mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        begin
          DelTree(DataDir, True, True, True);
        end;
      end;
    end;
  end;
end;
