// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Halka.Core;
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

    public static string Number => typeof(AppUpdater).Assembly.GetName().Version?.ToString(3) ?? "";
    /// <summary>False for a copy that was built from source or runs in a test.</summary>
    public static bool IsInstalled { get { if (Machine.IsStoreCopy) return true; try { return Manager().IsInstalled; } catch (Exception) { return false; } } }
    public string Version { get; } = "Halka " + Number;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))] private string _status = Machine.IsStoreCopy ? new Strings()["updateStore"] : "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck), nameof(IsWaiting))] private bool _isReady;
    /// <summary>The message over the phone, also while Android runs. "Later" puts it away for a few hours.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWaiting))] private bool _isOffered;
    [ObservableProperty] private string _offer = "";
    public bool IsWaiting => IsReady && !IsOffered;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck))] private bool _isWorking;
    public bool HasStatus => Status.Length > 0;
    public bool CanCheck => !IsReady && !IsWorking && !Machine.IsStoreCopy;

    static UpdateManager Manager() => new(
        // A folder of releases can stand in for GitHub, for trying an update before it is published.
        Environment.GetEnvironmentVariable("HALKA_UPDATE_SOURCE") is { Length: > 0 } folder
            ? new SimpleFileSource(new DirectoryInfo(folder)) : new GithubSource(Repository, null, prerelease: false));

    /// <summary>Looks at the start and then a few times a day, without a word unless there is something new.</summary>
    public async Task RunAsync()
    {
        if (Machine.IsStoreCopy) return;
        while (true)
        {
            var reached = await CheckAsync(quiet: true);
            if (IsReady) IsOffered = true;
            // A PC that was offline at the start should not have to wait half a day to hear of a new version.
            await Task.Delay(reached ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(15));
        }
    }

    [RelayCommand] Task Check() => CheckAsync(quiet: false);

    /// <summary>A new version is here and only waits for a yes.</summary>
    public void Announce(string version)
    {
        IsReady = IsOffered = true;
        Offer = $"Halka {version} {_l["updateOffer"]}";
        Status = $"{version} {_l["updateReady"]}";
    }

    [RelayCommand] void Later() => IsOffered = false;

    /// <returns>False when the update server could not be reached.</returns>
    async Task<bool> CheckAsync(bool quiet)
    {
        if (!await _one.WaitAsync(0)) return true;
        try
        {
            if (IsReady) return true;
            IsWorking = true;
            if (!quiet) Status = _l["updateLooking"];
            var m = _manager ??= Manager();
            if (!m.IsInstalled) { if (!quiet) Status = _l["updateNotInstalled"]; return true; }
            if (await m.CheckForUpdatesAsync() is not { } update) { if (!quiet) Status = _l["updateNone"]; return true; }
            var version = update.TargetFullRelease.Version;
            Status = $"{_l["updateLoading"]} {version}";
            await m.DownloadUpdatesAsync(update, p => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!IsReady) Status = $"{_l["updateLoading"]} {version}, {p}%"; }));
            _update = update;
            Announce(version.ToString());
            return true;
        }
        // Being offline or having no release yet must never get in the way of the emulator.
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("Update check failed: " + e.Message);
            if (!IsReady) Status = quiet ? "" : _l["updateFailed"];
            return IsReady;
        }
        finally { IsWorking = false; _one.Release(); }
    }

    /// <summary>Phones that are on stay on; Halka finds them again when it comes back.</summary>
    [RelayCommand] void Apply() { if (_update is { } u) _manager!.ApplyUpdatesAndRestart(u.TargetFullRelease); }

    /// <summary>Set when Windows closes Halka to end the session. An update begun then could be cut off halfway.</summary>
    public bool PcIsEnding { get; set; }

    /// <summary>
    /// False while another window or "halka" command of this installation runs. The updater of Windows closes all of them by force,
    /// so nothing may be put in place without being asked for, not even when Halka is opened a second time.
    /// </summary>
    public static bool IsAlone => !OperatingSystem.IsWindows() || !OthersIn(AppContext.BaseDirectory, "HalkaEmulator", "halka");

    public static bool OthersIn(string folder, params string[] names)
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var found = false;
        foreach (var p in names.SelectMany(System.Diagnostics.Process.GetProcessesByName))
            using (p)
                try { found |= p.Id != me.Id && Path.GetDirectoryName(p.MainModule?.FileName) is { } its && Path.GetRelativePath(folder, its) == "."; }
                // Started as administrator, it does not say where it is.
                catch (System.ComponentModel.Win32Exception) { found |= p.SessionId == me.SessionId; }
                catch (InvalidOperationException) { } // It has just ended.
        return found;
    }

    /// <summary>
    /// Called when the program ends. Not earlier: the updater waits for one minute only, and then closes Halka by force.
    /// If this does not happen, because the PC was switched off for example, the next start puts the new version in place.
    /// </summary>
    public void ApplyAtExit()
    {
        if (_update is not { } u || PcIsEnding || !IsAlone) return;
        try { _manager!.WaitExitThenApplyUpdates(u.TargetFullRelease, silent: true, restart: false); }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine("Update at exit failed: " + e.Message); }
    }

    /// <summary>For "halka update app": no window, just the update.</summary>
    public static int UpdateNow()
    {
        if (Machine.IsStoreCopy) return 0;
        try
        {
            var m = Manager();
            if (!m.IsInstalled || m.CheckForUpdates() is not { } update) return 0;
            m.DownloadUpdates(update);
            // An open window is closed by the updater, so it has to come back.
            if (OperatingSystem.IsWindows() && OthersIn(AppContext.BaseDirectory, "HalkaEmulator")) m.ApplyUpdatesAndRestart(update.TargetFullRelease);
            else m.ApplyUpdatesAndExit(update.TargetFullRelease);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
