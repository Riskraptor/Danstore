# 🚀 MASTER DEPLOYMENT SCRIPT (Incremental + Auto-Stop + Auto-Retry)
# Handles: Git Push -> Build -> Stop Site -> Smart FTP Upload -> Start Site
param(
    [string]$PublishSettingsFile = "danstore.runasp.net-WebDeploy.publishSettings",
    [switch]$ForceAll = $false
)

$ErrorActionPreference = "Stop"

# SECURE AUTHENTICATION
if (Test-Path $PublishSettingsFile) {
    Write-Host "🔐 Reading credentials from $PublishSettingsFile..." -ForegroundColor Cyan
    [xml]$xml = Get-Content $PublishSettingsFile
    $profile = $xml.publishData.publishProfile | Where-Object { $_.publishMethod -eq "MSDeploy" }
    
    $FtpHost = "ftp://" + $profile.publishUrl
    $FtpUser = $profile.userName
    $FtpPass = $profile.userPWD
}
else {
    Write-Host "❌ Error: Publish settings file not found ($PublishSettingsFile)" -ForegroundColor Red
    Write-Host "   Please ensure the file is in the root directory." 
    exit 1
}
$hashFile = "deploy_hashes.json"
$hashes = @{}

# ==========================================
# RESILIENCE FUNCTIONS (Auto-Retry Logic)
# ==========================================

function Test-Internet {
    try {
        $ping = New-Object System.Net.NetworkInformation.Ping
        $result = $ping.Send("8.8.8.8", 2000)
        return $result.Status -eq "Success"
    }
    catch {
        return $false
    }
}

function Wait-For-Internet {
    Write-Host "`n⚠️  INTERNET CONNECTION LOST! ⚠️" -ForegroundColor Red
    Write-Host "   Waiting for connection to return..." -NoNewline
    
    while (-not (Test-Internet)) {
        Write-Host "." -NoNewline -ForegroundColor Yellow
        Start-Sleep -Seconds 2
    }
    
    Write-Host "`n✅ CONNECTION RESTORED! Resuming..." -ForegroundColor Green
    Start-Sleep -Seconds 2 # Give it a moment to stabilize
}

function Retry-Command {
    param (
        [ScriptBlock]$Action,
        [string]$Description = "Operation"
    )
    
    $maxRetries = 100 # Effectively infinite for "Wait for Internet"
    $retryCount = 0
    
    while ($true) {
        try {
            & $Action
            break # Success, exit loop
        }
        catch {
            $err = $_.Exception.Message
            Write-Host "`n❌ Error during '$Description': $err" -ForegroundColor Red
            
            # Check connectivity
            if (-not (Test-Internet)) {
                Wait-For-Internet
                Write-Host "🔄 Retrying '$Description'..." -ForegroundColor Cyan
                continue
            }
            
            # If internet is fine but it still failed (e.g. FTP glitch), retry a few times then throw
            $retryCount++
            if ($retryCount -gt 5) {
                throw "Failed after 5 retries. Error: $err"
            }
            
            Write-Host "   (Retrying in 3s... Attempt $retryCount/5)" -ForegroundColor Yellow
            Start-Sleep -Seconds 3
        }
    }
}

# ==========================================
# SETUP
# ==========================================

# Load previous hashes
if (Test-Path $hashFile) {
    try {
        $hashes = Get-Content $hashFile | ConvertFrom-Json -AsHashtable
    }
    catch {
        Write-Host "Warning: Corrupt hash file. Resetting." -ForegroundColor Yellow
        $hashes = @{}
    }
}
if ($ForceAll) { Write-Host "ForceAll detected: Clearing previous file hashes." -ForegroundColor Yellow; $hashes = @{} }

Write-Host "🔥 STARTING DANSTORE SMART DEPLOYMENT 🔥" -ForegroundColor Cyan

# 1. GIT PUSH
Retry-Command {
    Write-Host "`n📦 1. Pushing Code to GitHub..." -ForegroundColor Yellow
    git add .
    $commitMsg = Read-Host "Enter commit message (default: 'Smart Update')"
    if ([string]::IsNullOrWhiteSpace($commitMsg)) { $commitMsg = "Smart Update" }
    git commit -m "$commitMsg"
    git push
    Write-Host "✅ Code pushed to GitHub!" -ForegroundColor Green
} -Description "Git Push"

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
    Retry-Command {
        $uri = New-Object System.Uri($RemotePath)
        $webClient.UploadFile($uri, "STOR", $LocalPath)
    } -Description "Uploading $(Split-Path $LocalPath -Leaf)"
}

