namespace DanStore.Core.Sources.Managers.Cargo;

/// <summary>What Cargo says when it fails, in plain words (its exit code is 101 for nearly everything).</summary>
public static class CargoErrors
{
    public static string? Describe(string output, string app)
    {
        bool Has(string text) => output.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("could not find `") || Has("no matching package named")) return $"crates.io doesn't have {app}. Check the name and try again.";
        if (Has("failed to select a version") || Has("no matching version")) return $"crates.io doesn't have that version of {app}. Pick another version and try again.";
        if (Has("there is nothing to install")) return $"{app} is a library for programmers, not a program, so there is nothing to install.";
        if (Has("requires rustc") || Has("is not supported by this version of rustc")) return $"{app} needs a newer Rust than this computer has. Update Rust, then try again.";
        if (Has("linker `") || Has("linking with `") || Has("link.exe")) return $"Building {app} needs developer tools this computer doesn't have yet (a C linker). Install them, then try again.";
        if (Has("spurious network error") || Has("failed to download") || Has("Could not resolve host") || Has("network failure") || Has("failed to get")) return $"Cargo couldn't reach the internet to get {app}. Check your connection and try again.";
        if (Has("Access is denied") || Has("os error 5") || Has("Permission denied") || Has("os error 13")) return $"Cargo couldn't change {app}'s files. Close {app} if it's running, then try again.";
        if (Has("did not match any packages") || Has("is not installed")) return $"{app} isn't installed with Cargo.";
        if (Has("could not compile") || Has("failed to compile")) return $"{app} didn't build on this computer. Details has what the compiler said.";
        return null;
    }
}
