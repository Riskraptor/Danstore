# Opens DanStore on a screen of each given size and says where its window ended up:
# whether all of it, and above all its top 48 pixels (Back, the search box, the
# window's own buttons), is on the screen, as it opens and again maximised.
#
# It changes the screen's size, so it is for a throwaway PC (GitHub's Windows
# runners), never somebody's own: it refuses to run anywhere else unless told so.
#
#   pwsh window-on-screen.ps1 -Exe <DanStore.exe> -Shots <folder> [-Sizes 1366x768,1280x720] [-Check]
#
# -Check fails the run if any of the window is off the screen.
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Shots,
    [string[]]$Sizes = @('1366x768', '1280x720', '1024x768'),
    [string]$Name = 'window',
    [switch]$Check,
    [switch]$ThisPcIsMineToChange
)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS -and -not $ThisPcIsMineToChange) { throw 'This changes the screen size: only for a throwaway PC.' }
New-Item -ItemType Directory -Force $Shots | Out-Null

Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class Win
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsW(ref DEVMODE dm, int flags);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfoW(uint action, uint p, ref RECT r, uint f);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    delegate bool Callback(IntPtr h, IntPtr l);

    public static IntPtr Find(int pid)
    {
        var found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            uint owner; GetWindowThreadProcessId(h, out owner);
            var title = new StringBuilder(64); GetWindowTextW(h, title, 64);
            if (owner == (uint)pid && IsWindowVisible(h) && title.ToString() == "DanStore") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static RECT WorkArea() { var r = new RECT(); SystemParametersInfoW(0x30, 0, ref r, 0); return r; }

    /// <summary>The part of the window DanStore draws in, on the screen.</summary>
    public static RECT Client(IntPtr h)
    {
        RECT r; GetClientRect(h, out r);
        var p = new POINT(); ClientToScreen(h, ref p);
        return new RECT { Left = p.X, Top = p.Y, Right = p.X + r.Right, Bottom = p.Y + r.Bottom };
    }

    /// <summary>The screen at this size, if it can: 0 when it worked.</summary>
    public static int Resize(int width, int height)
    {
        var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        EnumDisplaySettingsW(null, -1, ref dm);
        dm.dmPelsWidth = width; dm.dmPelsHeight = height; dm.dmFields = 0x80000 | 0x100000;
        return ChangeDisplaySettingsW(ref dm, 0);
    }
}
'@
[void][Win]::SetProcessDpiAwarenessContext([IntPtr]::new(-4))

function Save-Screen([string]$file) {
    $bounds = [System.Drawing.Rectangle]::new(0, 0, $script:width, $script:height)
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen(0, 0, 0, 0, $bounds.Size); $bitmap.Save($file) }
    catch { Write-Host "  (no picture: $($_.Exception.Message))" }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}

$problems = @()
function Test-Place([IntPtr]$window, [string]$how) {
    $area = [Win]::WorkArea()
    $client = [Win]::Client($window)
    # The work area, not the screen: under the taskbar is as hidden as off the edge.
    $cut = [ordered]@{
        top = $area.Top - $client.Top; left = $area.Left - $client.Left
        right = $client.Right - $area.Right; bottom = $client.Bottom - $area.Bottom
    }
    $hidden = ($cut.GetEnumerator() | Where-Object Value -gt 0 | ForEach-Object { "$($_.Value) px off the $($_.Key)" }) -join ', '
    $line = "$($script:width)x$($script:height), $how`: work area $($area.Right - $area.Left)x$($area.Bottom - $area.Top) at $($area.Left),$($area.Top); " +
        "window $($client.Right - $client.Left)x$($client.Bottom - $client.Top) at $($client.Left),$($client.Top); " + ($hidden ? "HIDDEN: $hidden" : 'all of it on the screen')
    Write-Host $line
    if ($hidden) { $script:problems += $line }
    Save-Screen (Join-Path $Shots "$Name-$($script:width)x$($script:height)-$($how -replace '\W', '-').png")
}

foreach ($size in $Sizes) {
    $width, $height = $size -split 'x' | ForEach-Object { [int]$_ }
    $result = [Win]::Resize($width, $height)
    if ($result -ne 0) { Write-Host "::warning::This PC's screen can't be $size (answer $result)"; continue }
    Start-Sleep -Seconds 2
    $process = Start-Process $Exe -PassThru
    try {
        $window = [IntPtr]::Zero
        for ($i = 0; $i -lt 60 -and $window -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 500; $window = [Win]::Find($process.Id) }
        if ($window -eq [IntPtr]::Zero) { throw "DanStore's window didn't open at $size" }
        Start-Sleep -Seconds 4
        Test-Place $window 'as it opens'
        [void][Win]::ShowWindow($window, 3)
        Start-Sleep -Seconds 2
        Test-Place $window 'maximised'
        [void][Win]::ShowWindow($window, 9)
        Start-Sleep -Seconds 2
        Test-Place $window 'restored'
    }
    finally {
        if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit(10000) | Out-Null }
    }
}
if ($Check -and $problems) { throw "Part of DanStore's window is off the screen:`n$($problems -join "`n")" }
