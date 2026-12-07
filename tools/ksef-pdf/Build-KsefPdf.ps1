#Requires -Version 5.1
# ADR-064: builds ksef-pdf.exe - the unmodified Ministry of Finance PDF visualisation generator
# (CIRFMF/ksef-pdf-generator, pinned commit) + the thin VATowiec wrapper (cli.ts), packed into a single
# executable with the official Node.js --build-sea. Everything downloaded is pinned and verified.
# Output: artifacts\ksef-pdf\ksef-pdf.exe and ksef-pdf.json (versions + SHA-256). Nothing is installed.
# To update the MF generator: change $MfVersion/$MfCommit, rebuild, test, update ADR-064 and notices.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'

$NodeVersion = '26.14.0'
$NodeZipSha256 = '3A86E25CDDBF8D669289F91130C59BA6B0D4A0F4726A5A1D85F26EA50806920C'
$MfRepository = 'https://github.com/CIRFMF/ksef-pdf-generator.git'
$MfVersion = '1.1.48'
$MfCommit = 'd766b7b79486ed401cd40fac27402ffecd672bd7'

$toolDirectory = $PSScriptRoot
$repository = (Resolve-Path (Join-Path $toolDirectory '..\..')).Path
$output = Join-Path $repository 'artifacts\ksef-pdf'
$work = Join-Path $output 'work'

function Invoke-Checked([string]$file, [string[]]$arguments) {
    & $file @arguments
    if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE): $file $($arguments -join ' ')" }
}

# 1. Portable Node.js (official zip, pinned SHA-256), cached outside the repository.
$downloads = Join-Path $env:LOCALAPPDATA 'Vatowiec\Downloads'
$nodeName = "node-v$NodeVersion-win-x64"
$nodeZip = Join-Path $downloads "$nodeName.zip"
$nodeDirectory = Join-Path $downloads $nodeName
New-Item -ItemType Directory -Path $downloads -Force | Out-Null
if (-not (Test-Path -LiteralPath $nodeZip)) {
    Invoke-WebRequest -Uri "https://nodejs.org/dist/v$NodeVersion/$nodeName.zip" -OutFile $nodeZip -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $nodeZip -Algorithm SHA256).Hash -ne $NodeZipSha256) {
    throw 'Node.js archive hash differs from the pinned value. Review the official release before changing the pin. Nothing executed.'
}
if (-not (Test-Path -LiteralPath (Join-Path $nodeDirectory 'node.exe'))) {
    Expand-Archive -LiteralPath $nodeZip -DestinationPath $downloads -Force
}
$node = Join-Path $nodeDirectory 'node.exe'
$npm = Join-Path $nodeDirectory 'npm.cmd'
$env:PATH = "$nodeDirectory;$env:PATH"
$env:NODE_OPTIONS = ''

# 2. Fresh work directory (only our own artifacts\ksef-pdf\work).
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Path $work -Force | Out-Null

# 3. MF generator at the pinned commit, without any change.
$mf = Join-Path $work 'mf'
Invoke-Checked git @('clone', '--quiet', '--filter=blob:none', '--no-checkout', $MfRepository, $mf)
Invoke-Checked git @('-C', $mf, '-c', 'advice.detachedHead=false', 'checkout', '--quiet', $MfCommit)
if ((& git -C $mf rev-parse HEAD) -ne $MfCommit) { throw 'MF generator checkout is not the pinned commit.' }
if (-not (Select-String -LiteralPath (Join-Path $mf 'LICENSE') -Pattern '^MIT License' -Quiet)) { throw 'MF generator licence changed - review before building.' }
$mfPackage = Get-Content -LiteralPath (Join-Path $mf 'package.json') -Raw | ConvertFrom-Json
if ($mfPackage.version -ne $MfVersion) { throw "MF generator version $($mfPackage.version) differs from pinned $MfVersion." }

