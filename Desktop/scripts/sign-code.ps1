<#
.SYNOPSIS
  Signs DanStore's programs with its code-signing certificate (Authenticode),
  so Windows shows who made them instead of "Unknown publisher", and Smart App
  Control lets them run.

.DESCRIPTION
  Two ways to sign, picked from the environment:

  SSL.com eSigner (cloud signing, what releases use):
    ESIGNER_USERNAME, ESIGNER_PASSWORD, ESIGNER_TOTP_SECRET and, when the
    account has more than one certificate, ESIGNER_CREDENTIAL_ID.
    CODESIGNTOOL_PATH points at SSL.com's CodeSignTool folder; without it the
    tool is downloaded (it brings its own Java).

  A certificate in this PC's certificate store (a USB token, or a cloud key
  that shows up as one):
    DANSTORE_SIGN_THUMBPRINT, the certificate's SHA-1 thumbprint.

  With neither, it signs nothing and says so (exit code 0), unless -Require.
  Every file it signs is checked afterwards: a file that doesn't end up with a
  valid signature fails the run.

.EXAMPLE
  ./scripts/sign-code.ps1 artifacts/publish/x64/DanStore.exe
  ./scripts/sign-code.ps1 -Configured     # prints True or False
#>
param(
    [Parameter(Position = 0, ValueFromRemainingArguments)]
    [string[]] $Path = @(),
    # Fail when no way to sign is set up.
    [switch] $Require,
    # Only say whether signing is set up.
    [switch] $Configured
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$CodeSignToolVersion = 'v1.3.2'
$TimestampUrl = 'http://ts.ssl.com'

function Get-Method {
    if ($env:ESIGNER_USERNAME -and $env:ESIGNER_PASSWORD -and $env:ESIGNER_TOTP_SECRET) { return 'esigner' }
    if ($env:DANSTORE_SIGN_THUMBPRINT) { return 'store' }
    return $null
}

$method = Get-Method
if ($Configured) { return [bool] $method }
if (-not $method) {
    if ($Require) { throw 'Code signing is required, but neither eSigner (ESIGNER_*) nor a certificate thumbprint (DANSTORE_SIGN_THUMBPRINT) is set up.' }
    Write-Warning "Not code-signed (no certificate set up): $($Path -join ', ')"
    return
}

function Get-CodeSignTool {
    if ($env:CODESIGNTOOL_PATH -and (Test-Path (Join-Path $env:CODESIGNTOOL_PATH 'CodeSignTool.bat'))) { return $env:CODESIGNTOOL_PATH }
    $folder = Join-Path ([IO.Path]::GetTempPath()) "CodeSignTool-$CodeSignToolVersion"
    if (-not (Test-Path (Join-Path $folder 'CodeSignTool.bat'))) {
        $zip = "$folder.zip"
        Invoke-WebRequest "https://github.com/SSLcom/CodeSignTool/releases/download/$CodeSignToolVersion/CodeSignTool-$CodeSignToolVersion-windows.zip" -OutFile $zip
        Expand-Archive $zip $folder -Force
        Remove-Item $zip -Force
        # Some releases put everything one folder down.
        $inner = Get-ChildItem $folder -Recurse -Filter CodeSignTool.bat | Select-Object -First 1
        if (-not $inner) { throw "CodeSignTool.bat isn't in the $CodeSignToolVersion download" }
        $folder = $inner.DirectoryName
    }
    $env:CODESIGNTOOL_PATH = $folder
    return $folder
}

function Find-SignTool {
    $found = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
    if ($found) { return $found }
    $kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    $found = Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.DirectoryName -match '\\x64$' } | Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $found) { throw 'signtool.exe is needed (it comes with the Windows SDK)' }
    return $found.FullName
}

