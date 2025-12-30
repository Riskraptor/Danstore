# 🚀 MASTER DEPLOYMENT SCRIPT (with Auto-Stop)
# Handles: Git Push -> Build -> Stop Site -> FTP Upload -> Start Site
param(
    [string]$FtpHost = "ftp://site48806.siteasp.net",
    [string]$FtpUser = "site48806",
    [string]$FtpPass = "Vision2030#."
)

$ErrorActionPreference = "Stop"
Write-Host "🔥 STARTING DANSTORE DEPLOYMENT 🔥" -ForegroundColor Cyan

# 1. GIT PUSH
Write-Host "`n📦 1. Pushing Code to GitHub..." -ForegroundColor Yellow
git add .
$commitMsg = Read-Host "Enter commit message (default: 'Update DanStore')"
if ([string]::IsNullOrWhiteSpace($commitMsg)) { $commitMsg = "Update DanStore" }
git commit -m "$commitMsg"
git push
Write-Host "✅ Code pushed to GitHub!" -ForegroundColor Green

# 2. BUILD PROJECT
Write-Host "`n⚙️ 2. Building Full Stack..." -ForegroundColor Yellow
$projectDir = ".\StoreAPI"
$publishDir = "$projectDir\publish"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish "$projectDir\StoreAPI.csproj" -c Release -o $publishDir
Write-Host "✅ Build Complete!" -ForegroundColor Green

# 3. FTP UPLOAD WITH APP_OFFLINE
Write-Host "`n🚀 3. Uploading to MonsterASP.NET..." -ForegroundColor Yellow
$webClient = New-Object System.Net.WebClient
$webClient.Credentials = New-Object System.Net.NetworkCredential($FtpUser, $FtpPass)

function Upload-File ($LocalPath, $RemotePath) {
    Write-Host "Uploading $(Split-Path $LocalPath -Leaf) ..." -NoNewline
    $uri = New-Object System.Uri($RemotePath)
    try {
        $webClient.UploadFile($uri, "STOR", $LocalPath)
        Write-Host " Done" -ForegroundColor Gray
    }
    catch {
        Write-Host " FAILED ($_.Exception.Message)" -ForegroundColor Red
        throw $_
    }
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
    catch { }
}

# A. STOP THE SITE (Upload app_offline.htm)
Write-Host "🛑 Stopping Remote Site (Uploading app_offline.htm)..." -ForegroundColor Magenta
$offlineFile = "app_offline.htm"
Set-Content $offlineFile "<html><body>Site is updating...</body></html>"
Upload-File (Get-Item $offlineFile).FullName "$FtpHost/wwwroot/$offlineFile"
Start-Sleep -Seconds 5 # Give IIS time to release locks

# B. UPLOAD FILES
Write-Host "📤 Uploading Files..."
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

# C. START THE SITE (Delete app_offline.htm)
Write-Host "🟢 Starting Remote Site (Removing app_offline.htm)..." -ForegroundColor Magenta
try {
    $request = [System.Net.WebRequest]::Create("$FtpHost/wwwroot/app_offline.htm")
    $request.Method = [System.Net.WebRequestMethods+Ftp]::DeleteFile
    $request.Credentials = $webClient.Credentials
    $response = $request.GetResponse()
    $response.Close()
}
catch { Write-Host "Warning: Could not delete app_offline.htm" -ForegroundColor Yellow }

# Cleanup local offline file
Remove-Item $offlineFile -ErrorAction SilentlyContinue

Write-Host "`n🎉🎉🎉 DEPLOYMENT SUCCESSFUL! 🎉🎉🎉" -ForegroundColor Magenta
Write-Host "Site URL: http://danstore.runasp.net"
