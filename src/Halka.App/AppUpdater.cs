using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Velopack;
using Velopack.Sources;

namespace Halka.App;

/// <summary>Finds and fetches a newer Halka by itself. It is put in place when the person says so, or else when Halka is closed.</summary>
public sealed partial class AppUpdater : ObservableObject
{
    const string Repository = "https://github.com/phpcarry32/Halka-Emulator";
    public static AppUpdater Shared { get; } = new();

    readonly Strings _l = new();
    readonly SemaphoreSlim _one = new(1, 1);
    UpdateManager? _manager;
    UpdateInfo? _update;

    public string Version { get; } = "Halka " + (typeof(AppUpdater).Assembly.GetName().Version?.ToString(3) ?? "");
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))] private string _status = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck))] private bool _isReady;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck))] private bool _isWorking;
    public bool HasStatus => Status.Length > 0;
    public bool CanCheck => !IsReady && !IsWorking;

    static UpdateManager Manager() => new(
        // A folder of releases can stand in for GitHub, for trying an update before it is published.
        Environment.GetEnvironmentVariable("HALKA_UPDATE_SOURCE") is { Length: > 0 } folder
            ? new SimpleFileSource(new DirectoryInfo(folder)) : new GithubSource(Repository, null, prerelease: false));

    /// <summary>Looks at the start and then a few times a day, without a word unless there is something new.</summary>
    public async Task RunAsync()
    {
        while (!IsReady) { await CheckAsync(quiet: true); await Task.Delay(TimeSpan.FromHours(6)); }
    }

    [RelayCommand] Task Check() => CheckAsync(quiet: false);

    async Task CheckAsync(bool quiet)
    {
        if (!await _one.WaitAsync(0)) return;
        try
        {
            if (IsReady) return;
            IsWorking = true;
            if (!quiet) Status = _l["updateLooking"];
            var m = _manager ??= Manager();
            if (!m.IsInstalled) { if (!quiet) Status = _l["updateNotInstalled"]; return; }
            if (await m.CheckForUpdatesAsync() is not { } update) { if (!quiet) Status = _l["updateNone"]; return; }
            var version = update.TargetFullRelease.Version;
            Status = $"{_l["updateLoading"]} {version}";
            await m.DownloadUpdatesAsync(update, p => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!IsReady) Status = $"{_l["updateLoading"]} {version}, {p}%"; }));
            _update = update;
            IsReady = true;
            Status = $"{version} {_l["updateReady"]}";
            m.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: false);
        }
        // Being offline or having no release yet must never get in the way of the emulator.
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("Update check failed: " + e.Message);
            Status = quiet ? "" : _l["updateFailed"];
        }
        finally { IsWorking = false; _one.Release(); }
    }

    /// <summary>Phones that are on stay on; Halka finds them again when it comes back.</summary>
    [RelayCommand] void Apply() { if (_update is { } u) _manager!.ApplyUpdatesAndRestart(u.TargetFullRelease); }

    /// <summary>For "halka update app": no window, just the update.</summary>
    public static int UpdateNow()
    {
        try
        {
            var m = Manager();
            if (!m.IsInstalled || m.CheckForUpdates() is not { } update) return 0;
            m.DownloadUpdates(update);
            m.ApplyUpdatesAndExit(update.TargetFullRelease);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
