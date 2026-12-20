#Requires -Version 5.1
# Kontrola zależności pobieranych przez instalator (ADR-091): adres, SHA-256 i podpis Microsoftu przed budowaniem.
# Skrypt niczego nie instaluje. Te same adresy i skróty są w Vatowiec-Personal.iss — zmieniaj je razem.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$iss=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Vatowiec-Personal.iss'))
$directory=Join-Path $env:LOCALAPPDATA 'Vatowiec\Downloads\SQL2025'
New-Item -ItemType Directory -Path $directory -Force | Out-Null
foreach($item in @(
    @('SqlLocalDB.msi','https://download.microsoft.com/download/dea8c210-c44a-4a9d-9d80-0c81578860c5/ENU/SqlLocalDB.msi','c8cf7455b79f4018c895098392bb80c2b5cba0d1e3ecfa22dd6fad7873894561'),
    @('VC_redist.x64.exe','https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe','cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b')
)){
    if(-not $iss.Contains($item[1]) -or -not $iss.Contains($item[2])){ throw "Vatowiec-Personal.iss: inny adres albo skrót $($item[0])." }
    $file=Join-Path $directory $item[0]
    if(-not (Test-Path -LiteralPath $file)){ & curl.exe --fail --silent --show-error --location --output $file $item[1]; if($LASTEXITCODE -ne 0){ throw "Nie pobrano $($item[0])." } }
    if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $item[2]){ throw "$($item[0]): niezgodny SHA-256. Sprawdź oficjalne źródło przed zmianą przypięcia." }
    $signature=Get-AuthenticodeSignature -LiteralPath $file
    if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,'){ throw "$($item[0]): brak ważnego podpisu Microsoftu." }
    Write-Output $file
}
