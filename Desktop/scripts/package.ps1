<#
.SYNOPSIS
  Builds DanStore for Windows: the native (ahead-of-time compiled) app for
  each architecture, its setup program, a portable zip, and latest.json, the
  file the app and the website read to find the newest release.

.EXAMPLE
  ./scripts/package.ps1                       # x64 and arm64, version from Directory.Build.props
  ./scripts/package.ps1 -Architectures x64    # just x64

  Output: artifacts/release/
    DanStore-<version>-<arch>-setup.exe
    DanStore-<version>-<arch>-portable.zip
    latest.json
#>
param(
    [string[]] $Architectures = @('x64', 'arm64'),
    [string] $Version,
    [string] $BaseUrl = 'https://danstore.kavangi.co.ke/downloads/windows',
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot           # Desktop/
$artifacts = Join-Path $root 'artifacts'
$release = Join-Path $artifacts 'release'
$project = Join-Path $root 'src/DanStore.App/DanStore.App.csproj'
$framework = 'net10.0-windows10.0.19041.0'

if (-not $Version) {
    [xml] $props = Get-Content (Join-Path $root 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' should look like 1.2.3" }
Write-Host "DanStore $Version for $($Architectures -join ', ')"

function Find-InnoSetup {
    $candidates = @(
        (Get-Command iscc.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }
    if (-not $candidates) { throw 'Inno Setup 6 is needed: choco install innosetup (or winget install JRSoftware.InnoSetup)' }
    return @($candidates)[0]
}

function Describe([string] $path) {
    $item = Get-Item $path
    [ordered] @{
        url    = "$BaseUrl/$($item.Name)"
        sha256 = (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()
        size   = $item.Length
    }
}

Remove-Item $release -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $release | Out-Null
$iscc = Find-InnoSetup
$setup = [ordered] @{}
$portable = [ordered] @{}

foreach ($arch in $Architectures) {
    $publish = Join-Path $artifacts "publish/$arch"
    Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue

    Write-Host "::group::Publish $arch"
    dotnet publish $project -c $Configuration -f $framework -r "win-$arch" -o $publish "-p:Version=$Version" -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $arch" }
    Write-Host '::endgroup::'
    Get-ChildItem $publish -Include *.pdb, *.dbg -Recurse | Remove-Item -Force

    $exe = Join-Path $publish 'DanStore.exe'
    if (-not (Test-Path $exe)) { throw "No DanStore.exe in $publish" }
    $size = (Get-ChildItem $publish -Recurse | Measure-Object Length -Sum).Sum
    Write-Host ("{0}: DanStore.exe {1:N1} MB, folder {2:N1} MB" -f $arch, ((Get-Item $exe).Length / 1MB), ($size / 1MB))

    $zip = Join-Path $release "DanStore-$Version-$arch-portable.zip"
    Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip -CompressionLevel Optimal
    $portable[$arch] = Describe $zip

    Write-Host "::group::Setup $arch"
    & $iscc /Q "/DAppVersion=$Version" "/DArch=$arch" "/DSourceDir=$publish" "/DOutputDir=$release" (Join-Path $root 'installer/DanStore.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed for $arch" }
    Write-Host '::endgroup::'
    $setup[$arch] = Describe (Join-Path $release "DanStore-$Version-$arch-setup.exe")
}

$notesFile = Join-Path $root 'installer/release-notes.txt'
$manifest = [ordered] @{
    version  = $Version
    released = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    notes    = if (Test-Path $notesFile) { (Get-Content $notesFile -Raw).Trim() } else { $null }
    setup    = $setup
    portable = $portable
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $release 'latest.json') -Encoding utf8NoBOM
Get-ChildItem $release | Format-Table Name, @{ n = 'MB'; e = { '{0:N1}' -f ($_.Length / 1MB) } } -AutoSize
