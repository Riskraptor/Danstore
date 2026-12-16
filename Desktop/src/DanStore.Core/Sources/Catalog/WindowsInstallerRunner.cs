using DanStore.Core.Platform;

namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// Windows: runs a setup program (or an .msi) quietly, and finds installed
/// copies the way Settings > Apps lists them.
/// </summary>
public sealed class WindowsInstallerRunner(IPlatform platform, TimeProvider? clock = null) : IInstallerRunner
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private IReadOnlyList<InstalledApp>? _programs;
    private DateTimeOffset _read;

    public bool CanInstall(string type) => type is "exe" or "msi";

    public async Task<string?> InstallAsync(string file, CatalogInstaller installer, CatalogApp app, CancellationToken ct)
    {
        if (!installer.SilentArgs.All(Process.SafeText.IsPlainForCmd)) return $"The catalogue's instructions for installing {app.Name} look wrong, so DanStore didn't run it.";
        var msi = installer.Type == "msi";
        var program = msi ? "msiexec.exe" : file;
        var arguments = msi
            ? $"/i \"{file}\" /qn /norestart"
            : string.Join(' ', installer.SilentArgs.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
        var code = await platform.RunInstallerAsync(program, arguments, elevate: msi, ct).ConfigureAwait(false);
        _programs = null;
        return code switch
        {
            0 or 3010 or 1641 => null,
            1602 or 1223 => $"Installing {app.Name} was cancelled.",
            1618 => $"Another install is running, so {app.Name} has to wait. Try again when it's done.",
            _ => $"The {app.Name} setup stopped with code {code}, so it may not have installed. Try again, or install it from its website.",
        };
    }

    public async Task<string?> InstalledVersionAsync(CatalogApp app, CancellationToken ct)
    {
        var match = await FindAsync(app, ct).ConfigureAwait(false);
        return match is null ? null : match.Version ?? "";
    }

    public async Task<string?> UninstallAsync(CatalogApp app, CancellationToken ct)
    {
        var installed = await FindAsync(app, ct).ConfigureAwait(false);
        if (installed is null) return $"{app.Name} isn't installed.";
        try
        {
            await platform.UninstallAsync(installed, ct).ConfigureAwait(false);
            _programs = null;
            return null;
        }
        catch (InstallFailedException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// The installed program whose name starts with the catalogue's
    /// (setups add the version: "Dannex Download Manager version 2.4.4").
    /// The list is read at most every 30 seconds: one look serves every app.
    /// </summary>
    private async Task<InstalledApp?> FindAsync(CatalogApp app, CancellationToken ct)
    {
        var name = app.Installers.FirstOrDefault(i => i.Os == "windows")?.Detect?.DisplayName ?? app.Name;
        if (_programs is null || _clock.GetUtcNow() - _read > TimeSpan.FromSeconds(30))
        {
            _programs = await platform.GetInstalledAppsAsync(ct).ConfigureAwait(false);
            _read = _clock.GetUtcNow();
        }
        return _programs.Where(p => p.Kind == InstalledKind.Program && IsNamed(p.Name, name))
            .OrderByDescending(p => p.Version, Comparer<string?>.Create(PackageVersion.Compare))
            .FirstOrDefault();
    }

    /// <summary>"Dannify" matches "Dannify" and "Dannify 5.3.0", not "Dannify Tools".</summary>
    internal static bool IsNamed(string installed, string name)
    {
        if (!installed.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
        var rest = installed[name.Length..].Trim();
        return rest.Length == 0 || char.IsDigit(rest.TrimStart('v', 'V').FirstOrDefault()) || rest.StartsWith("version", StringComparison.OrdinalIgnoreCase) || rest.StartsWith('(');
    }
}
