using System.Runtime.InteropServices;

namespace DanStore.Core.Sources;

/// <summary>The operating systems DanStore runs on.</summary>
public enum OsKind { Windows, Linux, MacOS }

/// <summary>The operating system and processor this copy of DanStore runs on.</summary>
public static class HostOs
{
    public static OsKind Current { get; } =
        OperatingSystem.IsWindows() ? OsKind.Windows :
        OperatingSystem.IsMacOS() ? OsKind.MacOS : OsKind.Linux;

    /// <summary>"x64", "arm64" or "x86": the processor, as catalogues and installers name it.</summary>
    public static string Architecture { get; } = RuntimeInformation.OSArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        System.Runtime.InteropServices.Architecture.Arm => "arm",
        _ => "x64",
    };

    /// <summary>How people name it, for messages: "Windows", "Linux", "macOS".</summary>
    public static string Name(OsKind os) => os switch
    {
        OsKind.Windows => "Windows",
        OsKind.MacOS => "macOS",
        _ => "Linux",
    };
}