# 4. Dependencies exactly from the lock files, without install scripts.
Push-Location $mf
try { Invoke-Checked $npm @('ci', '--omit=dev', '--ignore-scripts', '--no-audit', '--no-fund') } finally { Pop-Location }
Copy-Item -LiteralPath (Join-Path $toolDirectory 'cli.ts'), (Join-Path $toolDirectory 'package.json'), (Join-Path $toolDirectory 'package-lock.json') -Destination $work
Push-Location $work
try {
    Invoke-Checked $npm @('ci', '--ignore-scripts', '--no-audit', '--no-fund')
    "export const MF_VERSION = '$MfVersion';`nexport const MF_COMMIT = '$MfCommit';`n" | Set-Content -LiteralPath 'build-info.ts' -Encoding ASCII

    # 5. One CommonJS bundle (MF source + wrapper); licence comments go to bundle.js.LEGAL.txt.
    $esbuild = Join-Path $work 'node_modules\esbuild\bin\esbuild'
    Invoke-Checked $node @($esbuild, 'cli.ts', '--bundle', '--platform=node', '--format=cjs', '--target=node26',
        '--alias:@shared=./mf/src/shared', '--legal-comments=external', '--log-level=warning', '--metafile=meta.json', '--outfile=bundle.js')

    # 6. Single executable; the environment (NODE_OPTIONS) cannot add runtime options.
    # Browser-oriented code probes localStorage; without Web Storage Node does not print a warning.
    @{
        main = 'bundle.js'
        output = 'ksef-pdf.exe'
        disableExperimentalSEAWarning = $true
        useCodeCache = $true
        execArgv = @('--no-experimental-webstorage')
        execArgvExtension = 'none'
    } | ConvertTo-Json | Set-Content -LiteralPath 'sea-config.json' -Encoding ASCII
    Invoke-Checked $node @('--build-sea', 'sea-config.json')
} finally { Pop-Location }

# 7. Licences of everything inside the executable: Node.js, the MF generator and its runtime packages.
$licenses = Join-Path $output 'licenses'
if (Test-Path -LiteralPath $licenses) { Remove-Item -LiteralPath $licenses -Recurse -Force }
function Copy-Licence([string]$from, [string]$name) {
    $files = @(Get-ChildItem -LiteralPath $from -File | Where-Object { $_.Name -match '^(LICEN[SC]E|COPYING|NOTICE)' })
    if ($files.Count -eq 0) { throw "No licence file for $name - review before distributing." }
    $target = Join-Path $licenses $name
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    $files | Copy-Item -Destination $target
}
Copy-Licence $nodeDirectory 'node'
Copy-Licence $mf 'ksef-pdf-generator'
# Only packages whose files esbuild actually put into the bundle (esbuild metafile inputs).
$inputs = (Get-Content -LiteralPath (Join-Path $work 'meta.json') -Raw | ConvertFrom-Json).inputs.PSObject.Properties.Name
$packages = $inputs | ForEach-Object { if ($_ -match '^mf/node_modules/((@[^/]+/)?[^/]+)/') { $Matches[1] } } | Sort-Object -Unique
foreach ($package in $packages) {
    $directory = Join-Path $mf ('node_modules/' + $package)
    $manifest = Get-Content -LiteralPath (Join-Path $directory 'package.json') -Raw | ConvertFrom-Json
    Copy-Licence $directory ($package.Replace('/', '+') + '@' + $manifest.version)
}
# pdfmake embeds the Roboto font (vfs_fonts, SIL OFL 1.1); its package ships no font licence file.
Copy-Item -Path (Join-Path $toolDirectory 'licenses\*') -Destination $licenses -Recurse -Force

# 8. Smoke test and result.
$exe = Join-Path $output 'ksef-pdf.exe'
Copy-Item -LiteralPath (Join-Path $work 'ksef-pdf.exe') -Destination $exe -Force
Copy-Item -LiteralPath (Join-Path $work 'bundle.js.LEGAL.txt') -Destination (Join-Path $licenses 'bundle-legal-comments.txt') -Force
Remove-Item -LiteralPath (Join-Path $output 'ksef-pdf.LEGAL.txt') -ErrorAction SilentlyContinue
$version = & $exe --version | ConvertFrom-Json
if ($version.mfCommit -ne $MfCommit -or $version.node -ne "v$NodeVersion") { throw 'Built executable reports unexpected versions.' }
[ordered]@{
    mfVersion = $MfVersion
    mfCommit = $MfCommit
    node = "v$NodeVersion"
    sha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'ksef-pdf.json') -Encoding ASCII
Remove-Item -LiteralPath $work -Recurse -Force
Write-Output $exe
