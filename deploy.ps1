# 🚀 MASTER DEPLOYMENT SCRIPT
# Handles: Git Push -> Build (Full Stack) -> FTP Upload to MonsterASP
param(
    [string]$FtpHost = "ftp://site48806.siteasp.net",
    [string]$FtpUser = "site48806",
    [string]$FtpPass = "Vision2030#."
)

$ErrorActionPreference = "Stop"
Write-Host "🔥 STARTING DANSTORE DEPLOYMENT 🔥" -ForegroundColor Cyan

# ---------------------------------------------------------
# 1. GIT PUSH
# ---------------------------------------------------------
Write-Host "`n📦 1. Pushing Code to GitHub..." -ForegroundColor Yellow
git add .
$commitMsg = Read-Host "Enter commit message (default: 'Update DanStore')"
if ([string]::IsNullOrWhiteSpace($commitMsg)) { $commitMsg = "Update DanStore" }
git commit -m "$commitMsg"
git push
Write-Host "✅ Code pushed to GitHub!" -ForegroundColor Green

# ---------------------------------------------------------
# 2. BUILD PROJECT
# ---------------------------------------------------------
Write-Host "`n⚙️ 2. Building Full Stack (Backend + Frontend)..." -ForegroundColor Yellow
$projectDir = ".\StoreAPI"
$publishDir = "$projectDir\publish"

# Clean previous publish
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

# Publish (StoreAPI.csproj automatically builds Frontend into wwwroot)
dotnet publish "$projectDir\StoreAPI.csproj" -c Release -o $publishDir
Write-Host "✅ Build Complete!" -ForegroundColor Green

# ---------------------------------------------------------
# 3. FTP UPLOAD
# ---------------------------------------------------------
Write-Host "`n🚀 3. Uploading to MonsterASP.NET..." -ForegroundColor Yellow

$webClient = New-Object System.Net.WebClient
$webClient.Credentials = New-Object System.Net.NetworkCredential($FtpUser, $FtpPass)

function Upload-File ($LocalPath, $RemotePath) {
    Write-Host "Uploading $(Split-Path $LocalPath -Leaf) ..." -NoNewline
    $uri = New-Object System.Uri($RemotePath)
    $webClient.UploadFile($uri, "STOR", $LocalPath)
    Write-Host " Done" -ForegroundColor Gray
}

function Create-Directory ($RemotePath) {
    try {
        $uri = New-Object System.Uri($RemotePath)
        $request = [System.Net.WebRequest]::Create($uri)
        $request.Method = [System.Net.WebRequestMethods+Ftp]::MakeDirectory
        $request.Credentials = $webClient.Credentials
        $response = $request.GetResponse()
        $response.Close()
    }
    catch { } # Ignore if exists
}

# Recursive Upload
$files = Get-ChildItem $publishDir -Recurse
foreach ($item in $files) {
    $relativePath = $item.FullName.Substring((Get-Item $publishDir).FullName.Length).Replace("\", "/")
    $remoteUrl = "$FtpHost/wwwroot$relativePath"
    
    if ($item.PSIsContainer) {
        Create-Directory $remoteUrl
    }
    else {
        Upload-File $item.FullName $remoteUrl
    }
}

Write-Host "`n🎉🎉🎉 DEPLOYMENT SUCCESSFUL! 🎉🎉🎉" -ForegroundColor Magenta
Write-Host "Site URL: http://danstore.runasp.net"
