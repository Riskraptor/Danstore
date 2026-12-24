# Opens DanStore on a screen of each given size and says where its window ended up:
# whether all of it is on the screen as it opens and after being maximised, and
# whether the search box and the buttons down the side always are.
#
# It changes the screen's size, so it is for a throwaway PC (GitHub's Windows
# runners), never somebody's own: it refuses to run anywhere else unless told so.
#
#   pwsh window-on-screen.ps1 -Exe <DanStore.exe> -Shots <folder> [-Sizes 1366x768,1920x1080@150] [-Check]
#
# @150 is Windows' "Scale" for text and apps: 150%.
#
# -Check fails the run if any of the window is off the screen.
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Shots,
    [string[]]$Sizes = @('1366x768', '1920x1080@150', '1366x768@125', '1024x768'),
    [string]$Name = 'window',
    [switch]$Check,
    [switch]$ThisPcIsMineToChange
)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS -and -not $ThisPcIsMineToChange) { throw 'This changes the screen size: only for a throwaway PC.' }
New-Item -ItemType Directory -Force $Shots | Out-Null

Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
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
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] packet);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] packet);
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

    static readonly int[] Scales = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

    /// <summary>The main screen's scale, as Windows Settings > Display sets it (-3 and -4 are what it uses itself): 0 when it worked.</summary>
    public static int Rescale(int percent)
    {
        uint paths, modes;
        var answer = GetDisplayConfigBufferSizes(2, out paths, out modes);
        if (answer != 0) return answer;
        var path = new byte[paths * 72]; var mode = new byte[modes * 64];
        answer = QueryDisplayConfig(2, ref paths, path, ref modes, mode, IntPtr.Zero);
        if (answer != 0) return answer;
        var get = new byte[32];
        BitConverter.GetBytes(-3).CopyTo(get, 0); BitConverter.GetBytes(32).CopyTo(get, 4); Array.Copy(path, 0, get, 8, 12);
        answer = DisplayConfigGetDeviceInfo(get);
        if (answer != 0) return answer;
        // Steps are counted from the scale Windows recommends, which is -(the lowest step) into the list.
        var lowest = BitConverter.ToInt32(get, 20); var highest = BitConverter.ToInt32(get, 28);
        var step = Array.IndexOf(Scales, percent) + lowest;
        if (step > highest) return -1;
        var set = new byte[24];
        BitConverter.GetBytes(-4).CopyTo(set, 0); BitConverter.GetBytes(24).CopyTo(set, 4); Array.Copy(path, 0, set, 8, 12);
        BitConverter.GetBytes(step).CopyTo(set, 20);
        return DisplayConfigSetDeviceInfo(set);
    }

    public static RECT WorkArea() { var r = new RECT(); SystemParametersInfoW(0x30, 0, ref r, 0); return r; }

    /// <summary>The part of the window DanStore draws in, on the screen.</summary>
    public static RECT Client(IntPtr h)
    {
        RECT r; GetClientRect(h, out r);
        var p = new POINT(); ClientToScreen(h, ref p);
        return new RECT { Left = p.X, Top = p.Y, Right = p.X + r.Right, Bottom = p.Y + r.Bottom };
    }

    public static string ScreenSize()
    {
        var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
        EnumDisplaySettingsW(null, -1, ref dm);
        return dm.dmPelsWidth + "x" + dm.dmPelsHeight;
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
# Real pixels everywhere, whatever the scale.
[void][Win]::SetProcessDpiAwarenessContext([IntPtr]::new(-4))
[void][Win]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))

function Save-Screen([string]$file) {
    $bounds = [System.Drawing.Rectangle]::new(0, 0, $script:width, $script:height)
    $bitmap = [System.Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen(0, 0, 0, 0, $bounds.Size); $bitmap.Save($file) }
    catch { Write-Host "  (no picture: $($_.Exception.Message))" }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}