function Create-Directory ($RemotePath) {
    Retry-Command {
        try {
            $uri = New-Object System.Uri($RemotePath)
            $request = [System.Net.WebRequest]::Create($uri)
            $request.Method = [System.Net.WebRequestMethods+Ftp]::MakeDirectory
            $request.Credentials = $webClient.Credentials
            $response = $request.GetResponse()
            $response.Close()
        }
        catch { 
            # Ignore "Directory already exists" error (550)
            if ($_.Exception.Message -notmatch "550") { throw $_ }
        }
    } -Description "Create Directory"
}

function Get-FileHashString ($FilePath) {
    return (Get-FileHash $FilePath -Algorithm MD5).Hash
}

# START DEPLOYMENT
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
    Write-Host "✅ No local code changes detected." -ForegroundColor Green
    Write-Host "`n⚠️  Did you delete files on the server or want to repair?" -ForegroundColor Yellow
    $choice = Read-Host "   Type 'F' to Force Full Upload, or anything else to Exit"
    
    if ($choice -eq 'F' -or $choice -eq 'f') {
        Write-Host "🔄 Forcing Full Upload..." -ForegroundColor Magenta
        $hashes = @{}
        $filesToUpload = $files | Where-Object { -not $_.PSIsContainer -and -not ($_.Name.EndsWith(".gz") -or $_.Name.EndsWith(".br")) } | ForEach-Object {
            @{
                Item         = $_;
                RelativePath = $_.FullName.Substring((Get-Item $publishDir).FullName.Length);
                Hash         = Get-FileHashString $_.FullName
            }
        }
    }
    else {
        exit
    }
}

Write-Host "Changes detected: $($filesToUpload.Count) files to upload." -ForegroundColor Cyan

# Check if we need to stop the site (if any .dll or .exe changed)
$needsStop = $filesToUpload | Where-Object { $_.RelativePath -match "\.(dll|exe|json|config)$" }

if ($needsStop) {
    Write-Host "🛑 Stopping Remote Site (Uploading app_offline.htm)..." -ForegroundColor Magenta
    $offlineFile = "app_offline.htm"
    # Ensure template exists, else fallback
    if (Test-Path ".\app_offline_template.htm") {
        Copy-Item ".\app_offline_template.htm" $offlineFile -Force
    }
    else {
        Set-Content $offlineFile "<html><body>Site is updating...</body></html>"
    }
    
    Upload-File (Get-Item $offlineFile).FullName "$FtpHost/wwwroot/$offlineFile"
    Start-Sleep -Seconds 5
}

foreach ($fileInfo in $filesToUpload) {
    $relativePath = $fileInfo.RelativePath.Replace("\", "/")
    $remoteUrl = "$FtpHost/wwwroot$relativePath"
    $localPath = $fileInfo.Item.FullName
    
    # Ensure directory exists
    $lastSlashIndex = $remoteUrl.LastIndexOf('/')
    if ($lastSlashIndex -gt 0) {
        $parentDir = $remoteUrl.Substring(0, $lastSlashIndex)
        Create-Directory $parentDir
    }

    Write-Host "Uploading $relativePath ..." -NoNewline
    Upload-File $localPath $remoteUrl
    Write-Host " Done" -ForegroundColor Gray
    
    # Update hash map immediately so if it fails later we don't re-upload this one
    $hashes[$fileInfo.RelativePath] = $fileInfo.Hash
    $hashes | ConvertTo-Json | Set-Content $hashFile
}

if ($needsStop) {
    Write-Host "🟢 Starting Remote Site (Removing app_offline.htm)..." -ForegroundColor Magenta
    Retry-Command {
        try {
            $request = [System.Net.WebRequest]::Create("$FtpHost/wwwroot/app_offline.htm")
            $request.Method = [System.Net.WebRequestMethods+Ftp]::DeleteFile
            $request.Credentials = $webClient.Credentials
            $response = $request.GetResponse()
            $response.Close()
        }
        catch { Write-Host " (Warning: Could not delete app_offline.htm)" -ForegroundColor Yellow }
    } -Description "Remove app_offline.htm"
    
    Remove-Item "app_offline.htm" -ErrorAction SilentlyContinue
}

Write-Host "`n🎉🎉🎉 INCREMENTAL DEPLOYMENT SUCCESSFUL! 🎉🎉🎉" -ForegroundColor Magenta
Write-Host "Site URL: http://danstore.runasp.net"
