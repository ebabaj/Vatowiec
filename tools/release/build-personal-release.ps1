#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version = '0.2.7-preview',
    [string]$IsccPath,
    # ADR-090: adres usługi zgłoszeń trafia wyłącznie do wydania; puste = formularz tylko kopiuje zgłoszenie.
    [ValidatePattern('^(https://\S+)?$')][string]$BugReportUrl = 'https://services.tenjin.eu/api/v1/reports',
    [switch]$PackageOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
# Zamiana ścieżek źródeł na /_/ (PathMap) rozróżnia wielkość liter: „d:” i „D:” dałyby różne biblioteki w trzech programach.
$repo = $repo.Substring(0, 1).ToUpperInvariant() + $repo.Substring(1)
$releaseRoot = Join-Path $repo 'artifacts\personal-releases'
$release = [IO.Path]::GetFullPath((Join-Path $releaseRoot $Version))
$payload = Join-Path $release 'publish'
$fileVersion = ($Version -split '-')[0] + '.0'
if (-not $release.StartsWith($releaseRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid release path.' }
foreach ($directory in @((Join-Path $repo 'artifacts'),$releaseRoot,$release,$payload)) {
    if ((Test-Path -LiteralPath $directory) -and ((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Release path must not contain links.' }
}
if (-not $IsccPath) { $IsccPath = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe' }
if (-not (Test-Path -LiteralPath $IsccPath -PathType Leaf)) { throw 'Supply -IsccPath for Inno Setup >= 6.3.' }
New-Item -ItemType Directory -Path $release -Force | Out-Null
# ADR-091 §3 i §7: składniki Microsoftu, które instalator pobiera (LocalDB, Visual C++, .NET 10) — adresy, skróty, podpisy.
& (Join-Path $PSScriptRoot 'Get-InstallerDependencies.ps1') | Out-Null
# ADR-091: pełny VATowiec — wizualizacja PDF faktur (ADR-064) i podgląd JPK (JpkViewer 1.1.0 z GitHub Actions, niepodpisany).
$ksefPdf = Join-Path $repo 'artifacts\ksef-pdf'
$ksefPdfInfo = Get-Content -LiteralPath (Join-Path $ksefPdf 'ksef-pdf.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $ksefPdf 'ksef-pdf.exe')).Hash -ne $ksefPdfInfo.sha256) { throw 'ksef-pdf.exe: uruchom tools/ksef-pdf/Build-KsefPdf.ps1.' }
$jpkViewer = Join-Path $release 'JpkViewer.exe'
$jpkViewerHash = '86dcd6cd9d388fa8ea4556f4ffdc81252b38ebaced4173dee064ac50c644e991'
if (-not (Test-Path -LiteralPath $jpkViewer) -or (Get-FileHash -LiteralPath $jpkViewer).Hash -ne $jpkViewerHash) {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/ebabaj/wizualizacja-jpk/releases/download/v1.1.0/JpkViewer.exe' -OutFile $jpkViewer
    if ((Get-FileHash -LiteralPath $jpkViewer).Hash -ne $jpkViewerHash) { throw 'JpkViewer.exe: niezgodny SHA-256.' }
}

# ADR-091 §8: jeden katalog licencji dla trzech programów — suma pakietów okna programu, API i Operations.
function Add-DependencyLicenses([string[]]$projects, [string]$destination) {
    $licenseDir = Join-Path $destination 'licenses'
    New-Item -ItemType Directory -Path $licenseDir -Force | Out-Null
    foreach ($fallback in @('Avalonia','MicroCom','Tmds.DBus')) {
        Copy-Item -LiteralPath (Join-Path $repo ('licenses\' + $fallback)) -Destination $licenseDir -Recurse -Force
    }
    $roots = @(); $packages = @()
    foreach ($project in $projects) {
        $assets = Get-Content -LiteralPath (Join-Path $repo ($project + '\obj\project.assets.json')) -Raw | ConvertFrom-Json
        $roots += @($assets.packageFolders.PSObject.Properties.Name)
        $packages += @($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object Name)
    }
    $roots = @($roots | Select-Object -Unique)
    # ADR-091 §7: .NET 10 instaluje Microsoft, więc jego licencje nie są częścią wydania (tylko pakiety programu).
    $notices = [Collections.Generic.List[string]]::new()
    $fallbacks = Get-Content -LiteralPath (Join-Path $repo 'licenses\Personal\sources.json') -Raw | ConvertFrom-Json
    $notices.Add("# VATowiec $Version dependency notices`nLicenses copied unmodified from restored packages; build and cross-platform dependencies included conservatively.`n")
    foreach ($package in $packages | Sort-Object -Unique) {
        if ($package -match '^(Avalonia.BuildServices|Microsoft.EntityFrameworkCore.Design|Microsoft.NET.ILLink.Tasks|Microsoft.NET.Sdk.WebAssembly.Pack)/') { continue }
        $folder = $null
        foreach ($root in $roots) { $candidate = Join-Path $root $package.ToLowerInvariant(); if (Test-Path -LiteralPath $candidate) { $folder = $candidate; break } }
        if (-not $folder) { throw "Cannot locate dependency $package" }
        $nuspec = Get-ChildItem -LiteralPath $folder -Filter *.nuspec | Select-Object -First 1
        [xml]$metadata = Get-Content -LiteralPath $nuspec.FullName -Raw
        $license = $metadata.SelectSingleNode('//*[local-name()="metadata"]/*[local-name()="license"]')
        $notices.Add("## $package`nLicense metadata: $($license.InnerText)`n")
        $legal = @(Get-ChildItem -LiteralPath $folder -File | Where-Object Name -match '^(LICEN[CS]E|THIRD.PARTY.NOTICES|NOTICE|COPYING)(\..*)?$')
        if ($legal.Count) {
            $target = Join-Path $licenseDir ($package -replace '/', '-')
            New-Item -ItemType Directory -Path $target -Force | Out-Null
            $legal | Copy-Item -Destination $target -Force
        } elseif ($package -notmatch '^(Avalonia[^/]*|MicroCom.Runtime|Tmds.DBus.Protocol)/') {
            $entry = $fallbacks.PSObject.Properties[$package]
            if (-not $entry) { throw "No license text: $package. Pin the upstream license for this exact package version." }
            $source = Join-Path $repo ('licenses\Personal\' + $entry.Value.file)
            if ((Get-FileHash -LiteralPath $source).Hash.ToLowerInvariant() -ne $entry.Value.sha256) { throw "License hash mismatch: $package" }
            $target = Join-Path $licenseDir ($package -replace '/', '-')
            New-Item -ItemType Directory -Path $target -Force | Out-Null
            Copy-Item -LiteralPath $source -Destination (Join-Path $target 'LICENSE.txt') -Force
            $notices.Add("Source: $($entry.Value.source)`nSHA256: $($entry.Value.sha256)`n")
        }
    }
    [IO.File]::WriteAllText((Join-Path $licenseDir 'DEPENDENCIES.md'),($notices -join "`n"),[Text.UTF8Encoding]::new($false))
}

Push-Location $repo
try {
    if (-not $PackageOnly) {
        if (Test-Path -LiteralPath $payload) {
            # Exact release payload only; never touch data, bin/obj, other releases or running apps.
            if (@(Get-Process Vatowiec.Desktop,Vatowiec.Api,Vatowiec.Operations -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($payload+'\',[StringComparison]::OrdinalIgnoreCase) }).Count) { throw 'Close this published application first.' }
            if (@(Get-ChildItem -LiteralPath $payload -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Payload contains a link.' }
            Remove-Item -LiteralPath $payload -Recurse -Force
        }
        # ADR-091 §8: każdy program publikowany osobno do katalogu roboczego, potem wszystkie trzy w jednym katalogu programu.
        $stage = Join-Path $release 'stage'
        if (Test-Path -LiteralPath $stage) {
            if (@(Get-ChildItem -LiteralPath $stage -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Stage contains a link.' }
            Remove-Item -LiteralPath $stage -Recurse -Force
        }
        # ADR-090: commit, rodzaj kompilacji i numery wierszy w zgłoszeniu błędu (symbole w DLL, bez ścieżek komputera).
        $buildKind = if (@(git status --porcelain).Count) { 'release-modified' } else { 'release' }
        $items = @(@('src/Desktop/Vatowiec.Desktop.csproj',(Join-Path $stage 'Desktop'),'src\Desktop','Vatowiec.Desktop'),@('src/Server/Api/Vatowiec.Api.csproj',(Join-Path $stage 'Api'),'src\Server\Api','Vatowiec.Api'),@('src/Server/Operations/Vatowiec.Operations.csproj',(Join-Path $stage 'Operations'),'src\Server\Operations','Vatowiec.Operations'))
        foreach ($item in $items) {
            # ADR-091 §7: bez własnej kopii .NET — programy szukają .NET 10 wyłącznie w miejscu zarejestrowanym w systemie
            # (Global), nigdy obok siebie, więc pozostałości starszych wydań w katalogu programu nie zostaną użyte.
            # Tłumaczenia komunikatów bibliotek tylko po polsku (§8): bez kilkunastu katalogów językowych w katalogu programu.
            # -nodeReuse:false: wcześniejsze procesy MSBuild pamiętają inny zapis ścieżki repozytorium.
            dotnet publish $item[0] -c Release -r win-x64 --self-contained false -p:AppHostDotNetSearch=Global -p:SatelliteResourceLanguages=pl -p:PublishTrimmed=false -p:PublishAot=false -p:PublishSingleFile=false `
                -p:DebugType=embedded "-p:VatowiecBuildKind=$buildKind" "-p:VatowiecBugReportUrl=$BugReportUrl" "-p:Version=$Version" `
                "-p:FileVersion=$fileVersion" "-p:AssemblyVersion=$fileVersion" -nodeReuse:false -o $item[1]
            if ($LASTEXITCODE -ne 0) { throw "Publish failed: $($item[0])" }
            Get-ChildItem -LiteralPath $item[1] -Recurse -File | Where-Object { $_.Extension -eq '.pdb' -or $_.Name -like 'appsettings*' -or $_.Name -eq 'web.config' } | Remove-Item -Force
            foreach ($required in @(($item[3]+'.exe'),($item[3]+'.runtimeconfig.json'))) {
                if (-not (Test-Path -LiteralPath (Join-Path $item[1] $required))) { throw "Missing $required" }
            }
            foreach ($runtimeFile in @('coreclr.dll','hostfxr.dll','hostpolicy.dll','System.Private.CoreLib.dll')) {
                if (Test-Path -LiteralPath (Join-Path $item[1] $runtimeFile)) { throw "$($item[3]): $runtimeFile w wydaniu — publikacja zawiera .NET." }
            }
            # Instalator sprawdza i doinstalowuje wyłącznie .NET Runtime i ASP.NET Core Runtime 10.0 (Vatowiec-Personal.iss).
            $runtime = Get-Content -LiteralPath (Join-Path $item[1] ($item[3] + '.runtimeconfig.json')) -Raw | ConvertFrom-Json
            $options = $runtime.runtimeOptions.PSObject.Properties
            $frameworks = @(@('framework','frameworks') | Where-Object { $options[$_] } | ForEach-Object { $options[$_].Value })
            if ($options['includedFrameworks'] -or -not $frameworks.Count) { throw "$($item[3]): publikacja nie korzysta z .NET w systemie." }
            foreach ($framework in $frameworks) {
                if ($framework.name -notin @('Microsoft.NETCore.App','Microsoft.AspNetCore.App') -or $framework.version -notmatch '^10\.0\.') {
                    throw "$($item[3]): wymaga $($framework.name) $($framework.version), którego instalator nie zapewnia."
                }
            }
        }
        # ADR-091 §9: biblioteki, pliki .json i dane trzech programów w lib\; w katalogu programu tylko pliki .exe (niżej).
        # Plik o tej samej ścieżce w dwóch programach musi być identyczny co do bajtu; inny (np. inna wersja biblioteki) zatrzymuje
        # wydanie — nie wybieramy żadnej wersji po cichu. Każdy program ładuje tylko biblioteki ze swojego .deps.json.
        $lib = Join-Path $payload 'lib'
        New-Item -ItemType Directory -Path $lib -Force | Out-Null
        $origin = @{}
        foreach ($item in $items) {
            foreach ($file in Get-ChildItem -LiteralPath $item[1] -Recurse -File) {
                $relative = $file.FullName.Substring($item[1].Length + 1)
                # .exe z publikacji szuka biblioteki obok siebie — zastępują go pliki .exe z ProgramAppHost.proj.
                if ($relative -eq ($item[3] + '.exe')) { continue }
                $target = Join-Path $lib $relative
                if (Test-Path -LiteralPath $target) {
                    if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                        throw "$relative ma różną treść w $($origin[$relative]) i $($item[3]) — programy wymagają różnych wersji tego pliku."
                    }
                    continue
                }
                New-Item -ItemType Directory -Path (Split-Path $target) -Force | Out-Null
                Copy-Item -LiteralPath $file.FullName -Destination $target
                $origin[$relative] = $item[3]
            }
        }
        Remove-Item -LiteralPath $stage -Recurse -Force
        # Licencje z publikacji (VATowiec, THIRD-PARTY-NOTICES, SNI) — w katalogu programu, nie w lib\.
        $published = Join-Path $lib 'licenses'
        if (Test-Path -LiteralPath $published) { Move-Item -LiteralPath $published -Destination (Join-Path $payload 'licenses') }
        # Pliki .exe tym samym zadaniem SDK co publikacja, ze ścieżką biblioteki w lib\ (ProgramAppHost.proj).
        foreach ($program in @(@('Vatowiec.Desktop','','true'),@('Vatowiec.Api','Server','false'),@('Vatowiec.Operations','Operations','false'))) {
            $directory = if ($program[1]) { Join-Path $payload $program[1] } else { $payload }
            New-Item -ItemType Directory -Path $directory -Force | Out-Null
            $binary = if ($program[1]) { '..\lib\' + $program[0] + '.dll' } else { 'lib\' + $program[0] + '.dll' }
            dotnet msbuild (Join-Path $PSScriptRoot 'ProgramAppHost.proj') -restore -nologo -v:q -t:CreateProgramAppHost "-p:AppBinaryName=$binary" `
                "-p:ProgramAssembly=$(Join-Path $lib ($program[0] + '.dll'))" "-p:ProgramExe=$(Join-Path $directory ($program[0] + '.exe'))" "-p:ProgramGui=$($program[2])"
            if ($LASTEXITCODE -ne 0) { throw "AppHost failed: $($program[0])" }
        }
    }
    foreach ($part in 'Vatowiec.Desktop.exe','Server\Vatowiec.Api.exe','Operations\Vatowiec.Operations.exe','lib\Vatowiec.Desktop.dll','lib\Vatowiec.Api.dll','lib\Vatowiec.Operations.dll') {
        if (-not (Test-Path -LiteralPath (Join-Path $payload $part))) { throw 'Publish all projects before packaging.' }
    }
    $target = Join-Path $payload 'lib\ksef-pdf'; New-Item -ItemType Directory -Path $target -Force | Out-Null
    foreach ($name in 'ksef-pdf.exe','ksef-pdf.json','licenses') { Copy-Item -LiteralPath (Join-Path $ksefPdf $name) -Destination $target -Recurse -Force }
    $target = Join-Path $payload 'JpkViewer'; New-Item -ItemType Directory -Path $target -Force | Out-Null
    Copy-Item -LiteralPath $jpkViewer -Destination $target -Force
    Copy-Item -LiteralPath (Join-Path $repo 'licenses\JpkViewer\LICENSE.txt') -Destination $target -Force
    Add-DependencyLicenses @('src\Desktop','src\Server\Api','src\Server\Operations') $payload
    $readme = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PERSONAL-README.txt')).Replace('@VERSION@', $Version)
    [IO.File]::WriteAllText((Join-Path $payload 'CZYTAJ.txt'), $readme, [Text.UTF8Encoding]::new($true))
    if (Test-Path -LiteralPath (Join-Path $repo 'LICENSE')) { Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $payload -Force }
    $forbidden = @(Get-ChildItem -LiteralPath $payload -Recurse -File | Where-Object {
        $_.Name -match '(?i)(^appsettings|^secrets\.|connectionstrings|DatabaseTools|Tests\.)' -or $_.Extension -in @('.pdb','.cs','.sql','.bak','.mdf','.ldf','.pfx','.p12','.trx','.msi')
    })
    if ($forbidden.Count) { throw ('Forbidden payload files: '+($forbidden.Name -join ', ')) }
    $files = @(Get-ChildItem -LiteralPath $payload -Recurse -File | Sort-Object FullName | ForEach-Object {
        @{path=$_.FullName.Substring($payload.Length+1).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
    $dotNetVersion = [regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Vatowiec-Personal.iss')), "DotNetVersion = '([^']+)';").Groups[1].Value
    @{version=$Version;edition='Personal';configuration='Release';platform='win-x64';selfContained=$false;dotNetMinimum=$dotNetVersion;trimmed=$false;aot=$false;
      sourceCommit=(git rev-parse HEAD);uncommittedChanges=(@(git status --porcelain).Count -ne 0);sdk=(dotnet --version);localDbBundled=$false;
      files=$files} |
      ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $release 'payload-manifest.json') -Encoding UTF8
    & $IsccPath "/DAppVersion=$Version" "/DFileVersion=$fileVersion" "/DSourceDir=$payload" "/DReleaseDir=$release" (Join-Path $PSScriptRoot 'Vatowiec-Personal.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno compilation failed.' }
    $installer = Join-Path $release "VATowiec-$Version-Setup.exe"
    $hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifestHash = (Get-FileHash -LiteralPath (Join-Path $release 'payload-manifest.json')).Hash.ToLowerInvariant()
    @("$hash  $([IO.Path]::GetFileName($installer))", "$manifestHash  payload-manifest.json") | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ASCII
    Get-Item -LiteralPath $installer | Select-Object FullName,Length
    Write-Output "SHA256: $hash"
} finally { Pop-Location }
