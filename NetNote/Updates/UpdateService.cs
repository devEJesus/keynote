using System.Diagnostics;
using Velopack;
using Velopack.Sources;

namespace NetNote.Updates;

/// <summary>Finding and installing new versions; ViewModels use this instead of Velopack directly.</summary>
public interface IUpdateService
{
    /// <summary>The running version ("0.2.0"), or null when not installed (e.g. run from Visual Studio).</summary>
    string? CurrentVersion { get; }

    /// <summary>Looks for a newer version and downloads it. Returns its version, or null if there's none.</summary>
    Task<string?> DownloadNewerVersionAsync();

    /// <summary>Installs the downloaded version and restarts the app.</summary>
    void InstallAndRestart();

    /// <summary>Installs the downloaded version once the app has closed (it's used from the next start).</summary>
    void InstallOnExit();
}

/// <summary>
/// Updates from GitHub Releases with Velopack: the release build uploads each version there (see the
/// GitHub workflow), and an installed app checks for newer ones.
/// </summary>
public sealed class VelopackUpdateService : IUpdateService
{
    private const string ReleasesUrl = "https://github.com/devEJesus/keynote";

    private readonly UpdateManager _manager = new(new GithubSource(ReleasesUrl, accessToken: null, prerelease: false));
    private UpdateInfo? _downloaded;

    public string? CurrentVersion => _manager.IsInstalled ? _manager.CurrentVersion?.ToString() : null;

    public async Task<string?> DownloadNewerVersionAsync()
    {
        // Run from a build folder (not installed): there's nothing to update
        if (!_manager.IsInstalled)
            return null;

        try
        {
            if (await _manager.CheckForUpdatesAsync() is not { } update)
                return null;

            await _manager.DownloadUpdatesAsync(update);
            _downloaded = update;
            return update.TargetFullRelease.Version.ToString();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException)
        {
            // Offline, GitHub unreachable...: try again at the next start
            Trace.WriteLine($"Update check failed: {e.Message}");
            return null;
        }
    }

    public void InstallAndRestart()
    {
        if (_downloaded is not null)
            _manager.ApplyUpdatesAndRestart(_downloaded.TargetFullRelease);
    }

    public void InstallOnExit()
    {
        if (_downloaded is not null)
            _manager.WaitExitThenApplyUpdates(_downloaded.TargetFullRelease, silent: true, restart: false);
    }
}
