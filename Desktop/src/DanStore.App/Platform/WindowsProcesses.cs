#if WINDOWS
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DanStore.App.Platform;

/// <summary>The programs running now, by full path, as far as this user may see them.</summary>
internal static partial class WindowsProcesses
{
    private const uint QueryLimitedInformation = 0x1000;

    public static IReadOnlyList<string> RunningPrograms()
    {
        var paths = new List<string>();
        var buffer = new char[1024];
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                // The least access there is: enough for the path of any process of this user's.
                var handle = OpenProcess(QueryLimitedInformation, false, (uint)process.Id);
                if (handle == 0) continue;
                try
                {
                    var size = (uint)buffer.Length;
                    if (QueryFullProcessImageNameW(handle, 0, buffer, ref size)) paths.Add(new string(buffer, 0, (int)size));
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
        }
        return paths;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] path, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
#endif
