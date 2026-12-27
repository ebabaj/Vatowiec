#Requires -Version 5.1
# ADR-091: próba prawdziwego instalatora w osobnym katalogu, z osobnym AppId, skrótem i katalogiem danych (bez internetu).
# Wymaga .NET 10 zainstalowanego w systemie (ADR-091 §7), tak jak po stronie instalatora „Składniki Microsoftu”.
# Przebieg: instalacja na plikach 0.1.1 → aktualizacja do nowej wersji → kreator → logowanie → firma → zamknięcie →
# ponowna instalacja przy otwartym programie → odinstalowanie. Nie dotyka zastanych instalacji ani danych użytkownika.
[CmdletBinding()]
param([string]$Version='0.2.6-preview',[string]$PreviousVersion='0.1.1-preview')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PersonalVerificationWindows {
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
}
'@
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$releases=Join-Path $repo 'artifacts\personal-releases'
$id=[guid]::NewGuid(); $short=$id.ToString('N'); $appId=$id.ToString().ToUpperInvariant()
$name='VATowiec proba '+$short
$results=Join-Path $env:LOCALAPPDATA ('Vatowiec\Verification\ADR-091\'+$short)
$install=Join-Path $results 'Program'; $exe=Join-Path $install 'Vatowiec.Desktop.exe'
$root=Join-Path $env:LOCALAPPDATA ('Vatowiec\Personal.WizardTest.'+$short)
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{'+$appId+'}_is1'
$menu=Join-Path ([Environment]::GetFolderPath('Programs')) ($name+'.lnk')
$fixturePassword='a'
# Miejsce .NET, w ktorym szukaja go programy (AppHostDotNetSearch=Global) i ktore sprawdza instalator.
$dotNetRoot=(Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64' -ErrorAction SilentlyContinue).InstallLocation
if(-not $dotNetRoot){$dotNetRoot=Join-Path $env:ProgramFiles 'dotnet'}
$dotNetRoot=$dotNetRoot.TrimEnd('\')+'\'
$checks=[Collections.Generic.List[string]]::new()
$owned=[Collections.Generic.List[Diagnostics.Process]]::new()
$completed=$false
New-Item -ItemType Directory -Path $results -Force | Out-Null
. (Join-Path $PSScriptRoot 'Own-Windows.ps1')
. (Join-Path $PSScriptRoot 'Personal-UiTestHelpers.ps1')
function Compile([string]$version) {
    $out=Join-Path $results ('Installer-'+$version)
    & (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe') "/DAppVersion=$version" ("/DFileVersion="+($version -split '-')[0]+'.0') "/DPersonalAppId=$appId" "/DPersonalAppName=$name" `
        ('/DSourceDir='+(Join-Path $releases ($version+'\publish'))) "/DReleaseDir=$out" (Join-Path $PSScriptRoot 'Vatowiec-Personal.iss') *> (Join-Path $results ('compile-'+$version+'.log'))
    if($LASTEXITCODE -ne 0){throw "Compile failed: $version"}
    return (Join-Path $out ('VATowiec-'+$version+'-Setup.exe'))
}
function Install([string]$setup,[string]$label) {
    $p=Start-Process -FilePath $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/TASKS=""',('/DIR="'+$install+'"'),('/LOG="'+(Join-Path $results ($label+'.log'))+'"') -Wait -PassThru
    Check ($p.ExitCode -eq 0) ('instalator zakonczony powodzeniem: '+$label)
}
function ComparePayload([string]$version) {
    $manifest=Get-Content (Join-Path $releases ($version+'\payload-manifest.json')) -Raw | ConvertFrom-Json
    $expected=@{}; foreach($file in $manifest.files){$expected[$file.path]=$file.sha256}
    foreach($file in $manifest.files){
        $path=Join-Path $install $file.path
        if(-not(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path).Hash -ne $file.sha256){throw ('Installed payload mismatch: '+$file.path)}
    }
    $extra=@(Get-ChildItem -LiteralPath $install -Recurse -File | ForEach-Object {$_.FullName.Substring($install.Length+1).Replace('\','/')} | Where-Object {-not $expected.ContainsKey($_) -and $_ -notlike 'unins*'})
    $extra | Set-Content (Join-Path $results ('extra-'+$version+'.txt'))
    # ADR-091 §7: po aktualizacji z wydania z wlasnym .NET nie zostaje zaden plik spoza manifestu (takze coreclr.dll itp.).
    Check ($extra.Count -eq 0) ('pliki zgodne z manifestem, bez pozostalosci poprzedniej wersji (takze .NET): '+$version)
}
function DataFiles {
    $values=@{}
    foreach($file in @(Get-Item (Join-Path $root 'installation.json'))+@(Get-ChildItem (Join-Path $root 'Keys') -Recurse -File)){$values[$file.FullName]=(Get-FileHash $file.FullName).Hash}
    foreach($file in Get-ChildItem (Join-Path $root 'SqlData') -Filter *.mdf){$values[$file.FullName]=''}
    return $values
}
function CompareData($expected,[string]$label) {
    foreach($file in $expected.Keys){if(-not(Test-Path $file) -or ($expected[$file] -and (Get-FileHash $file).Hash -ne $expected[$file])){throw ('Data changed: '+$file)}}
    Check ($expected.Count -ge 4) ('dane, klucze i bazy pozostaly: '+$label)
}
function OperationsFor($api) {
    $path=Join-Path $install 'Operations\Vatowiec.Operations.exe'
    $process=Until { Get-CimInstance Win32_Process -Filter "Name='Vatowiec.Operations.exe'" | Where-Object {$_.ParentProcessId -eq $api.Id -and $_.ExecutablePath -eq $path} | ForEach-Object {Get-Process -Id $_.ProcessId} } 'owned child Operations'
    $null=$process.Handle; return $process
}
try {
    $old=Compile $PreviousVersion; $new=Compile $Version
    Install $old 'install-previous'
    Install $new 'update'
    ComparePayload $Version
    # ADR-091 §9: w katalogu programu tylko plik programu, opisy i katalogi (biblioteki w lib\).
    [string[]]$names=@(Get-ChildItem -LiteralPath $install | Where-Object {$_.Name -notlike 'unins*'} | ForEach-Object Name)
    [Array]::Sort($names,[StringComparer]::OrdinalIgnoreCase); $top=$names -join ','
    Check ($top -eq 'CZYTAJ.txt,JpkViewer,lib,LICENSE,licenses,Operations,Server,Vatowiec.Desktop.exe') ('katalog programu: '+$top)
    Check ((Get-ItemProperty $key).DisplayVersion -eq $Version) 'Windows pokazuje nowa wersje'
    Check (Test-Path $menu) 'skrot w menu Start'
    $shortcut=Join-Path $results 'isolated.lnk'
    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($shortcut); $link.TargetPath=$exe
    $link.Arguments='--personal-data-root "'+$root+'"'; $link.WorkingDirectory=$install; $link.Save()
    $desktop=StartFixture; $api=ApiFor $desktop
    Check ($true) 'program bez parametru --personal uruchamia sie lokalnie'
    $null=Until { $e=Element $desktop 'InitializePersonal'; $e -and $e.Current.IsEnabled } 'wizard ready' 90
    Text $desktop 'PersonalSetupLogin' 'personal.process.fixture'
    Text $desktop 'PersonalSetupPassword' $fixturePassword
    Text $desktop 'PersonalSetupPasswordConfirmation' $fixturePassword
    Text $desktop 'PersonalSetupCompany' 'Fikcyjna firma instalatora'
    Click $desktop 'InitializePersonal'
    $null=Until { $e=Element $desktop 'OpenPersonalLogin'; $e -and $e.Current.IsEnabled } 'wizard finished' 180
    Click $desktop 'OpenPersonalLogin'
    Login $desktop
    Check ($true) 'kreator, logowanie i otwarcie firmy'
    $operations=OperationsFor $api
    foreach($part in @($desktop,$api,$operations)){
        $coreclr=($part.Modules | Where-Object ModuleName -eq 'coreclr.dll').FileName
        Check ($coreclr -like ($dotNetRoot+'shared\Microsoft.NETCore.App\10.0.*\coreclr.dll')) ('.NET 10 zainstalowany w systemie: '+$part.ProcessName+' ('+$coreclr+')')
        $own=($part.Modules | Where-Object {$_.ModuleName -eq ($part.ProcessName+'.dll')}).FileName
        Check ($own -eq (Join-Path $install ('lib\'+$part.ProcessName+'.dll'))) ('biblioteki z lib: '+$part.ProcessName)
        Check (@(Get-NetTCPConnection -State Listen -OwningProcess $part.Id -ErrorAction SilentlyContinue).Count -eq 0) ('bez otwartych portow: '+$part.ProcessName)
    }
    CloseFixture $desktop
    Check ($api.WaitForExit(5000) -and $api.ExitCode -eq 0 -and $operations.WaitForExit(5000) -and $operations.ExitCode -eq 0) 'zamkniecie programu konczy API i Operations bez bledu'
    $data=DataFiles
    $desktop=StartFixture; $api=ApiFor $desktop; Login $desktop; $operations=OperationsFor $api
    Install $new 'reinstall-while-open'
    Check ($desktop.WaitForExit(5000) -and $api.WaitForExit(5000) -and $api.ExitCode -eq 0 -and $operations.WaitForExit(5000)) 'instalator zamyka otwarty program lagodnie'
    CompareData $data 'ponowna instalacja'
    $desktop=StartFixture; $api=ApiFor $desktop; Login $desktop
    Check ($true) 'po ponownej instalacji to samo konto i firma'
    CloseFixture $desktop
    $p=Start-Process (Join-Path $install 'unins000.exe') -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait -PassThru
    Check ($p.ExitCode -eq 0 -and -not(Test-Path $key) -and -not(Test-Path $menu) -and -not(Test-Path $exe)) 'odinstalowanie usuwa program i skrot'
    CompareData $data 'odinstalowanie'
    $completed=$true
} finally {
    foreach($process in $owned){if(-not $process.HasExited){try{CloseFixture $process}catch{Write-Warning 'Fixture remains open; not killing.'}}}
    if(-not $completed -and (Test-Path $key) -and (Get-ItemProperty $key).InstallLocation.TrimEnd('\') -eq $install -and @($owned | Where-Object {-not $_.HasExited}).Count -eq 0){
        Start-Process (Join-Path $install 'unins000.exe') -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait
    }
    @{completed=$completed;version=$Version;root=$root;checks=$checks.ToArray();finished=(Get-Date).ToString('o')} | ConvertTo-Json | Set-Content (Join-Path $results 'result.json') -Encoding UTF8
    Write-Output ('Report: '+(Join-Path $results 'result.json'))
}
