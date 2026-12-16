using System.Text.RegularExpressions;

namespace DanStore.Core.Sources.Managers.Npm;

/// <summary>
/// npm always exits with 1 and says why in its output ("npm error code EACCES"),
/// so failures are told apart by that code, in plain words.
/// </summary>
public static partial class NpmErrors
{
    [GeneratedRegex(@"npm (?:error|ERR!) code (?<code>[A-Za-z0-9_]+)")]
    private static partial Regex CodePattern();

    /// <summary>The "code" npm printed ("E404", "EACCES"), or null.</summary>
    public static string? Code(string output) => CodePattern().Match(output) is { Success: true } m ? m.Groups["code"].Value : null;

    public static string? Describe(string output, string app) => Code(output) switch
    {
        "EACCES" or "EPERM" => $"npm isn't allowed to change its global folder, so {app} wasn't changed. Run DanStore as administrator, or set npm up to use a folder you own, then try again.",
        "E404" => $"npm doesn't have {app}. Check the name and try again.",
        "ETARGET" or "notarget" => $"npm doesn't have that version of {app}. Pick another version and try again.",
        "ENOTFOUND" or "EAI_AGAIN" or "ECONNREFUSED" or "ECONNRESET" or "ETIMEDOUT" or "FETCH_ERROR" => $"npm couldn't reach the internet to get {app}. Check your connection and try again.",
        "ENOSPC" => $"There isn't enough free space for {app}. Free some space and try again.",
        "EBUSY" => $"{app} is in use. Close anything using it and try again.",
        "EEXIST" => $"{app} has files left over from another copy. Remove that copy and try again.",
        "EINTEGRITY" => $"The {app} download was damaged on the way. Try again.",
        _ => null,
    };
}
