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
    latest.json.sig   with the release key in $env:DANSTORE_RELEASE_KEY (a PEM
                      private key): installed copies only update themselves
                      to a latest.json that carries it

  When a code-signing certificate is set up (see scripts/sign-code.ps1),
  DanStore.exe, the libraries that come unsigned, the setup program and its
  uninstaller are signed with it.
#>
param(
    [string[]] $Architectures = @('x64', 'arm64'),
    [string] $Version,
    [string] $BaseUrl = 'https://danstore.kavangi.co.ke/downloads/windows',
    [string] $Configuration = 'Release',
    # Fail rather than leave latest.json unsigned.
    [switch] $RequireSignature,
    # Fail rather than leave the programs without a code signature.
    [switch] $RequireCodeSignature
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot           # Desktop/
$artifacts = Join-Path $root 'artifacts'
$release = Join-Path $artifacts 'release'
$project = Join-Path $root 'src/DanStore.App/DanStore.App.csproj'
$command = Join-Path $root 'src/DanStore.Command/DanStore.Command.csproj'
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

function Find-OpenSsl {
    $candidates = @(
        (Get-Command openssl -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
        "$env:ProgramFiles\Git\usr\bin\openssl.exe",
        "$env:ProgramFiles\OpenSSL\bin\openssl.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }
    if (-not $candidates) { throw 'OpenSSL is needed to sign the release (it comes with Git for Windows)' }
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

$sign = Join-Path $PSScriptRoot 'sign-code.ps1'
$codeSigning = [bool] (& $sign -Configured)
if ($RequireCodeSignature -and -not $codeSigning) { & $sign -Require }
$innoSigning = @()
if ($codeSigning) {
    # Inno Setup signs the setup and its uninstaller with the same script;
    # $q and $f are its quote and file name. The signed uninstaller is kept,
    # so the second architecture doesn't sign it again.
    $shell = (Get-Process -Id $PID).Path
    $uninstallers = Join-Path $artifacts 'signed-uninstaller'
    New-Item -ItemType Directory -Force $uninstallers | Out-Null
    $innoSigning = @('/DSignCode=1', "/DSignedUninstallerDir=$uninstallers", ('/Sdanstore=$q' + $shell + '$q -NoProfile -ExecutionPolicy Bypass -File $q' + $sign + '$q $f'))
}
Write-Host ('Code signing: ' + $(if ($codeSigning) { 'on' } else { 'off (no certificate set up)' }))
$setup = [ordered] @{}
$portable = [ordered] @{}

foreach ($arch in $Architectures) {
    $publish = Join-Path $artifacts "publish/$arch"
    Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue

    Write-Host "::group::Publish $arch"
    dotnet publish $project -c $Configuration -f $framework -r "win-$arch" -o $publish "-p:Version=$Version" -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $arch" }
    # danstore.exe, for terminals, in a folder of its own: that one goes on PATH.
    dotnet publish $command -c $Configuration -r "win-$arch" -o (Join-Path $publish 'bin') "-p:Version=$Version" -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of the danstore command failed for $arch" }
    Write-Host '::endgroup::'
    Get-ChildItem $publish -Include *.pdb, *.dbg -Recurse | Remove-Item -Force

    $exe = Join-Path $publish 'DanStore.exe'
    if (-not (Test-Path $exe)) { throw "No DanStore.exe in $publish" }
    if (-not (Test-Path (Join-Path $publish 'bin/danstore.exe'))) { throw "No bin/danstore.exe in $publish" }
    if ($codeSigning) {
        # Smart App Control checks every program and library it loads; the
        # ones their makers already signed keep their own signature.
        $unsigned = Get-ChildItem $publish -Recurse -Include *.exe, *.dll | Where-Object { (Get-AuthenticodeSignature $_.FullName).Status -eq 'NotSigned' }
        & $sign @($unsigned.FullName)
    }
    $size = (Get-ChildItem $publish -Recurse | Measure-Object Length -Sum).Sum
    Write-Host ("{0}: DanStore.exe {1:N1} MB, folder {2:N1} MB" -f $arch, ((Get-Item $exe).Length / 1MB), ($size / 1MB))

    $zip = Join-Path $release "DanStore-$Version-$arch-portable.zip"
    Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip -CompressionLevel Optimal
    $portable[$arch] = Describe $zip

    Write-Host "::group::Setup $arch"
    & $iscc /Q "/DAppVersion=$Version" "/DArch=$arch" "/DSourceDir=$publish" "/DOutputDir=$release" @innoSigning (Join-Path $root 'installer/DanStore.iss')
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
$manifestPath = Join-Path $release 'latest.json'
$manifest | ConvertTo-Json -Depth 5 | Set-Content $manifestPath -Encoding utf8NoBOM

# The signature covers latest.json byte for byte, and with it every file's SHA-256.
if ($env:DANSTORE_RELEASE_KEY) {
    $openssl = Find-OpenSsl
    $key = Join-Path ([IO.Path]::GetTempPath()) "danstore-release-$PID.pem"
    $der = "$manifestPath.der"
    try {
        Set-Content $key $env:DANSTORE_RELEASE_KEY.Trim() -Encoding ascii
        & $openssl dgst -sha256 -sign $key -out $der $manifestPath
        if ($LASTEXITCODE -ne 0) { throw 'Signing latest.json failed: is DANSTORE_RELEASE_KEY a PEM private key?' }
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($der)) | Set-Content "$manifestPath.sig" -Encoding ascii -NoNewline
        Write-Host 'latest.json signed with the release key'
    }
    finally {
        Remove-Item $key, $der -Force -ErrorAction SilentlyContinue
    }
}
elseif ($RequireSignature) {
    throw 'DANSTORE_RELEASE_KEY is needed: installed copies of DanStore refuse an unsigned latest.json'
}
else {
    Write-Warning 'latest.json is not signed (no DANSTORE_RELEASE_KEY), so installed copies would not update to this build'
}
Get-ChildItem $release | Format-Table Name, @{ n = 'MB'; e = { '{0:N1}' -f ($_.Length / 1MB) } } -AutoSize
