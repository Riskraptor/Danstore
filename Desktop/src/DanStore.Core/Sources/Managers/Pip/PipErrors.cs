namespace DanStore.Core.Sources.Managers.Pip;

/// <summary>
/// What pip says when it fails, in plain words. pip exits with 1 for
/// everything, so its message is what tells the reasons apart.
/// </summary>
public static class PipErrors
{
    public static string? Describe(string output, string app)
    {
        bool Has(string text) => output.Contains(text, StringComparison.OrdinalIgnoreCase);
        // PEP 668: the system's Python belongs to the operating system's package manager. DanStore never
        // forces it open (--break-system-packages), because that can break tools the system itself needs.
        if (Has("externally-managed-environment"))
        {
            return $"This computer's Python is managed by the system, so DanStore won't add {app} to it. Install {app} with your system's package manager, or use a Python of your own (from python.org, or a virtual environment).";
        }
        if (Has("Can not perform a '--user' install")) return $"This Python is in a virtual environment, which can't install just for you. Choose to install {app} for everyone on this PC instead.";
        if (Has("No matching distribution found") || Has("Could not find a version that satisfies")) return $"The Python Package Index doesn't have {app} (or that version of it). Check the name and try again.";
        if (Has("Permission denied") || Has("Access is denied") || Has("WinError 5") || Has("PermissionError")) return $"Python isn't allowed to change its folders, so {app} wasn't changed. Install it just for you, or run DanStore as administrator.";
        if (Has("No space left on device") || Has("Errno 28")) return $"There isn't enough free space for {app}. Free some space and try again.";
        if (Has("Max retries exceeded") || Has("Failed to establish a new connection") || Has("Temporary failure in name resolution") || Has("ReadTimeoutError") || Has("Connection aborted")) return $"pip couldn't reach the internet to get {app}. Check your connection and try again.";
        if (Has("distutils installed project") || Has("RECORD file not found")) return $"{app} wasn't installed by pip, so pip can't remove it. Remove it with whatever installed it.";
        if (Has("Failed building wheel") || Has("subprocess-exited-with-error")) return $"pip couldn't build {app} on this computer. It may need developer tools that aren't installed. Details has what pip said.";
        return null;
    }
}
