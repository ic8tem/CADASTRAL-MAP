; Installatore di CADASTRAL-MAP (Inno Setup 6)
; Compilazione: eseguire build.ps1 dalla cartella principale, oppure
;   ISCC.exe /DMyAppVersion=1.10.0 installer\CadastralMap.iss
; dopo "dotnet publish" nella cartella publish\.

#ifndef MyAppVersion
  #define MyAppVersion "1.10.0"
#endif
#define MyAppName "CADASTRAL-MAP"
#define MyAppExe "CADASTRAL-MAP.exe"
#define MyAppAuthor "Costantino Cerrotta"

[Setup]
AppId={{6C1E7F52-8B0A-4C6B-9E3D-3F2A1D5C9B47}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppAuthor}
AppCopyright=© 2026 {#MyAppAuthor}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=Output
OutputBaseFilename={#MyAppName}-Setup-{#MyAppVersion}
SetupIconFile=..\src\CadastralMap.App\Assets\cadastral-map.ico
UninstallDisplayIcon={app}\{#MyAppExe}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[Tasks]
Name: "desktopicon"; Description: "Crea un collegamento sul desktop"; GroupDescription: "Collegamenti:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; programma d'installazione ufficiale Microsoft di WebView2 (usato anche dal pulsante "Ripara WebView2")
Source: "redist\MicrosoftEdgeWebview2Setup.exe"; DestDir: "{app}\redist"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "Avvia {#MyAppName}"; Flags: nowait postinstall skipifsilent
; dopo un aggiornamento automatico (installazione silenziosa) riapre il programma
Filename: "{app}\{#MyAppExe}"; Flags: nowait skipifnotsilent runasoriginaluser; Check: DaRiaprire

[Code]
{ /NORIAPRI: aggiornamento fatto alla chiusura del programma, che quindi non va riaperto }
function DaRiaprire(): Boolean;
begin
  Result := Pos('/NORIAPRI', Uppercase(GetCmdTail)) = 0;
end;

const
  WebView2Guid = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

{ WebView2 è installato se la voce "pv" esiste ed è una versione valida (non vuota e non 0.0.0.0). }
function ReadWebView2Version(): String;
var
  V: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', V) then Result := V
  else if RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', V) then Result := V
  else if RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\' + WebView2Guid, 'pv', V) then Result := V;
end;

function IsWebView2Valid(): Boolean;
var
  V: String;
begin
  V := ReadWebView2Version();
  Result := (V <> '') and (V <> '0.0.0.0');
end;

procedure InstallWebView2();
var
  ResultCode: Integer;
  Setup: String;
begin
  Setup := ExpandConstant('{app}\redist\MicrosoftEdgeWebview2Setup.exe');
  WizardForm.StatusLabel.Caption := 'Installazione o riparazione di Microsoft Edge WebView2…';
  if not Exec(Setup, '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log('Avvio del programma WebView2 non riuscito: ' + SysErrorMessage(ResultCode))
  else
    Log('WebView2 setup terminato con codice ' + IntToStr(ResultCode));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if not IsWebView2Valid() then
    begin
      InstallWebView2();
      if not IsWebView2Valid() then
        MsgBox('Microsoft Edge WebView2 non risulta installato correttamente.' + #13#10 +
               'CADASTRAL-MAP funziona comunque; solo la finestra "Visura SISTER" ne ha bisogno.' + #13#10#13#10 +
               'Potrai ripararlo dal programma: Opzioni → SISTER → "Ripara WebView2".', mbInformation, MB_OK);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if MsgBox('Vuoi cancellare anche impostazioni, stili, chiave Esri e cache di CADASTRAL-MAP?', mbConfirmation, MB_YESNO) = IDYES then
    begin
      DelTree(ExpandConstant('{userappdata}\CADASTRAL-MAP'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\CADASTRAL-MAP'), True, True, True);
    end;
  end;
end;
