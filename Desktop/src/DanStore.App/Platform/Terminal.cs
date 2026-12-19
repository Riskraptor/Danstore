#if WINDOWS
using System.Runtime.InteropServices;
#endif
using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>DanStore in a terminal: what to type there to run this copy, and writing to it.</summary>
internal static partial class Terminal
{
    /// <summary>
    /// Set by the danstore command (src/DanStore.Command), which the terminal
    /// waits for. Without it, the terminal has already shown its next prompt.
    /// </summary>
    private const string WaitedFor = "DANSTORE_COMMAND";

    /// <summary>"danstore" where that's a command, otherwise the program's full path (see <see cref="TerminalCommand"/>).</summary>
    public static string Program()
    {
#if WINDOWS || LINUX || MACOS
        return TerminalCommand.Program(BuildTarget.Os, Environment.GetEnvironmentVariable("APPIMAGE"), Environment.ProcessPath, File.Exists, PathOfNewTerminals());
#else
        // The simulated app (previews, tests) runs inside another program.
        return TerminalCommand.Name;
#endif
    }

#if WINDOWS
    /// <summary>
    /// PATH as a terminal opened now gets it. This process can hold an older
    /// copy: setup starts DanStore again right after changing PATH.
    /// </summary>
    private static string PathOfNewTerminals() =>
        Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) + ";" + Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);

    /// <summary>
    /// DanStore is a windowed app, so Windows starts it with no output at all,
    /// or only with what was sent elsewhere (a file, another command). This
    /// connects it to the terminal it was started from and points the rest there.
    /// </summary>
    public static void Connect()
    {
        // Looked at before connecting, which can replace them. Not with
        // Console.IsOutputRedirected: it takes "no output" for "sent elsewhere".
        var output = GetStdHandle(StandardOutput);
        var error = GetStdHandle(StandardError);
        var (outputElsewhere, errorElsewhere) = (IsFileOrPipe(output), IsFileOrPipe(error));
        // Nothing to connect to: started by a service, the scheduler, a script without a console.
        if (!AttachConsole(ParentProcess)) return;
        // "> NUL" looks like a terminal until there is one to compare it with.
        outputElsewhere |= IsDevice(output);
        errorElsewhere |= IsDevice(error);
        Point(StandardOutput, output, outputElsewhere);
        Point(StandardError, error, errorElsewhere);
        // Every letter as it is ("…", app names in any language), whatever the terminal's code
        // page, which stays as it was. Only when all of it goes there: a file gets what it always did.
        if (!outputElsewhere && !errorElsewhere) Console.OutputEncoding = System.Text.Encoding.Unicode;
        var waitedFor = Environment.GetEnvironmentVariable(WaitedFor) is not null;
        Environment.SetEnvironmentVariable(WaitedFor, null);
        if (!waitedFor && !outputElsewhere) Console.WriteLine();
    }

    private static void Point(int which, nint original, bool elsewhere)
    {
        if (elsewhere)
        {
            SetStdHandle(which, original);
            return;
        }
        if (GetConsoleMode(GetStdHandle(which), out _)) return;
        var terminal = CreateFileW("CONOUT$", ReadAndWrite, ShareReadAndWrite, 0, OpenExisting, 0, 0);
        if (terminal is not (0 or -1)) SetStdHandle(which, terminal);
    }

    private static bool IsFileOrPipe(nint handle) => handle is not (0 or -1) && GetFileType(handle) is FileDisk or FilePipe;

    private static bool IsDevice(nint handle) => handle is not (0 or -1) && GetFileType(handle) == FileDevice && !GetConsoleMode(handle, out _);

    private const int ParentProcess = -1, StandardOutput = -11, StandardError = -12;
    private const uint FileDisk = 1, FileDevice = 2, FilePipe = 3, ReadAndWrite = 0xC0000000, ShareReadAndWrite = 3, OpenExisting = 3;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int which, nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetFileType(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);
#else
    /// <summary>Only Windows adds the command to PATH; elsewhere a package does, or nothing.</summary>
    private static string? PathOfNewTerminals() => null;

    /// <summary>A program on Linux or macOS is connected to its terminal from the start.</summary>
    public static void Connect() { }
#endif
}
