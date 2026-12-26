using Velopack;
using Velopack.Sources;

namespace Halka.App;

/// <summary>Fetches a newer Halka release in the background and applies it after the app is closed.</summary>
public static class AppUpdater
{
    const string Repository = "https://github.com/phpcarry32/Halka-Emulator";

    public static async Task RunAsync()
    {
        try
        {
            var manager = new UpdateManager(new GithubSource(Repository, null, prerelease: false));
            if (!manager.IsInstalled) return;
            if (await manager.CheckForUpdatesAsync() is not { } update) return;
            await manager.DownloadUpdatesAsync(update);
            manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: false);
        }
        // Being offline or having no release yet must never get in the way of the emulator.
        catch (Exception e) { System.Diagnostics.Trace.WriteLine("Update check failed: " + e.Message); }
    }
}
