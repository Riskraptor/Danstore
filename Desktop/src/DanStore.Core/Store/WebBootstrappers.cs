using System.Text.Json;

namespace DanStore.Core.Store;

/// <summary>
/// Store listings whose installer is a small "bootstrapper" rather than the
/// app. Visual Studio Code's (github.com/microsoft/vscode-winsta11er) shows no
/// window: it asks code.visualstudio.com for the newest setup, downloads it
/// out of sight, and gives up at the first slow answer, with no retries (a
/// 30 s limit on the question, 15 s on a secure connection, 5 s on a stalled
/// download). It then exits with code 2, which the listing calls "cancelled
/// by the user". DanStore asks the same question itself and downloads the
/// setup it names with its own downloader (retries, resume, progress, the
/// SHA-256 the answer gives), then runs it the way the bootstrapper would.
/// </summary>
public static class WebBootstrappers
{
    /// <summary>How the bootstrapper runs Visual Studio Code's setup, with Inno Setup's "no message boxes, no restart".</summary>
    internal const string VsCodeArguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=!runcode";

    /// <summary>Where to ask for the real installer behind a known bootstrapper; null for any other installer.</summary>
    public static string? LookupUrl(Win32Installer installer)
    {
        if (!Uri.TryCreate(installer.Url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith("/microsoft/vscode-winsta11er/", StringComparison.OrdinalIgnoreCase))
            return null;
        // The bootstrapper asks for the per-user setup of its own architecture.
        var setup = installer.Architecture.ToLowerInvariant() switch
        {
            "x64" => "win32-x64-user",
            "arm64" => "win32-arm64-user",
            "x86" => "win32-user",
            _ => null,
        };
        // vscode-winsta11er-insiders-x64.exe installs Visual Studio Code - Insiders.
        var quality = Path.GetFileName(uri.AbsolutePath).Contains("insiders", StringComparison.OrdinalIgnoreCase) ? "insider" : "stable";
        return setup is null ? null : $"https://update.code.visualstudio.com/api/update/{setup}/{quality}/latest";
    }

    /// <summary>
    /// The version the real installer sets up ("productVersion" in the answer
    /// to <see cref="LookupUrl"/>): the Store's listing often names an older
    /// one. Null when the answer doesn't give one that reads as a version.
    /// </summary>
    public static string? ProductVersion(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer)) return null;
        try
        {
            using var doc = JsonDocument.Parse(answer);
            return doc.RootElement.Str("productVersion") is { } text && Version.TryParse(text, out _) ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The installer to run in place of the bootstrapper, from the answer to
    /// <see cref="LookupUrl"/>: {"url": ".../VSCodeUserSetup-x64-1.150.0.exe",
    /// "productVersion": "1.150.0", "sha256hash": "..."}. Null when the answer
    /// isn't one DanStore can check (no HTTPS link, or no SHA-256).
    /// </summary>
    public static Win32InstallChoice? RealInstaller(Win32InstallChoice bootstrapper, string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer)) return null;
        string? url, sha256;
        try
        {
            using var doc = JsonDocument.Parse(answer);
            url = doc.RootElement.Str("url");
            sha256 = doc.RootElement.Str("sha256hash");
        }
        catch (JsonException)
        {
            return null;
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || sha256 is not { Length: 64 } || !sha256.All(Uri.IsHexDigit))
            return null;

        var fileName = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
        if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) fileName = "VSCodeUserSetup.exe";
        foreach (var c in Path.GetInvalidFileNameChars()) fileName = fileName.Replace(c, '_');

        var installer = bootstrapper.Installer with
        {
            Url = uri.AbsoluteUri,
            InstallerType = "inno",
            Sha256 = sha256.ToLowerInvariant(),
            SilentSwitch = VsCodeArguments,
            SilentWithProgressSwitch = null,
            CustomSwitch = null,
            // The bootstrapper's exit codes ("2 = cancelled by the user") aren't
            // the setup's: its failures are read as Inno Setup's own.
            SuccessCodes = [],
            ReturnCodes = new Dictionary<int, string>(),
        };
        return bootstrapper with
        {
            Installer = installer,
            FileName = fileName,
            SilentArguments = VsCodeArguments,
            IsMsi = false,
        };
    }
}
