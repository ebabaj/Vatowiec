#Requires -Version 5.1
# Kontrola składników Microsoftu pobieranych przez instalator (ADR-091 §3 i §7): adres, SHA-256 i podpis Microsoftu przed budowaniem.
# Skrypt niczego nie instaluje. Te same adresy, skróty i wersja .NET są w Vatowiec-Personal.iss — zmieniaj je razem.
# Nowe wydanie .NET 10: adresy i SHA-512 z https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$iss=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Vatowiec-Personal.iss'))
$directory=Join-Path $env:LOCALAPPDATA 'Vatowiec\Downloads\InstallerDependencies'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$dotNet=[regex]::Match($iss,"DotNetVersion = '(10\.0\.\d+)';")
if(-not $dotNet.Success){ throw 'Vatowiec-Personal.iss: brak DotNetVersion 10.0.x.' }
$dotNetVersion=$dotNet.Groups[1].Value
foreach($item in @(
    @('SqlLocalDB.msi','https://download.microsoft.com/download/dea8c210-c44a-4a9d-9d80-0c81578860c5/ENU/SqlLocalDB.msi','c8cf7455b79f4018c895098392bb80c2b5cba0d1e3ecfa22dd6fad7873894561'),
    @('VC_redist.x64.exe','https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe','cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b'),
    # SHA-512 z releases.json MF: dd733763…7890 (runtime), 168a5b85…e764 (ASP.NET Core) — sprawdzone 2026-12-21.
    @("dotnet-runtime-$dotNetVersion-win-x64.exe","https://builds.dotnet.microsoft.com/dotnet/Runtime/$dotNetVersion/dotnet-runtime-$dotNetVersion-win-x64.exe",'259da996c3c0a53e785602978964f4ded48eda3e108cef27b3b0c0d8d74befa1'),
    @("aspnetcore-runtime-$dotNetVersion-win-x64.exe","https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/$dotNetVersion/aspnetcore-runtime-$dotNetVersion-win-x64.exe",'d1e9bacc8bd5eed0dc246bc5cb612a5d3251edb0e3ef4cd7c9f5b4f27f6f8903')
)){
    if(-not $iss.Contains("'"+$item[1]+"'")){ throw "Vatowiec-Personal.iss: inny adres $($item[0]) (albo inna wersja niż DotNetVersion)." }
    if(-not $iss.Contains($item[2])){ throw "Vatowiec-Personal.iss: inny skrót $($item[0])." }
    $file=Join-Path $directory $item[0]
    if(-not (Test-Path -LiteralPath $file)){ & curl.exe --fail --silent --show-error --location --output $file $item[1]; if($LASTEXITCODE -ne 0){ throw "Nie pobrano $($item[0])." } }
    if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $item[2]){ throw "$($item[0]): niezgodny SHA-256. Sprawdź oficjalne źródło przed zmianą przypięcia." }
    $signature=Get-AuthenticodeSignature -LiteralPath $file
    # SQL i Visual C++ podpisuje „CN=Microsoft Corporation”, instalatory .NET — „CN=.NET, O=Microsoft Corporation”.
    if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^CN=Microsoft Corporation,|^CN=\.NET, O=Microsoft Corporation,)'){ throw "$($item[0]): brak ważnego podpisu Microsoftu." }
    Write-Output $file
}
