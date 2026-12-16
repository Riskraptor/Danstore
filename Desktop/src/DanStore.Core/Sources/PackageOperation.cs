namespace DanStore.Core.Sources;

public enum OperationKind { Install, Update, Uninstall }

/// <summary>For this user only, or for everyone on the computer (needs administrator rights).</summary>
public enum InstallScope { Default, User, Machine }

/// <summary>One thing to do to one package.</summary>
public sealed record PackageOperation(OperationKind Kind, PackageRef Package)
{
    /// <summary>A version other than the newest, for sources that can.</summary>
    public string? Version { get; init; }
    public InstallScope Scope { get; init; } = InstallScope.Default;
    /// <summary>The name to show in messages.</summary>
    public string? Title { get; init; }
    /// <summary>Where downloaded files go, for sources that download them first.</summary>
    public string? DownloadFolder { get; init; }

    public string DisplayName => Title ?? Package.Id;
}

/// <summary>How far along an operation is. Fraction is null while the tool doesn't say.</summary>
public sealed record OperationProgress(string Status, double? Fraction = null);

/// <summary>How an operation ended.</summary>
public sealed record OperationResult
{
    public required bool Succeeded { get; init; }
    /// <summary>Plain words for what happened, shown to the person.</summary>
    public required string Message { get; init; }
    public int? ExitCode { get; init; }
    /// <summary>The tool's own output, for Details and the log.</summary>
    public string? Log { get; init; }
    /// <summary>The change takes effect after a restart.</summary>
    public bool NeedsRestart { get; init; }
    /// <summary>The tool had nothing to do: the update it offered doesn't install on this computer, or it's already the newest.</summary>
    public bool NothingChanged { get; init; }

    public static OperationResult Done(string message, string? log = null) => new() { Succeeded = true, Message = message, Log = log };
    public static OperationResult Failed(string message, int? exitCode = null, string? log = null) => new() { Succeeded = false, Message = message, ExitCode = exitCode, Log = log };
}
