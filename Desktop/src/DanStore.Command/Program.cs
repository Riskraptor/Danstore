using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DanStore.Core.Platform;

namespace DanStore.Command;

/// <summary>
/// The danstore command (see DanStore.Command.csproj). Everything typed after
/// its name goes to DanStore.exe exactly as typed, so a Store link with "&amp;" in
/// it or a quoted name arrives whole.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class Program
{
    private static int Main(string[] args)
    {
        var app = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "DanStore.exe"));
        if (!File.Exists(app))
        {
            Console.Error.WriteLine($"error: {app} is missing. Install DanStore again from https://danstore.kavangi.co.ke/windows");
            return 1;
        }

        var wait = CommandWords.RunWithoutWindow(args);
        var commandLine = $"\"{app}\" {CommandWords.AfterProgramName(new string(GetCommandLineW()))}";

        var startup = new StartupInfo { Size = (uint)sizeof(StartupInfo) };
        if (wait)
        {
            // Tells DanStore the terminal is waiting (Platform/Terminal.cs), not back at its prompt.
            Environment.SetEnvironmentVariable("DANSTORE_COMMAND", "1");
            // Ctrl+C goes to DanStore too, which stops; this one then passes on its result.
            SetConsoleCtrlHandler(&KeepWaiting, true);
            // Output sent elsewhere ("danstore search vlc > list.txt", or into another
            // command) goes there from DanStore too. What goes to this terminal isn't
            // handed on: a windowed program can't use that until it connects to the
            // terminal, which DanStore does itself (Terminal.Connect).
            startup.Input = IfRedirected(StandardInput);
            startup.Output = IfRedirected(StandardOutput);
            startup.Error = IfRedirected(StandardError);
            if ((startup.Input | startup.Output | startup.Error) != 0) startup.Flags = UseStandardHandles;
        }

        ProcessInformation started;
        bool ok;
        // CreateProcess may write to the text it's given, so it gets its own copy.
        fixed (char* text = (commandLine + '\0').ToCharArray())
        fixed (char* program = app)
            ok = CreateProcessW(program, text, 0, 0, wait, 0, 0, null, &startup, &started);
        if (!ok)
        {
            Console.Error.WriteLine($"error: DanStore didn't start: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
            return 1;
        }
        CloseHandle(started.Thread);
        // Its window opens on its own; only commands are waited for.
        uint result = 0;
        if (wait)
        {
            WaitForSingleObject(started.Process, uint.MaxValue);
            GetExitCodeProcess(started.Process, &result);
        }
        CloseHandle(started.Process);
        return (int)result;
    }

    private static nint IfRedirected(int which)
    {
        var handle = GetStdHandle(which);
        uint mode;
        if (handle is 0 or -1 || GetConsoleMode(handle, &mode)) return 0;
        SetHandleInformation(handle, Inherit, Inherit);
        return handle;
    }

    [UnmanagedCallersOnly]
    private static int KeepWaiting(uint signal) => signal is ControlC or ControlBreak ? 1 : 0;

    private const int StandardInput = -10, StandardOutput = -11, StandardError = -12;
    private const uint UseStandardHandles = 0x100, Inherit = 1, ControlC = 0, ControlBreak = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public uint Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public ushort Show, Reserved2Size;
        public nint Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [LibraryImport("kernel32.dll")]
    private static partial char* GetCommandLineW();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(char* program, char* commandLine, nint processSecurity, nint threadSecurity,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment, char* folder, StartupInfo* startup, ProcessInformation* process);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, uint* mode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleCtrlHandler(delegate* unmanaged<uint, int> handler, [MarshalAs(UnmanagedType.Bool)] bool add);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(nint process, uint* code);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
