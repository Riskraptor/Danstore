namespace DanStore.Core.Jobs;

/// <summary>The install queue as saved to jobs.json, so it survives closing DanStore.</summary>
public sealed class SavedQueue
{
    public List<SavedJob> Jobs { get; set; } = [];
}

public sealed class SavedJob
{
    public required JobRequest Request { get; init; }
    public JobState State { get; init; }
    public DateTime QueuedAt { get; init; }
    public string? Version { get; init; }
    public string? StatusText { get; init; }
    public string? Error { get; init; }
    public DateTime? FinishedAt { get; init; }
    public long Received { get; init; }
    public long Total { get; init; }
    public string? OutputFolder { get; init; }
    public string? InstalledFamilyName { get; init; }
    /// <summary>A classic installer (run as its own process), not an MSIX package.</summary>
    public bool Win32 { get; init; }
}
