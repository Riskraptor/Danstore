using DanStore.Core.Downloads;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.Core;

/// <summary>
/// What a person is told when something fails. DanStore's own exceptions are
/// written for people; any other message (a system's "Access to the path is
/// denied", a library's "Sequence contains no elements") is for the log only,
/// and plain words stand in for it.
/// </summary>
public static class FailureText
{
    /// <summary>For a failure DanStore didn't expect, when there's nothing better to say.</summary>
    public const string Unexpected = "Something unexpected went wrong. Try again in a moment.";

    /// <summary>Where the full error is, for a failure that may need looking into.</summary>
    public const string SeeLog = "Details are in the log (Settings › This PC › Open log).";

    /// <summary>The message of one of DanStore's own exceptions; <paramref name="otherwise"/> for any other.</summary>
    public static string For(Exception ex, string otherwise = Unexpected) => IsDanStores(ex) ? ex.Message : otherwise;

    /// <summary>An exception whose message DanStore wrote for people.</summary>
    public static bool IsDanStores(Exception ex) => ex is StoreServiceException or InstallFailedException or DownloadFailedException;
}
