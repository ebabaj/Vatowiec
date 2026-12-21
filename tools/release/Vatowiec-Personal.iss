; ADR-091: pełny VATowiec na jednym komputerze. Stałe AppId wydań 0.1.x; nigdy AppId klienta sieciowego.
#ifndef AppVersion
  #define AppVersion "0.1.5-preview"
#endif
#ifndef FileVersion
  #define FileVersion "0.1.5.0"
#endif
#define ReleaseAppId "C6DB8A6A-11F0-46EA-90DF-8F73D735B0B4"
#ifndef PersonalAppId
  #define PersonalAppId ReleaseAppId
#endif
#ifndef PersonalAppName
  #define PersonalAppName "VATowiec"
#endif
#ifndef SourceDir
  #error SourceDir is required
#endif
#ifndef ReleaseDir
  #error ReleaseDir is required
#endif

[Setup]
AppId={{{#PersonalAppId}}
AppName={#PersonalAppName}
AppVersion={#AppVersion}
AppVerName={#PersonalAppName} {#AppVersion}
AppPublisher=VATowiec
VersionInfoVersion={#FileVersion}
VersionInfoDescription=Instalator programu VATowiec
; Osobny katalog od klienta sieciowego (Programs\VATowiec); taki sam jak w wydaniach 0.1.x.
DefaultDirName={localappdata}\Programs\VATowiec Personal
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.14393
OutputDir={#ReleaseDir}
OutputBaseFilename=VATowiec-{#AppVersion}-Setup
Compression=lzma2/max
; Od 0.1.5 programy korzystają z .NET 10 zainstalowanego w systemie (ADR-091 §7); duży słownik zostaje dla bibliotek wspólnych API i Operations.
LZMADictionarySize=262144
LZMAUseSeparateProcess=yes
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#PersonalAppName} {#AppVersion}
UninstallDisplayIcon={app}\Vatowiec.Desktop.exe
CloseApplications=no
RestartApplications=no
SetupLogging=yes

[Languages]
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[Messages]
polish.WelcomeLabel2=Instalator zainstaluje program {#PersonalAppName} {#AppVersion} na tym komputerze.%n%nTo wersja próbna, przeznaczona do zapoznania się z programem. Nie prowadź w niej jedynej ewidencji firmy.%n%nJeśli VATowiec jest już zainstalowany, zostanie zaktualizowany, a Twoje dane pozostaną.

[Tasks]
Name: "desktopicon"; Description: "Utwórz skrót na pulpicie"

[InstallDelete]
; Pliki programu poprzedniej wersji (np. usunięte biblioteki). Dane są w innym katalogu; tylko gdy to aktualizacja naszej instalacji.
Type: filesandordirs; Name: "{app}\Server"; Check: UpdatingOwnInstallation
Type: filesandordirs; Name: "{app}\Operations"; Check: UpdatingOwnInstallation
Type: filesandordirs; Name: "{app}\licenses"; Check: UpdatingOwnInstallation
Type: files; Name: "{app}\PERSONAL-README.txt"; Check: UpdatingOwnInstallation
; Do 0.1.4 program miał w tym katalogu własną kopię .NET (ADR-091 §7). Biblioteki katalogu głównego należą do programu
; i zaraz instalują się ponownie; zostałyby po nich tylko zbędne pliki środowiska .NET.
Type: files; Name: "{app}\*.dll"; Check: UpdatingOwnInstallation
Type: files; Name: "{app}\*.json"; Check: UpdatingOwnInstallation
Type: files; Name: "{app}\createdump.exe"; Check: UpdatingOwnInstallation
; Od 0.1.5 biblioteki wszystkich trzech programów są w lib\ (ADR-091 §9) — za każdym razem instalowane od nowa.
Type: filesandordirs; Name: "{app}\lib"; Check: UpdatingOwnInstallation
#if PersonalAppId == ReleaseAppId
Type: files; Name: "{userprograms}\VATowiec Personal.lnk"
Type: files; Name: "{userdesktop}\VATowiec Personal.lnk"
#endif

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{code:ShortcutName}"; Filename: "{app}\Vatowiec.Desktop.exe"; Parameters: "--personal"; WorkingDir: "{app}"
Name: "{userdesktop}\{code:ShortcutName}"; Filename: "{app}\Vatowiec.Desktop.exe"; Parameters: "--personal"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Vatowiec.Desktop.exe"; Parameters: "--personal"; Description: "Uruchom program VATowiec"; Flags: nowait postinstall skipifsilent

; Odinstalowanie nie usuwa baz, kluczy, kopii, ustawień, silnika bazy danych ani .NET (mogą z nich korzystać inne programy).
[Code]
const
  { ADR-091 §7: .NET 10 z serwera Microsoftu, wymagana co najmniej ta poprawka. Adresy, SHA-256 i podpis sprawdza Get-InstallerDependencies.ps1. }
  DotNetVersion = '10.0.16';
  DotNetRuntimeUrl = 'https://builds.dotnet.microsoft.com/dotnet/Runtime/10.0.16/dotnet-runtime-10.0.16-win-x64.exe';
  DotNetRuntimeHash = '259da996c3c0a53e785602978964f4ded48eda3e108cef27b3b0c0d8d74befa1';
  AspNetRuntimeUrl = 'https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/10.0.16/aspnetcore-runtime-10.0.16-win-x64.exe';
  AspNetRuntimeHash = 'd1e9bacc8bd5eed0dc246bc5cb612a5d3251edb0e3ef4cd7c9f5b4f27f6f8903';
  { Ten sam plik, który pobiera oficjalny instalator SQL Server 2025 Express po wybraniu LocalDB. Adresy i skróty sprawdza Get-InstallerDependencies.ps1. }
  LocalDbUrl = 'https://download.microsoft.com/download/dea8c210-c44a-4a9d-9d80-0c81578860c5/ENU/SqlLocalDB.msi';
  LocalDbHash = 'c8cf7455b79f4018c895098392bb80c2b5cba0d1e3ecfa22dd6fad7873894561';
  VcRedistUrl = 'https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe';
  VcRedistHash = 'cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b';
  NetworkKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{9F727694-49DB-480A-966A-BB51688C57E5}_is1';
  OwnKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#PersonalAppId}}_is1';
var
  DependencyPage: TWizardPage;
  DownloadPage: TDownloadWizardPage;
  ClosingFailed: Boolean;

function Sql2025File(const Path: String): Boolean;
var MS, LS: Cardinal;
begin
  Result := GetVersionNumbers(Path, MS, LS);
  if Result then
    { SQL 2025 file version is 2025.170.*, product version is 17.0.*. }
    Result := ((MS shr 16) = 17) or (((MS shr 16) = 2025) and ((MS and $FFFF) = 170));
end;

function LocalDbPresent: Boolean;
var ApiPath, ToolsPath: String;
begin
  Result := False;
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions\17.0', 'InstanceAPIPath', ApiPath) then exit;
  if not Sql2025File(ApiPath) then exit;
  ToolsPath := ExpandFileName(ExtractFileDir(ApiPath) + '\..\..\Tools\Binn\SqlLocalDB.exe');
  Result := Sql2025File(ToolsPath);
end;

{ Silnik LocalDB używa bibliotek Visual C++ (14.42), których jego instalator nie zawiera. }
function VcFilePresent(const Name: String): Boolean;
var MS, LS: Cardinal;
begin
  Result := GetVersionNumbers(ExpandConstant('{sys}\') + Name, MS, LS) and
    ((MS shr 16) = 14) and ((MS and $FFFF) >= 42);
end;

function VcRedistPresent: Boolean;
begin
  Result := VcFilePresent('vcruntime140.dll') and VcFilePresent('vcruntime140_1.dll') and VcFilePresent('msvcp140.dll');
end;

{ Programy szukają .NET wyłącznie w miejscu zarejestrowanym w systemie (AppHostDotNetSearch=Global), tak jak tutaj. }
function DotNetRoot: String;
begin
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Result) or (Result = '') then
    Result := ExpandConstant('{commonpf64}\dotnet');
  Result := AddBackslash(Result);
end;

{ Wersja 10.0.N, N co najmniej z DotNetVersion; wersje przedpremierowe (z myślnikiem) się nie liczą. }
function FrameworkPresent(const Name, Marker: String): Boolean;
var Find: TFindRec; Directory: String; Patch, Minimum: Integer;
begin
  Result := False;
  Minimum := StrToInt(Copy(DotNetVersion, 6, MaxInt));
  Directory := DotNetRoot + 'shared\' + Name + '\';
  if FindFirst(Directory + '10.0.*', Find) then
  try
    repeat
      if (Find.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then begin
        Patch := StrToIntDef(Copy(Find.Name, 6, MaxInt), -1);
        if (Patch >= Minimum) and FileExists(Directory + Find.Name + '\' + Marker) then Result := True;
      end;
    until Result or not FindNext(Find);
  finally
    FindClose(Find);
  end;
end;

function DotNetRuntimePresent: Boolean;
begin
  Result := FrameworkPresent('Microsoft.NETCore.App', 'System.Private.CoreLib.dll');
end;

function AspNetRuntimePresent: Boolean;
begin
  Result := FrameworkPresent('Microsoft.AspNetCore.App', 'Microsoft.AspNetCore.dll');
end;

function DependenciesPresent: Boolean;
begin
  Result := DotNetRuntimePresent and AspNetRuntimePresent and LocalDbPresent and VcRedistPresent;
end;

procedure InitializeWizard;
var Text: TNewStaticText; Caption: String;
begin
  DependencyPage := CreateCustomPage(wpWelcome, 'Składniki Microsoftu', 'VATowiec potrzebuje bezpłatnych składników Microsoftu, których na tym komputerze brakuje.');
  Text := TNewStaticText.Create(DependencyPage);
  Text.Parent := DependencyPage.Surface;
  Text.AutoSize := False; Text.WordWrap := True;
  Text.SetBounds(0, 0, DependencyPage.SurfaceWidth, DependencyPage.SurfaceHeight);
  Caption := 'Kliknij Dalej. Instalator pobierze je z serwera Microsoftu i zainstaluje:' + #13#10;
  if not (DotNetRuntimePresent and AspNetRuntimePresent) then
    Caption := Caption + '• Microsoft .NET ' + DotNetVersion + ' — środowisko, w którym działa VATowiec (do 40 MB),' + #13#10;
  if not VcRedistPresent then
    Caption := Caption + '• biblioteki Microsoft Visual C++ (25 MB),' + #13#10;
  if not LocalDbPresent then
    Caption := Caption + '• bazę danych Microsoft SQL Server LocalDB (do 95 MB).' + #13#10;
  Caption := Caption + #13#10 + 'Potrzebny jest internet. Przy każdym składniku Windows zapyta, czy zezwolić na zmiany — wybierz Tak.';
  if not (DotNetRuntimePresent and AspNetRuntimePresent and VcRedistPresent) then
    Caption := Caption + ' .NET i biblioteki Visual C++ instalują się same, na warunkach licencyjnych Microsoftu; poprawki bezpieczeństwa .NET dostarcza potem Microsoft Update.';
  if not LocalDbPresent then
    Caption := Caption + #13#10#13#10 + 'Przy bazie danych otworzy się okno Microsoftu po angielsku: wybierz Next, przeczytaj warunki, zaznacz „I accept…”, potem Next, Install i Finish. ' +
      'Warunki akceptujesz samodzielnie. Microsoft potwierdza, że ten instalator pokazuje przez pomyłkę warunki wersji przedpremierowej, i zapowiada poprawkę. Jeśli ich nie akceptujesz, przerwij instalację.';
  Text.Caption := Caption + #13#10#13#10 + 'Potem wrócisz tutaj i instalacja VATowca ruszy dalej.';
  DownloadPage := CreateDownloadPage('Pobieranie składników Microsoftu', 'Pobieranie z serwera Microsoftu i sprawdzanie pliku…', nil);
end;

function ShortcutName(Param: String): String;
begin
  Result := '{#PersonalAppName}';
  { Na komputerze z klientem sieciowym skrót „VATowiec” już istnieje i nie należy do tej instalacji. }
  if RegKeyExists(HKCU, NetworkKey) then Result := Result + ' (ten komputer)';
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = DependencyPage.ID) and DependenciesPresent;
end;

function Download(const Url, Name, Hash: String): Boolean;
begin
  DownloadPage.Clear;
  DownloadPage.Add(Url, Name, Hash);
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      Result := True;
    except
      Log('Download failed: ' + GetExceptionMessage);
      MsgBox('Nie udało się pobrać pliku z serwera Microsoftu. Sprawdź połączenie z internetem i kliknij Dalej jeszcze raz.', mbError, MB_OK);
      Result := False;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

function InstallDependencies: Boolean;
var Code: Integer;
begin
  Result := False;
  if not VcRedistPresent then begin
    if not Download(VcRedistUrl, 'VC_redist.x64.exe', VcRedistHash) then exit;
    if not ShellExec('runas', ExpandConstant('{tmp}\VC_redist.x64.exe'), '/install /passive /norestart', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then Code := -1;
    Log('VC_redist exit code: ' + IntToStr(Code));
    if not VcRedistPresent then begin
      MsgBox('Nie zainstalowano bibliotek Microsoft Visual C++. Kliknij Dalej, aby spróbować ponownie, i wybierz Tak, gdy Windows zapyta o zgodę.', mbError, MB_OK); exit;
    end;
  end;
  { Instalator ASP.NET Core nie zawiera samego .NET Runtime — najpierw .NET Runtime. Kod 3010 = potrzebny restart; o wyniku decyduje obecność plików. }
  if not DotNetRuntimePresent then begin
    if not Download(DotNetRuntimeUrl, 'dotnet-runtime-win-x64.exe', DotNetRuntimeHash) then exit;
    if not ShellExec('runas', ExpandConstant('{tmp}\dotnet-runtime-win-x64.exe'), '/install /passive /norestart', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then Code := -1;
    Log('dotnet-runtime exit code: ' + IntToStr(Code));
    if not DotNetRuntimePresent then begin
      MsgBox('Nie zainstalowano Microsoft .NET. Kliknij Dalej, aby spróbować ponownie, i wybierz Tak, gdy Windows zapyta o zgodę.', mbError, MB_OK); exit;
    end;
  end;
  if not AspNetRuntimePresent then begin
    if not Download(AspNetRuntimeUrl, 'aspnetcore-runtime-win-x64.exe', AspNetRuntimeHash) then exit;
    if not ShellExec('runas', ExpandConstant('{tmp}\aspnetcore-runtime-win-x64.exe'), '/install /passive /norestart', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then Code := -1;
    Log('aspnetcore-runtime exit code: ' + IntToStr(Code));
    if not AspNetRuntimePresent then begin
      MsgBox('Nie zainstalowano części Microsoft .NET potrzebnej serwerowi programu (ASP.NET Core). Kliknij Dalej, aby spróbować ponownie, i wybierz Tak, gdy Windows zapyta o zgodę.', mbError, MB_OK); exit;
    end;
  end;
  if not LocalDbPresent then begin
    if not Download(LocalDbUrl, 'SqlLocalDB.msi', LocalDbHash) then exit;
    if not ShellExec('runas', ExpandConstant('{sys}\msiexec.exe'), '/i "' + ExpandConstant('{tmp}\SqlLocalDB.msi') + '" /norestart', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then Code := -1;
    Log('SqlLocalDB.msi exit code: ' + IntToStr(Code));
    if not LocalDbPresent then begin
      MsgBox('Baza danych Microsoftu nie została zainstalowana. Kliknij Dalej, aby spróbować ponownie, albo przerwij instalację. Na komputerze nic więcej nie zmieniono.', mbError, MB_OK); exit;
    end;
  end;
  Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = DependencyPage.ID) and not DependenciesPresent then Result := InstallDependencies;
end;

function OwnInstallDirectory: String;
begin
  if not RegQueryStringValue(HKCU, OwnKey, 'InstallLocation', Result) then Result := '';
end;

function UpdatingOwnInstallation: Boolean;
begin
  Result := (OwnInstallDirectory <> '') and
    (CompareText(AddBackslash(ExpandFileName(OwnInstallDirectory)), AddBackslash(ExpandFileName(ExpandConstant('{app}')))) = 0);
end;

function EnumWindows(Callback: LongWord; Param: Integer): Boolean; external 'EnumWindows@user32.dll stdcall';
function GetWindowThreadProcessId(Window: HWND; var ProcessId: Cardinal): Cardinal; external 'GetWindowThreadProcessId@user32.dll stdcall';
function OpenProcess(Access: Cardinal; Inherit: Boolean; ProcessId: Cardinal): THandle; external 'OpenProcess@kernel32.dll stdcall';
function QueryFullProcessImageName(Process: THandle; Flags: Cardinal; Path: String; var Size: Cardinal): Boolean; external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean; external 'CloseHandle@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: Cardinal): Cardinal; external 'WaitForSingleObject@kernel32.dll stdcall';
function PostMessage(Window: HWND; Msg: Cardinal; WParam, LParam: Integer): Boolean; external 'PostMessageW@user32.dll stdcall';

function CloseOwnedWindow(Window: HWND; Param: Integer): Boolean;
var ProcessId, Size: Cardinal; Process: THandle; Path: String;
begin
  Result := True;
  GetWindowThreadProcessId(Window, ProcessId);
  Process := OpenProcess($101000, False, ProcessId); { SYNCHRONIZE + QUERY_LIMITED_INFORMATION }
  if Process = 0 then exit;
  try
    Size := 32768; SetLength(Path, Size);
    if QueryFullProcessImageName(Process, 0, Path, Size) then begin
      SetLength(Path, Size);
      if CompareText(Path, ExpandConstant('{app}\Vatowiec.Desktop.exe')) = 0 then begin
        { WM_CLOSE respects the existing unsaved-changes guard and waits for its own API. Never kill. }
        PostMessage(Window, $0010, 0, 0);
        if WaitForSingleObject(Process, 100000) <> 0 then ClosingFailed := True;
      end;
    end;
  finally
    CloseHandle(Process);
  end;
end;

function ClosePersonal: Boolean;
begin
  ClosingFailed := False;
  EnumWindows(CreateCallback(@CloseOwnedWindow), 0);
  Result := not ClosingFailed;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var NetworkDirectory, Target, DataDirectory: String;
begin
  Result := '';
  Target := AddBackslash(ExpandFileName(ExpandConstant('{app}')));
  DataDirectory := AddBackslash(ExpandConstant('{localappdata}\Vatowiec\Personal'));
  if (Pos(Lowercase(DataDirectory), Lowercase(Target)) = 1) or
     (Pos(Lowercase(Target), Lowercase(DataDirectory)) = 1) then begin
    Result := 'Wybierz inny katalog: w tym VATowiec przechowuje dane.'; exit;
  end;
  if RegQueryStringValue(HKCU, NetworkKey, 'InstallLocation', NetworkDirectory) then
    if CompareText(Target, AddBackslash(ExpandFileName(NetworkDirectory))) = 0 then begin
      Result := 'W tym katalogu jest klient VATowca do pracy w sieci. Wybierz inny katalog.'; exit;
    end;
  if not DependenciesPresent then begin Result := 'Brakuje składników Microsoftu (.NET ' + DotNetVersion + ', Visual C++ albo SQL Server 2025 LocalDB). Uruchom instalator ponownie i przejdź przez stronę „Składniki Microsoftu”.'; exit; end;
  if not ClosePersonal then Result := 'VATowiec jest uruchomiony. Zapisz zmiany, zamknij program i kliknij Ponów albo uruchom instalator jeszcze raz.';
end;

function InitializeUninstall: Boolean;
begin
  Result := ClosePersonal;
  if not Result then MsgBox('VATowiec jest uruchomiony. Zapisz zmiany, zamknij program i ponów odinstalowanie.', mbError, MB_OK);
end;
