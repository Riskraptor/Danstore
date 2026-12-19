<#
.SYNOPSIS
  Runs one line in a terminal window of its own, the way a person types it, and
  returns what the window then shows.

.DESCRIPTION
  "danstore ... | Out-String" isn't what people do, and doesn't prove that they
  see anything: 1.4.0 worked when its output was captured and showed nothing in
  a terminal. So this opens a real console window (hidden), with PATH as a
  terminal opened now gets it, runs the line with nothing captured and reads the
  window's own text. The last line is "[exit <code>]", written once the line is
  done: output after it means the terminal didn't wait.

.EXAMPLE
  ./scripts/in-terminal.ps1 -Line 'danstore install npm:@openai/codex'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Line,
    [ValidateSet('powershell', 'pwsh')] [string]$Shell = 'powershell',
    # Settings for the line only, for example @{ DANSTORE_DATA = 'C:\temp\data' }.
    [hashtable]$Environment = @{},
    # In front of PATH, to try a copy that isn't installed.
    [string]$FirstOnPath,
    [int]$TimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
$work = Join-Path ([IO.Path]::GetTempPath()) "danstore-terminal-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory $work | Out-Null
try {
    $shown = Join-Path $work 'shown.txt'
    $path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
    if ($FirstOnPath) { $path = "$FirstOnPath;$path" }
    function Quote([string]$text) { "'" + $text.Replace("'", "''") + "'" }
    $settings = foreach ($name in $Environment.Keys) { "`$env:$name = $(Quote $Environment[$name])" }

    $script = Join-Path $work 'line.ps1'
    Set-Content $script -Encoding utf8BOM -Value @"
`$env:Path = $(Quote $path)
$($settings -join "`n")
# Wide, so no line is cut in two: how wide a window opens differs between PCs.
`$wide = `$Host.UI.RawUI.BufferSize
`$wide.Width = 300
`$Host.UI.RawUI.BufferSize = `$wide
`$global:LASTEXITCODE = `$null
$Line
Write-Host "[exit `$LASTEXITCODE]"
# What a program that wasn't waited for still writes has time to show.
Start-Sleep -Seconds 2
`$screen = `$Host.UI.RawUI
`$width = `$screen.BufferSize.Width
`$area = New-Object System.Management.Automation.Host.Rectangle 0, 0, (`$width - 1), `$screen.CursorPosition.Y
`$cells = `$screen.GetBufferContents(`$area)
`$rows = for (`$y = 0; `$y -lt `$cells.GetLength(0); `$y++) {
    (-join `$(for (`$x = 0; `$x -lt `$cells.GetLength(1); `$x++) { `$cells[`$y, `$x].Character })).TrimEnd()
}
[IO.File]::WriteAllLines($(Quote $shown), [string[]]`$rows)
"@

    $window = Start-Process $Shell -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$script`"" -WindowStyle Hidden -PassThru
    if (-not $window.WaitForExit($TimeoutSeconds * 1000)) {
        $window.Kill($true)
        throw "Still running after $TimeoutSeconds s: $Line"
    }
    if (-not (Test-Path $shown)) { throw "The terminal closed without finishing: $Line" }
    (Get-Content $shown -Raw).Trim()
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