# Where the search box and the side buttons are, by name. Now and then Windows refuses to list a window's
# controls ("Unexpected HRESULT…"; it stopped 1.4.2's release twice, why isn't known), so it's asked again
# until all of them answer. What still can't be read after the last try fails the check, never passes it.
function Get-Controls([IntPtr]$window) {
    $boxes = @{}
    for ($try = 1; $try -le 5; $try++) {
        $boxes = @{}
        try {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($window)
            foreach ($control in $root.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) {
                $is = $control.Current
                $kind = $is.ControlType.ProgrammaticName -replace '^ControlType\.'
                $what = if ($is.AutomationId -eq 'SearchBox') { 'the search box' } elseif ($kind -eq 'Button' -and $is.Name -match '^(Home|Apps|Games|Library|Updates|Downloads|Settings)\b') { $Matches[1] } else { continue }
                if (-not $is.BoundingRectangle.IsEmpty) { $boxes[$what] = $is.BoundingRectangle }
            }
            if ($boxes.Count -ge 8) { break }
            Write-Host "  (try $try`: only $($boxes.Count) controls answered)"
        }
        catch {
            $why = $_.Exception.GetBaseException()
            Write-Host "  (try $try`: Windows couldn't read the window: $('0x{0:X8}' -f $why.HResult) $($why.GetType().Name): $($why.Message))"
        }
        Start-Sleep -Seconds 1
    }
    return $boxes
}

$problems = @()
$tested = 0
function Test-Place([IntPtr]$window, [string]$how) {
    $area = [Win]::WorkArea()
    $client = [Win]::Client($window)
    # The work area, not the screen: under the taskbar is as hidden as off the edge.
    $cut = [ordered]@{
        top = $area.Top - $client.Top; left = $area.Left - $client.Left
        right = $client.Right - $area.Right; bottom = $client.Bottom - $area.Bottom
    }
    # Windows hangs the edges of every maximised window off the screen: there, only what's in it counts.
    if ($how -eq 'maximised') { $cut.Clear() }
    $boxes = Get-Controls $window
    $found = $boxes.Count
    foreach ($what in $boxes.Keys) {
        $box = $boxes[$what]
        $out = [Math]::Max([Math]::Max($area.Top - $box.Top, $area.Left - $box.Left), [Math]::Max($box.Right - $area.Right, $box.Bottom - $area.Bottom))
        if ($out -gt 0.5) { $cut["edge ($what)"] = [Math]::Round($out) }
    }
    $hidden = ($cut.GetEnumerator() | Where-Object Value -gt 0 | ForEach-Object { "$($_.Value) px off the $($_.Key)" }) -join ', '
    if ($found -lt 8) { $hidden = "$hidden (only $found of the search box and 7 side buttons found)".Trim() }
    $line = "$script:size, $how`: work area $($area.Right - $area.Left)x$($area.Bottom - $area.Top) at $($area.Left),$($area.Top); " +
        "window $($client.Right - $client.Left)x$($client.Bottom - $client.Top) at $($client.Left),$($client.Top); " + ($hidden ? "HIDDEN: $hidden" : 'all of it on the screen')
    Write-Host "$line ($found controls looked at)"
    if ($hidden) { $script:problems += $line }
    Save-Screen (Join-Path $Shots "$Name-$($script:size -replace '@', '-at-')-$($how -replace '\W', '-').png")
}

$before = [Win]::ScreenSize()
foreach ($size in $Sizes) {
    $width, $height, $scale = $size -split '[x@]' | ForEach-Object { [int]$_ }
    $result = [Win]::Resize($width, $height)
    if ($result -eq 0) { Start-Sleep -Seconds 1; $result = [Win]::Rescale($scale ? $scale : 100) }
    if ($result -ne 0) { Write-Host "::warning::This PC's screen can't be $size (answer $result)"; continue }
    $tested++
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
$w, $h = $before -split 'x' | ForEach-Object { [int]$_ }
[void][Win]::Resize($w, $h); [void][Win]::Rescale(100)
if ($Check -and -not $tested) { throw "This PC's screen can't be any of: $($Sizes -join ', ')" }
if ($Check -and $problems) { Write-Host "::error::Part of DanStore's window is off the screen ($($problems.Count) times, above)"; exit 1 }