function Invoke-ESigner([string] $file) {
    $tool = Get-CodeSignTool
    # Java and the jar are run directly rather than through CodeSignTool.bat,
    # so a password with & or % in it reaches the tool as typed.
    $java = Get-ChildItem $tool -Recurse -Filter java.exe | Select-Object -First 1
    $jar = Get-ChildItem (Join-Path $tool 'jar') -Filter 'code_sign_tool-*.jar' | Select-Object -First 1
    if (-not $java -or -not $jar) { throw "CodeSignTool in $tool has no Java or no jar" }
    # SSL.com's production service (the same settings SSL.com's own GitHub Action writes).
    $conf = Join-Path $tool 'conf'
    New-Item -ItemType Directory -Force $conf | Out-Null
    @(
        'CLIENT_ID=kaXTRACNijSWsFdRKg_KAfD3fqrBlzMbWs6TwWHwAn8',
        'OAUTH2_ENDPOINT=https://login.ssl.com/oauth2/token',
        'CSC_API_ENDPOINT=https://cs.ssl.com',
        "TSA_URL=$TimestampUrl",
        "TSA_LEGACY_URL=$TimestampUrl/legacy"
    ) | Set-Content (Join-Path $conf 'code_sign_tool.properties') -Encoding ascii

    # Signed into a folder of its own, then moved over the original: the tool
    # asks before overwriting, and nobody is there to answer.
    $out = Join-Path ([IO.Path]::GetTempPath()) "danstore-signed-$PID"
    New-Item -ItemType Directory -Force $out | Out-Null
    try {
        $arguments = @(
            '-jar', $jar.FullName, 'sign',
            "-username=$env:ESIGNER_USERNAME",
            "-password=$env:ESIGNER_PASSWORD",
            "-totp_secret=$env:ESIGNER_TOTP_SECRET",
            "-input_file_path=$file",
            "-output_dir_path=$out"
        )
        if ($env:ESIGNER_CREDENTIAL_ID) { $arguments += "-credential_id=$env:ESIGNER_CREDENTIAL_ID" }
        Push-Location $tool
        try {
            $output = & $java.FullName @arguments 2>&1 | Out-String
        }
        finally { Pop-Location }
        $signed = Join-Path $out (Split-Path $file -Leaf)
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $signed) -or $output -match '(?m)^Error') {
            # The tool's own words, without anything that could be a secret.
            $said = ($output -split "`r?`n" | Where-Object { $_ -match 'Error|error|invalid|denied' } | Select-Object -First 5) -join ' / '
            throw "eSigner couldn't sign $(Split-Path $file -Leaf): $said"
        }
        Move-Item $signed $file -Force
    }
    finally {
        Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Invoke-SignTool([string] $file) {
    $signtool = Find-SignTool
    & $signtool sign /sha1 $env:DANSTORE_SIGN_THUMBPRINT /fd sha256 /tr $TimestampUrl /td sha256 /q $file
    if ($LASTEXITCODE -ne 0) { throw "signtool couldn't sign $(Split-Path $file -Leaf)" }
}

foreach ($file in $Path) {
    $file = (Resolve-Path $file).Path
    $name = Split-Path $file -Leaf
    for ($attempt = 1; ; $attempt++) {
        try {
            if ($method -eq 'esigner') { Invoke-ESigner $file } else { Invoke-SignTool $file }
            break
        }
        catch {
            # The signing and timestamp services drop a request now and then.
            if ($attempt -ge 3) { throw }
            Write-Warning "Signing $name failed ($($_.Exception.Message)); trying again"
            Start-Sleep -Seconds (5 * $attempt)
        }
    }
    $signature = Get-AuthenticodeSignature $file
    if ($signature.Status -ne 'Valid') { throw "$name was signed, but Windows says its signature is $($signature.Status): $($signature.StatusMessage)" }
    if (-not $signature.TimeStamperCertificate) { throw "$name has no timestamp, so its signature would stop working when the certificate expires" }
    Write-Host "Signed $name ($($signature.SignerCertificate.GetNameInfo('SimpleName', $false)))"
}
