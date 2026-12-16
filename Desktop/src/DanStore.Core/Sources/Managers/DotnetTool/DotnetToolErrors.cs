namespace DanStore.Core.Sources.Managers.DotnetTool;

/// <summary>What "dotnet tool" says when it fails, in plain words. The tool runs in English so these can be matched.</summary>
public static class DotnetToolErrors
{
    public static string? Describe(string output, string app)
    {
        bool Has(string text) => output.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("is already installed")) return $"{app} is already installed. Use update to get the newest version.";
        if (Has("is not currently installed") || Has("is not installed")) return $"{app} isn't installed as a .NET tool.";
        if (Has("NU1102") || Has("with version")) return $"nuget.org doesn't have that version of {app}. Pick another version and try again.";
        if (Has("NU1101") || Has("Unable to find package") || Has("could not be found")) return $"nuget.org doesn't have {app}. Check the name and try again.";
        if (Has("NU1301") || Has("Unable to load the service index") || Has("Failed to retrieve information") || Has("No such host is known") || Has("timed out")) return $"The .NET tool couldn't reach the internet to get {app}. Check your connection and try again.";
        if (Has("DotnetToolSettings.xml") || Has("is not a .NET tool") || Has("not a tool")) return $"{app} isn't a .NET tool, so it can't be installed this way.";
        if (Has("requires") && Has("runtime")) return $"{app} needs a version of .NET this computer doesn't have. Install it, then try again.";
        if (Has("being used by another process") || Has("Access to the path") || Has("Access is denied")) return $"{app} is open or in use. Close it and try again.";
        return null;
    }
}
