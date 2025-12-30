# 🚀 MASTER DEPLOYMENT SCRIPT (Incremental + Auto-Stop)
# Handles: Git Push -> Build -> Stop Site -> Smart FTP Upload -> Start Site
param(
    [string]$FtpHost = "ftp://site48806.siteasp.net",
    [string]$FtpUser = "site48806",
    [string]$FtpPass = "Vision2030#.",
    [switch]$ForceAll = $false
)

$ErrorActionPreference = "Stop"
$hashFile = "deploy_hashes.json"
$hashes = @{}

# Load previous hashes
if (Test-Path $hashFile) {
    $hashes = Get-Content $hashFile | ConvertFrom-Json -AsHashtable
}
if ($ForceAll) { Write-Host "ForceAll detected: Clearing previous file hashes." -ForegroundColor Yellow; $hashes = @{} }

Write-Host "🔥 STARTING DANSTORE SMART DEPLOYMENT 🔥" -ForegroundColor Cyan

# 1. GIT PUSH
Write-Host "`n📦 1. Pushing Code to GitHub..." -ForegroundColor Yellow
git add .
$commitMsg = Read-Host "Enter commit message (default: 'Smart Update')"
if ([string]::IsNullOrWhiteSpace($commitMsg)) { $commitMsg = "Smart Update" }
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

# 3. SMART FTP UPLOAD
Write-Host "`n🚀 3. Syncing to MonsterASP.NET..." -ForegroundColor Yellow
$webClient = New-Object System.Net.WebClient
$webClient.Credentials = New-Object System.Net.NetworkCredential($FtpUser, $FtpPass)

function Upload-File ($LocalPath, $RemotePath) {
    $uri = New-Object System.Uri($RemotePath)
    try {
        $webClient.UploadFile($uri, "STOR", $LocalPath)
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

function Get-FileHashString ($FilePath) {
    return (Get-FileHash $FilePath -Algorithm MD5).Hash
}

# START DEPLOYMENT
# We only stop the site if we actually need to upload .dll files or important configs
$files = Get-ChildItem $publishDir -Recurse
$filesToUpload = @()

foreach ($item in $files) {
    if ($item.PSIsContainer) { continue }
    if ($item.Name.EndsWith(".gz") -or $item.Name.EndsWith(".br")) { continue }
    
    $relativePath = $item.FullName.Substring((Get-Item $publishDir).FullName.Length)
    $currentHash = Get-FileHashString $item.FullName
    $storedHash = $hashes[$relativePath]

    if ($currentHash -ne $storedHash) {
        $filesToUpload += @{
            Item         = $item;
            RelativePath = $relativePath;
            Hash         = $currentHash
        }
    }
}

if ($filesToUpload.Count -eq 0) {
    Write-Host "✅ No changes detected. Everything is up to date!" -ForegroundColor Green
    exit
}

Write-Host "Changes detected: $($filesToUpload.Count) files to upload." -ForegroundColor Cyan

# Check if we need to stop the site (if any .dll or .exe changed)
$needsStop = $filesToUpload | Where-Object { $_.RelativePath -match "\.(dll|exe|json)$" }

if ($needsStop) {
    Write-Host "🛑 Stopping Remote Site (Uploading app_offline.htm from template)..." -ForegroundColor Magenta
    $offlineFile = "app_offline.htm"
    $templateContent = Get-Content ".\app_offline_template.htm" -Raw
    Set-Content $offlineFile $templateContent
    Upload-File (Get-Item $offlineFile).FullName "$FtpHost/wwwroot/$offlineFile"
    Start-Sleep -Seconds 5
}

foreach ($fileInfo in $filesToUpload) {
    $relativePath = $fileInfo.RelativePath.Replace("\", "/")
    $remoteUrl = "$FtpHost/wwwroot$relativePath"
    $localPath = $fileInfo.Item.FullName
    
    # Ensure directory exists (hacky check but works usually)
    $parentDir = Split-Path $remoteUrl -Parent
    Create-Directory $parentDir

    Write-Host "Uploading $relativePath ..." -NoNewline
    Upload-File $localPath $remoteUrl
    Write-Host " Done" -ForegroundColor Gray
    
    # Update hash map
    $hashes[$fileInfo.RelativePath] = $fileInfo.Hash
}

if ($needsStop) {
    Write-Host "🟢 Starting Remote Site (Removing app_offline.htm)..." -ForegroundColor Magenta
    try {
        $request = [System.Net.WebRequest]::Create("$FtpHost/wwwroot/app_offline.htm")
        $request.Method = [System.Net.WebRequestMethods+Ftp]::DeleteFile
        $request.Credentials = $webClient.Credentials
        $response = $request.GetResponse()
        $response.Close()
    }
    catch { Write-Host " (Warning: Could not delete app_offline.htm)" -ForegroundColor Yellow }
    Remove-Item "app_offline.htm" -ErrorAction SilentlyContinue
}

# Save new hashes
$hashes | ConvertTo-Json | Set-Content $hashFile

Write-Host "`n🎉🎉🎉 INCREMENTAL DEPLOYMENT SUCCESSFUL! 🎉🎉🎉" -ForegroundColor Magenta
Write-Host "Site URL: http://danstore.runasp.net"
