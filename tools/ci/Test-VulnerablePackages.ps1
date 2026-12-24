# Skan podatnych zależności (CI i lokalnie). Brak podatności ogłasza tylko po pełnym raporcie: polecenie zakończone powodzeniem,
# bez zgłoszonych błędów źródeł i z każdym projektem rozwiązania. Niepełny raport to błąd, nigdy „brak podatności”.
# -ReportPath — gotowy raport JSON zamiast uruchamiania dotnet (testy).
param(
    [string]$Solution = (Join-Path $PSScriptRoot '../../Vatowiec.slnx'),
    [string]$ReportPath
)
$ErrorActionPreference = 'Stop'

function Stop-Scan([string]$Message) {
    Write-Output "::error::Skan zależności: $Message"
    exit 1
}

if ($ReportPath) { $text = [IO.File]::ReadAllText($ReportPath) }
else {
    $text = dotnet list $Solution package --vulnerable --include-transitive --format json | Out-String
    if ($LASTEXITCODE -ne 0) { Stop-Scan "polecenie dotnet zakończyło się kodem $LASTEXITCODE." }
}
try { $report = $text | ConvertFrom-Json } catch { Stop-Scan 'raport nie jest poprawnym plikiem JSON.' }
if ($null -eq $report) { Stop-Scan 'raport jest pusty.' }

$problems = @($report.problems | Where-Object { $_ })
if ($problems.Count -gt 0) { Stop-Scan ('raport zgłasza problemy: ' + (($problems | ForEach-Object { $_.text }) -join '; ')) }
if (@($report.sources | Where-Object { $_ }).Count -eq 0) { Stop-Scan 'raport nie podaje źródła pakietów.' }

$root = Split-Path (Resolve-Path $Solution).Path
$expected = @(([xml][IO.File]::ReadAllText((Resolve-Path $Solution).Path)).SelectNodes('//Project') |
    ForEach-Object { [IO.Path]::GetFullPath((Join-Path $root $_.Path)).Replace('\', '/') })
$scanned = @($report.projects | Where-Object { $_.path } | ForEach-Object { [IO.Path]::GetFullPath($_.path).Replace('\', '/') })
if ($expected.Count -eq 0) { Stop-Scan 'rozwiązanie nie ma projektów.' }
$missing = @($expected | Where-Object { $scanned -notcontains $_ })
if ($missing.Count -gt 0) { Stop-Scan ('raport nie obejmuje projektów: ' + ($missing -join ', ')) }

$found = @($report.projects | ForEach-Object { $_.frameworks } | Where-Object { $_ } |
    ForEach-Object { @($_.topLevelPackages) + @($_.transitivePackages) } | Where-Object { $_ -and $_.vulnerabilities })
if ($found.Count -gt 0) {
    $found | ForEach-Object { Write-Output "::error::Podatny pakiet $($_.id) $($_.resolvedVersion)" }
    exit 1
}
Write-Output "Brak znanych podatnych pakietów w $($scanned.Count) projektach."
exit 0
