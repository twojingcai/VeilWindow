<#
    VeilWindow unified publish script.
    Single source of truth for version: version.txt at project root.
    Usage (run from project root):
      .\publish.ps1
      .\publish.ps1 -WithRelease     # also create GitHub Release via gh CLI
#>
param(
    [switch]$WithRelease
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = $PSScriptRoot
$versionFile = Join-Path $root 'version.txt'
$csproj = Join-Path $root 'VeilWindow.csproj'

# 1) Read the single version source.
if (-not (Test-Path -LiteralPath $versionFile)) { throw "Version file not found: $versionFile" }
$version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "version.txt must be x.y.z, got: $version" }

# 2) Locate a dotnet that actually has an SDK (PATH may be runtime-only).
$dotnet = $null
$pathDotnet = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if ($pathDotnet) {
    $sdks = & $pathDotnet --list-sdks 2>$null
    if ($LASTEXITCODE -eq 0 -and $sdks) { $dotnet = $pathDotnet }
}
if (-not $dotnet) {
    $fallback = 'C:\Users\Administrator\WorkBuddy\2026-11-27-10-48-45\.dotnet\dotnet.exe'
    if (Test-Path -LiteralPath $fallback) { $dotnet = $fallback }
}
if (-not $dotnet) { throw 'No dotnet SDK found' }

# 3) All outputs go under a version-named folder; no zip at project root.
$outDir = Join-Path $root "bin\Publish\$version"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

Write-Host "Version source: $versionFile"
Write-Host "Version       : $version"
Write-Host "dotnet        : $dotnet"
Write-Host "Output dir    : $outDir"

& $dotnet publish $csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -o $outDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed, exit code $LASTEXITCODE" }

$exe = Join-Path $outDir 'VeilWindow.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Publish output not found: $exe" }

# 4) Package. Retry a few times: sync tools (e.g. Baidu Netdisk) may briefly
#    lock the freshly written exe with an *.uploading.cfg sidecar file.
$zip = Join-Path $outDir "VeilWindow-v$version-win-x64.zip"
if ([System.IO.File]::Exists($zip)) { [System.IO.File]::Delete($zip) }
$packed = $false
for ($attempt = 1; $attempt -le 5 -and -not $packed; $attempt++) {
    Get-ChildItem -LiteralPath $outDir -Filter '*.uploading.cfg' -File -ErrorAction SilentlyContinue |
        ForEach-Object { try { [System.IO.File]::Delete($_.FullName) } catch { } }
    try {
        Compress-Archive -Path $exe -DestinationPath $zip -Force -ErrorAction Stop
        $packed = $true
    } catch {
        Write-Warning "Package attempt $attempt failed, retrying..."
        Start-Sleep -Milliseconds 800
    }
}
if (-not $packed) { throw 'Cannot package exe: file is locked by another process' }

$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$exeInfo = (Get-Item -LiteralPath $exe).VersionInfo

Write-Host ''
Write-Host '=== Publish complete ==='
Write-Host "Version    : $version"
Write-Host "exe version: $($exeInfo.FileVersion)"
Write-Host "zip        : $zip"
Write-Host "zip bytes  : $((Get-Item -LiteralPath $zip).Length)"
Write-Host "SHA256     : $hash"
Write-Host "Git tag    : v$version"

# 5) Release notes template (copy into Release to avoid manual version/hash typos).
$notes = @"
VeilWindow v$version

Package: VeilWindow-v$version-win-x64.zip
SHA256: $hash

- Self-contained single file, no .NET install required
- Requires admin privileges (to hide elevated windows)
- Extract and run VeilWindow.exe

Full changelog: https://github.com/twojingcai/VeilWindow/compare/v$version...NEXT
"@
$notesPath = Join-Path $outDir 'release-notes.txt'
[System.IO.File]::WriteAllText($notesPath, $notes)
Write-Host "Release notes: $notesPath"

if ($WithRelease) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        Write-Warning 'gh CLI not found; skipped automatic Release. Artifacts are ready locally.'
    } else {
        gh release create "v$version" $zip --title "VeilWindow v$version" --notes-file $notesPath --verify-tag
    }
}
