// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace Halka.Core;

public sealed record RunInfo(int Pid, int ConsolePort, int GrpcPort, DateTimeOffset StartedAt, bool Hidden = true,
    int Width = 0, int Height = 0)
{
    /// <summary>The screen it was started with. The settings may have been changed since, and count from the next start.</summary>
    public (int Width, int Height) ScreenOr(HalkaConfig c) => Width > 0 && Height > 0 ? (Width, Height) : (c.Width, c.Height);

    public string Serial => $"emulator-{ConsolePort}";
}

public enum EmulatorState { Stopped, Booting, Running, NotResponding }

/// <summary>Starts, stops and controls one virtual phone.</summary>
public sealed class EmulatorHost(HalkaPaths paths)
{
    public HalkaPaths Paths => paths;

    string AdbKey => Path.Combine(paths.Home, "adbkey");

    /// <summary>
    /// Android with Google Play talks only to an adb that holds the key it was started with. At the very first start the
    /// engine and adb would each make their own at the same moment, and Android would refuse adb for good.
    /// </summary>
    void EnsureAdbKey()
    {
        if (File.Exists(AdbKey) || !File.Exists(paths.AdbExe)) return;
        using var p = Detached.Start(paths.AdbExe, ["keygen", AdbKey], Env, null);
        p.WaitForExit(15000);
    }

    IReadOnlyDictionary<string, string> Env => new Dictionary<string, string>
    {
        ["ANDROID_HOME"] = paths.Sdk,
        ["ANDROID_SDK_ROOT"] = paths.Sdk,
        ["ANDROID_AVD_HOME"] = paths.Avds,
        ["ANDROID_EMULATOR_HOME"] = paths.Home,
        ["ADB_VENDOR_KEYS"] = AdbKey,
    };

    public static List<string> BuildArgs(string device, HalkaConfig c, int consolePort, int grpcPort, bool embedded, bool fresh = false)
    {
        var a = new List<string>
        {
            "-avd", device, "-port", consolePort.ToString(),
            "-grpc", grpcPort.ToString(), "-grpc-use-token",
            "-gpu", c.EngineGpu, "-memory", c.RamMb.ToString(), "-cores", c.Cores.ToString(),
            "-no-boot-anim", "-no-metrics",
        };
        if (c.Gpu == HalkaConfig.NoVulkan) a.AddRange(["-feature", "-Vulkan"]);
        if (!c.QuickBoot) a.Add("-no-snapshot");
        else if (fresh) a.Add("-no-snapshot-load");
        // Halka draws the screen itself; the engine's own window stays hidden.
        if (embedded) a.Add("-qt-hide-window");
        // For troubleshooting and for machines without hardware acceleration, e.g. HALKA_EMULATOR_ARGS="-accel off".
        a.AddRange((Environment.GetEnvironmentVariable("HALKA_EMULATOR_ARGS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // The engine opens Android's disk in a mode that ignores "write this down now". A crash or a power cut then loses
        // even files that Android had saved long ago. This makes it obey. It must stay last: the rest goes to QEMU.
        if (!a.Contains("-qemu")) a.Add("-qemu");
        a.AddRange(["-set", "drive.userdata.cache.no-flush=off"]);
        return a;
    }

    public RunInfo? Current()
    {
        if (!File.Exists(paths.RunFile)) return null;
        try
        {
            string text;
            // Whoever stops the phone, here or in the terminal, removes the file, and that can be at this very moment.
            try { text = AtomicFile.Read(paths.RunFile); }
            catch (FileNotFoundException) { return null; }
            var r = JsonSerializer.Deserialize(text, HalkaJson.Default.RunInfo);
            return r is not null && FindProcess(r) is { } p ? Dispose(p, r) : null;
        }
        catch (JsonException) { return null; }

        static RunInfo Dispose(Process p, RunInfo r) { p.Dispose(); return r; }
    }

    /// <summary>Matches name and start time as well as pid, because Windows reuses pids.</summary>
    static Process? FindProcess(RunInfo r)
    {
        try
        {
            var p = Process.GetProcessById(r.Pid);
            var ours = !p.HasExited
                && (p.ProcessName.StartsWith("emulator", StringComparison.OrdinalIgnoreCase)
                    || p.ProcessName.StartsWith("qemu-system", StringComparison.OrdinalIgnoreCase))
                && Math.Abs((p.StartTime.ToUniversalTime() - r.StartedAt.UtcDateTime).TotalSeconds) < 10;
            if (ours) return p;
            p.Dispose();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        return null;
    }

    public static (int Console, int Grpc) PickPorts(ISet<int> busy)
    {
        for (var c = 5554; c <= 5680; c += 2)
            if (!busy.Contains(c) && !busy.Contains(c + 1) && !busy.Contains(c + 3000)) return (c, c + 3000);
        throw new HalkaException("No free port is left: the Android engine allows at most 64 devices running at once.");
    }

    static HashSet<int> BusyPorts() =>
        [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select((IPEndPoint e) => e.Port)];

    /// <param name="again">Starts Android from the beginning on the ports of this earlier run, instead of from the quick-start snapshot.</param>
    public RunInfo Start(HalkaConfig config, bool embedded, RunInfo? again = null)
    {
        if (!paths.HasImage(config.Image))
            throw new HalkaException($"{AndroidImage.TitleOf(config.Image ?? "")} is not installed yet. Run: halka {(paths.Device == HalkaPaths.DefaultDevice ? "" : $"-d {paths.Device} ")}setup");
        if (Current() is { } running) return running;
        Directory.CreateDirectory(paths.RunDir);
        // Two starts at the same moment must not choose the same ports.
        using var turn = FileTurn.Wait(Path.Combine(paths.RunDir, "start.lock"), TimeSpan.FromSeconds(20), "Another phone is being started. Try again in a moment.");
        // The window and the terminal may both have been asked to start this phone. A second engine would end at once, and the first would be lost.
        if (Current() is { } meanwhile) return meanwhile;
        PcMemory.Require(paths, config);
        // Android's data grows while it runs; a full disk would damage it.
        if (new DriveInfo(paths.Home).AvailableFreeSpace < 3L << 30)
            throw new HalkaException("Less than 3 GB of disk space is free. Free some space first, so that Android's data stays safe.");
        Avd.Write(paths, config);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.LogFile)!);
        EnsureAdbKey();
        var busy = BusyPorts();
        foreach (var other in new DeviceManager(paths).List())
            if (new EmulatorHost(paths.For(other)).Current() is { } o) busy.UnionWith([o.ConsolePort, o.ConsolePort + 1, o.GrpcPort]);
        var (console, grpc) = again is null ? PickPorts(busy) : (again.ConsolePort, again.GrpcPort);
        if (config.EngineGpu == "host") GraphicsCard.PreferFast(paths.EmulatorExe);
        // Without quick start Android always begins from its disk, which takes longer than a quick start may.
        var fresh = again is not null || MustStartFresh || !config.QuickBoot || SettingsChanged(config);
        File.Delete(paths.StoppingFile); // left behind by a stop that was broken off
        var wasOpen = MustStartFresh;
        AtomicFile.Write(paths.OpenFile, fresh ? Fresh : Quick);
        Process p;
        try { p = Detached.Start(paths.EmulatorExe, BuildArgs(paths.Device, config, console, grpc, embedded, fresh), Env, paths.LogFile); }
        // No engine ran, so the saved state is as good as before.
        catch { if (!wasOpen) File.Delete(paths.OpenFile); throw; }
        using (p)
            try
            {
                File.Delete(paths.WrittenFile);
                AtomicFile.Write(paths.StartedWithFile, SnapshotNeeds(config));
                var info = new RunInfo(p.Id, console, grpc, new DateTimeOffset(p.StartTime.ToUniversalTime()), embedded, config.Width, config.Height);
                AtomicFile.Write(paths.RunFile, JsonSerializer.Serialize(info, HalkaJson.Default.RunInfo));
                return info;
            }
            // An engine that is not written down could never be found and stopped again.
            catch { try { p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } throw; }
    }

    const string Fresh = "fresh", Quick = "quick";

    /// <summary>
    /// Is this start one from the saved state? The engine's log says so too, but on Windows only long after, when its buffer
    /// is full, so Halka goes by what it asked for. The log only counts when it says that the saved state was not usable.
    /// </summary>
    public bool IsQuickStart()
    {
        try { return File.Exists(paths.OpenFile) && File.ReadAllText(paths.OpenFile) == Quick
            && Directory.Exists(DefaultBoot) && !LogTail(400).Contains("Failed to load snapshot"); }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Loading the quick-start snapshot also puts the disk back to when it was saved. After a crash, a power cut or a
    /// restart by force that would undo everything done since, so Android then starts from its disk as it is now.
    /// </summary>
    public bool MustStartFresh => File.Exists(paths.OpenFile);

    /// <summary>
    /// The engine loads a saved state only with the memory, processors, screen and graphics it was saved with. Otherwise it
    /// starts from the beginning, but Halka would wait for a quick start, take the slow one for a hung one and end it.
    /// Before Halka wrote these down it also did not choose the graphics card, so a state without them is not used either.
    /// </summary>
    public bool SettingsChanged(HalkaConfig c)
    {
        try { return Directory.Exists(DefaultBoot) && (!File.Exists(paths.StartedWithFile) || File.ReadAllText(paths.StartedWithFile) != SnapshotNeeds(c)); }
        catch (IOException) { return true; }
    }

    static string SnapshotNeeds(HalkaConfig c) =>
        $"{c.RamMb} {c.Cores} {c.Width}x{c.Height} {c.Density} {c.Gpu} {Environment.GetEnvironmentVariable("HALKA_EMULATOR_ARGS")}".Trim();

    string DefaultBoot => Path.Combine(paths.AvdDir, "snapshots", "default_boot");

    /// <summary>Was the state saved after this moment? The engine writes its small .pb files also when it only loads, or fails to save.</summary>
    public bool SavedSince(DateTime utc) => new DirectoryInfo(DefaultBoot) is { Exists: true } d
        && d.EnumerateFiles().Any(f => f.Extension != ".pb" && f.LastWriteTimeUtc > utc);

    /// <summary>After a stop: may the next start use the snapshot without losing anything?</summary>
    void SettleSnapshot(RunInfo r, bool wasUp)
    {
        if (!File.Exists(paths.OpenFile)) return;
        // Stopped before Android was up, so nothing was done in it and the older snapshot is still right.
        if (SavedSince(r.StartedAt.UtcDateTime) || !wasUp && File.ReadAllText(paths.OpenFile) == Quick) File.Delete(paths.OpenFile);
    }

    /// <summary>Makes Android write new files to its disk at once instead of some time later.</summary>
    public Task FlushAsync(CancellationToken ct = default) => Current() is { } r ? FlushAsync(r, ct) : Task.CompletedTask;

    async Task FlushAsync(RunInfo r, CancellationToken ct)
    {
        try { await AdbAsync(r, TimeSpan.FromSeconds(60), ct, "shell", "sync"); }
        catch (HalkaException) { }
    }

    public async Task<string> SnapshotAsync(string action, string? name, CancellationToken ct = default)
    {
        var command = ConsoleCommands.Snapshot(action, name);
        var r = Need();
        // A snapshot holds the disk too. Files still on their way there would be empty if Android had to start again.
        if (action is "save") await FlushAsync(r, ct);
        try
        {
            var text = await ConsoleQueryAsync(command, ct, TimeSpan.FromMinutes(5));
            if (action != "load") return text;
            // The snapshot also brought back the DNS and the proxy of its time.
            if (await AnswersAsync(r, ct)) return await ConnectAsync(ct, loaded: true) is { } trouble ? $"{text}\n{trouble}".Trim() : text;
        }
        catch (HalkaException) when (action == "load" && !ct.IsCancellationRequested) { if (await AnswersAsync(r, ct)) throw; }
        // On some PCs the engine hangs after loading. The snapshot's disk is in place by then, so start Android from it.
        Kill(r);
        await Task.Delay(1500, ct);
        await WaitBootAsync(Start(HalkaConfig.Load(paths), r.Hidden, r), WatchdogPolicy.BootLimit, ct);
        return "Android did not wake up from the snapshot, so it was started from the beginning. The files of the snapshot are there; open apps are closed.";
    }

    /// <summary>Both ways into the engine must work: Android itself and the engine's console.</summary>
    async Task<bool> AnswersAsync(RunInfo r, CancellationToken ct)
    {
        for (var i = 0; i < 6; i++)
        {
            if (Current() is null) return false;
            if (await IsBootedAsync(r, ct))
            {
                if (!await ClockRunsAsync(r, ct)) return false;
                try { using var c = await ConsoleClient.ConnectAsync(r.ConsolePort, ct: ct); return true; }
                catch (HalkaException) { }
            }
            await Task.Delay(2000, ct);
        }
        return false;
    }

    internal TimeSpan AskToStop { get; init; } = TimeSpan.FromSeconds(25);

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (Current() is not { } r) { Forget(); return; }
        try { File.WriteAllText(paths.StoppingFile, ""); }
        catch (Exception e) when (IsTrouble(e)) { }
        try { await StopAsync(r, ct); }
        finally { try { File.Delete(paths.StoppingFile); } catch (Exception e) when (IsTrouble(e)) { } }
    }

    /// <summary>Somebody, here or in the terminal, is stopping it now, so its silence is no fault. A note left behind by a crash does not count for long.</summary>
    bool IsBeingStopped => File.Exists(paths.StoppingFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(paths.StoppingFile) < TimeSpan.FromMinutes(6);

    /// <summary>Not another engine that was started for the same phone meanwhile.</summary>
    bool Runs(RunInfo r) => Current()?.Pid == r.Pid;

    async Task StopAsync(RunInfo r, CancellationToken ct)
    {
        // Android keeps new files in memory for a while. Written out first, they survive whatever happens next.
        // Without this only the quick-start snapshot holds them, and a clone or a fresh start would find empty files.
        var wasUp = false;
        try
        {
            // Asked first, so that stopping a phone that is still starting does not take minutes.
            if ((await AdbAsync(r, TimeSpan.FromSeconds(10), ct, "shell", "echo up")).Text == "up")
            {
                wasUp = true;
                if ((await AdbAsync(r, TimeSpan.FromSeconds(60), ct, "shell", "sync && echo written")).Text == "written") File.WriteAllText(paths.WrittenFile, "");
            }
        }
        // No answer in time is not a no: Android may be up and only slow. Taken as up, nothing it did can be lost.
        catch (Exception e) when (IsTrouble(e)) { wasUp = true; }
        // An engine that has only just started does not listen yet, so ask again for a while. One that hangs takes
        // the call but never answers; asking that one 15 times would show "Stopping" for minutes.
        var asked = false;
        var asking = Stopwatch.StartNew();
        for (var i = 0; i < 15 && !asked && asking.Elapsed < AskToStop && Runs(r); i++)
            try
            {
                using var c = await ConsoleClient.ConnectAsync(r.ConsolePort, ct: ct);
                await c.SendAsync("kill", ct);
                asked = true;
            }
            catch (HalkaException) { await Task.Delay(1000, ct); }
        // Saving the quick-boot snapshot takes a while; only force it after that.
        for (var i = 0; asked && i < 360 && Runs(r); i++) await Task.Delay(500, ct);
        var byItself = asked && !Runs(r);
        Kill(r);
        if (byItself && Current() is null) SettleSnapshot(r, wasUp);
    }

    public void Kill(RunInfo r)
    {
        using var p = FindProcess(r);
        if (p is not null)
        {
            try { p.Kill(entireProcessTree: true); p.WaitForExit(5000); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
        // Started again from elsewhere meanwhile: without its file nobody would find that engine any more.
        if (Current() is not { } other || other.Pid == r.Pid) Forget();
    }

    public async Task<ShellResult> AdbAsync(RunInfo r, TimeSpan timeout, CancellationToken ct, params string[] args)
    {
        for (var i = 0; ; i++)
        {
            var res = await Shell.RunAsync(paths.AdbExe, ["-s", r.Serial, .. args], timeout, Env, ct);
            if (i == 10 || res.Code == 0 || !IsReconnecting(res.Error, r.Serial)) return res;
            await Task.Delay(500, ct);
        }
    }

    /// <summary>
    /// When another program has just restarted adb, the phone is away for a second or two. adb then refuses before it does
    /// anything, so the same command can safely be given again.
    /// </summary>
    public static bool IsReconnecting(string error, string serial) =>
        error.Contains("device offline") || error.Contains($"device '{serial}' not found");

    public async Task<bool> IsBootedAsync(RunInfo r, CancellationToken ct = default)
    {
        // Asked again and again by its callers, so one try is enough here.
        try { return (await Shell.RunAsync(paths.AdbExe, ["-s", r.Serial, "shell", "getprop", "sys.boot_completed"], TimeSpan.FromSeconds(8), Env, ct)).Text == "1"; }
        catch (HalkaException) { return false; }
    }

    /// <summary>
    /// After loading a saved state the clock inside Android sometimes stands still (seen on Windows: the same uptime a minute
    /// later). Simple questions are still answered, but everything that waits for a moment then waits for ever.
    /// </summary>
    async Task<bool> ClockRunsAsync(RunInfo r, CancellationToken ct)
    {
        double? first = null;
        for (var i = 0; i < 4; i++)
        {
            try
            {
                var now = Uptime((await AdbAsync(r, TimeSpan.FromSeconds(8), ct, "shell", "cat", "/proc/uptime")).Text);
                if (now is not null && first is not null && now > first) return true;
                first ??= now;
            }
            catch (HalkaException) { }
            await Task.Delay(i == 0 ? 300 : 1000, ct);
        }
        return false;
    }

    public static double? Uptime(string text) =>
        double.TryParse(text.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : null;

    public async Task<EmulatorState> StateAsync(CancellationToken ct = default)
    {
        if (Current() is not { } r) return EmulatorState.Stopped;
        // adb can drop its connection for a moment; one miss does not mean that Android is away.
        for (var i = 0; i < 3; i++)
        {
            if (await IsBootedAsync(r, ct)) return EmulatorState.Running;
            await Task.Delay(500, ct);
        }
        return DateTimeOffset.UtcNow - r.StartedAt < WatchdogPolicy.BootLimit ? EmulatorState.Booting : EmulatorState.NotResponding;
    }

    /// <summary>Gives Android the proxy and the DNS that were chosen for it, and returns what did not work.</summary>
    async Task<string?> ConnectAsync(CancellationToken ct, bool loaded = false)
    {
        List<string> trouble = [];
        // The proxy comes first, so that little is sent from the PC's own address.
        try { var proxy = new ProxyControl(this); if (loaded) await proxy.DropOldAsync(ct); await proxy.ApplyAsync(ct); }
        catch (Exception e) when (IsTrouble(e)) { trouble.Add(e.Message); }
        try { var dns = new DnsControl(this); if (await dns.ApplyAsync(ct)) await dns.TestAsync(ct); }
        catch (Exception e) when (IsTrouble(e)) { trouble.Add(e.Message); }
        return trouble.Count == 0 ? null : string.Join('\n', trouble);
    }

    /// <summary>A file that is locked or a program that does not start is no reason to give up a phone that runs.</summary>
    static bool IsTrouble(Exception e) => e is HalkaException or IOException or UnauthorizedAccessException or Win32Exception;

    public async Task<bool> IsUpAsync(CancellationToken ct = default) => Current() is { } r && await IsBootedAsync(r, ct);

    /// <summary>What did not work at the last start, although Android runs: the home screen or the device's proxy.</summary>
    public string? Trouble { get; private set; }

    static readonly TimeSpan QuickStartLimit = TimeSpan.FromSeconds(75);

    /// <summary>Waits until Android can be used. The serial and ports stay the same even if it had to be started again.</summary>
    public async Task<RunInfo> WaitBootAsync(RunInfo r, TimeSpan limit, CancellationToken ct = default)
    {
        await StartAdbServerAsync(ct);
        var until = DateTimeOffset.UtcNow + limit;
        var clock = Stopwatch.StartNew();
        var nudge = TimeSpan.FromSeconds(20);
        var canRestart = true;
        // Halka also comes here when it finds a phone again that has been on for long, after an update for example. Only one that
        // has just started may be started over because its home screen does not show: in the other the person has been at work.
        var isStart = DateTimeOffset.UtcNow - r.StartedAt < limit;
        while (DateTimeOffset.UtcNow < until)
        {
            r = Current() ?? await FindAgainAsync(ct);
            if (await IsBootedAsync(r, ct))
            {
                if (canRestart && IsQuickStart() && !await ClockRunsAsync(r, ct)) { await RestartFreshAsync(); continue; }
                // On a slow PC the file storage comes up a little after "boot completed".
                await WaitStorageAsync(r, TimeSpan.FromSeconds(100), ct);
                // Just after a quick start adb may lose a command on its way and would wait for its end for ever. Asked again, it works.
                foreach (var seconds in (int[])[8, 20, 40])
                    try { await AdbAsync(r, TimeSpan.FromSeconds(seconds), ct, "shell", DeviceCommands.StayAwake); break; }
                    catch (HalkaException) { }
                Trouble = null;
                // "Boot completed" comes before the home screen: until that is there, only a dead wallpaper would show.
                // Most starts have it within a minute.
                if (!await WaitHomeAsync(r, QuickHome, ct))
                {
                    // The state saved at the last stop may itself be hung or have no home screen, and would bring that back every time.
                    if (canRestart && isStart && IsQuickStart()) { await RestartFreshAsync(); continue; }
                    if (Current() is null && (WasStopped || IsBeingStopped)) continue;
                    var left = until - DateTimeOffset.UtcNow;
                    var more = HomeLimit - QuickHome;
                    if (!await WaitHomeAsync(r, left < more ? left : more, ct))
                        Trouble = "Android runs, but its home screen has not appeared yet. Wait a little, or stop and start it again.";
                }
                if (await ConnectAsync(ct) is { } trouble) Trouble = trouble;
                return r;
            }
            if (clock.Elapsed > nudge)
            {
                nudge += TimeSpan.FromSeconds(20);
                // adb sometimes keeps a dead connection to a device that came back on the same port.
                try
                {
                    // An adb that another program started does not have Halka's key. Ours, started again, does.
                    var state = await AdbAsync(r, TimeSpan.FromSeconds(8), ct, "get-state");
                    if ((state.Text + state.Error).Contains("unauthorized"))
                    {
                        await Shell.RunAsync(paths.AdbExe, ["kill-server"], TimeSpan.FromSeconds(10), Env, ct);
                        await StartAdbServerAsync(ct);
                    }
                    else if (state.Error.Contains("not found")) await AnnounceAsync(r, ct);
                    else await Shell.RunAsync(paths.AdbExe, ["reconnect", "offline"], TimeSpan.FromSeconds(10), Env, ct);
                }
                catch (HalkaException) { }
                // A quick start takes seconds. If Android is still silent, the saved state is hung: start it from the beginning.
                if (canRestart && isStart && clock.Elapsed > QuickStartLimit && IsQuickStart()) await RestartFreshAsync();
            }
            await Task.Delay(700, ct);
        }
        throw new HalkaException($"Android did not finish starting within {limit.TotalMinutes:0} minutes.\n{LogTail()}");


        async Task RestartFreshAsync()
        {
            // Being stopped, or started over already by the other one who waits for it, the window or the terminal.
            if (WasStopped || IsBeingStopped) { await Task.Delay(500, ct); return; }
            canRestart = false;
            Kill(r);
            await Task.Delay(1500, ct);
            r = Start(HalkaConfig.Load(paths), r.Hidden, r);
            until = DateTimeOffset.UtcNow + limit;
        }
    }

    /// <summary>The engine is gone. Started over from elsewhere it is back in a moment; otherwise says whether somebody stopped it.</summary>
    async Task<RunInfo> FindAgainAsync(CancellationToken ct)
    {
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(200, ct);
            if (Current() is { } r) return r;
            // Whoever stops it needs a moment to notice that it is off, and removes the file then.
            if (i > 5 && !WasStopped && !IsBeingStopped) throw new HalkaException(WhyClosed(LogTail()));
        }
        throw new StoppedException();
    }

    /// <summary>Asks in short questions: one that got lost on its way costs seconds then, not the whole time.</summary>
    async Task WaitStorageAsync(RunInfo r, TimeSpan limit, CancellationToken ct)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < limit && Current() is not null; await Task.Delay(500, ct))
            try { if ((await AdbAsync(r, TimeSpan.FromSeconds(8), ct, "shell", "f=/sdcard/Download/.halka-ready; (echo 1 > $f && rm $f) 2>/dev/null && echo ready")).Text.Contains("ready")) return; }
            catch (HalkaException) { }
    }

    static readonly TimeSpan HomeLimit = TimeSpan.FromMinutes(5);
    internal TimeSpan QuickHome { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// True when a real window has the focus. While Android unlocks its storage, "FallbackHome" stands in for the
    /// home screen: it is invisible and answers to nothing. On a slow computer Android may also say that it does not answer itself.
    /// </summary>
    public static bool HomeShown(string focus) =>
        focus.Split('\n').Any(l => l.Contains("mCurrentFocus=Window{") && !l.Contains("FallbackHome")
            && !l.Contains("Not Responding: system") && !l.Contains("Not Responding: com.android.systemui"));

    /// <summary>Is Chrome the app in front? With some graphics drivers it stays black where everything else is drawn.</summary>
    public static bool ChromeShown(string focus) => focus.Split('\n').Any(l => l.Contains("mCurrentFocus=Window{") && l.Contains(" com.android.chrome/"));

    public async Task<bool> IsChromeInFrontAsync(CancellationToken ct = default)
    {
        if (Current() is not { } r) return false;
        try { return ChromeShown((await AdbAsync(r, TimeSpan.FromSeconds(10), ct, "shell", "dumpsys window | grep mCurrentFocus")).Text); }
        catch (HalkaException) { return false; }
    }

    async Task<bool> WaitHomeAsync(RunInfo r, TimeSpan limit, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var nudge = TimeSpan.FromSeconds(20);
        for (var first = true; ; first = false)
        {
            try
            {
                if (HomeShown((await AdbAsync(r, TimeSpan.FromSeconds(20), ct, "shell", "dumpsys window | grep mCurrentFocus")).Text))
                {
                    if (!first) await Task.Delay(1500, ct); // time to draw its icons
                    return true;
                }
                if (clock.Elapsed > nudge)
                {
                    nudge += TimeSpan.FromSeconds(20);
                    await AdbAsync(r, TimeSpan.FromSeconds(20), ct, "shell", DeviceCommands.PressWait + "; input keyevent KEYCODE_HOME");
                }
            }
            catch (HalkaException) { }
            if (clock.Elapsed > limit || Current() is null) return false;
            await Task.Delay(1000, ct);
        }
    }

    /// <summary>
    /// Starts adb's background server on its own. If a later piped call had to start it, the server
    /// could hold that pipe open and the call would appear to hang.
    /// </summary>
    async Task StartAdbServerAsync(CancellationToken ct)
    {
        using var p = Detached.Start(paths.AdbExe, ["start-server"], Env, null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
    }

    /// <summary>
    /// adb tries a new device for about a minute and then forgets it, but on a slow computer Android needs longer until it
    /// answers. This tells adb about the device again, in the words that the engine itself uses.
    /// </summary>
    static async Task AnnounceAsync(RunInfo r, CancellationToken ct)
    {
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
            end.CancelAfter(TimeSpan.FromSeconds(5));
            var port = int.TryParse(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"), out var own) ? own : 5037;
            await tcp.ConnectAsync(System.Net.IPAddress.Loopback, port, end.Token);
            var text = $"host:emulator:{r.ConsolePort + 1}";
            await tcp.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes($"{text.Length:x4}{text}"), end.Token);
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
    }

    public string LogTail(int lines = 8)
    {
        if (!File.Exists(paths.LogFile)) return "";
        using var s = new FileStream(paths.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new StreamReader(s);
        return string.Join('\n', r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(lines));
    }

    /// <summary>The engine starts with a little less priority than the programs in use. The phone that is in use itself gets as much as they do.</summary>
    public void Prefer(bool inUse)
    {
        if (!OperatingSystem.IsWindows() || Current() is not { } r || Discovery.Find(paths, r.GrpcPort) is not { } d) return;
        try { using var p = Process.GetProcessById(d.Pid); p.PriorityClass = inUse ? ProcessPriorityClass.Normal : ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
    }

    /// <summary>Resident memory of this device's engine process.</summary>
    public long MemoryBytes()
    {
        if (Current() is not { } r || Discovery.Find(paths, r.GrpcPort) is not { } d) return 0;
        try { using var p = Process.GetProcessById(d.Pid); return p.WorkingSet64; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return 0; }
    }

    RunInfo Need() => Current() ?? throw new HalkaException($"The emulator is not running. Run: {Command} start");

    /// <summary>The command for this device, so that following an advice does not start another one.</summary>
    string Command => paths.Device == HalkaPaths.DefaultDevice ? "halka" : $"halka -d {paths.Device}";

    void Forget() => AtomicFile.Delete(paths.RunFile);

    public async Task ConsoleAsync(CancellationToken ct = default, params string[] commands)
    {
        using var c = await ConsoleClient.ConnectAsync(Need().ConsolePort, ct: ct);
        foreach (var cmd in commands) await c.SendAsync(cmd, ct);
    }

    /// <summary>Runs one line in Android's shell and returns what it printed.</summary>
    public async Task<string> ShellAsync(string line, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        var res = await AdbAsync(Need(), timeout ?? TimeSpan.FromSeconds(60), ct, "shell", line);
        var text = res.Text;
        // Some Android tools report failure only in their text, with exit code 0.
        if (res.Code != 0 || text.StartsWith("Failure", StringComparison.Ordinal) || text.Contains("No activities found to run"))
            throw new HalkaException("Android answered: " + (res.Error + "\n" + text).Trim());
        return text;
    }

    public async Task<string> ConsoleQueryAsync(string command, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        using var c = await ConsoleClient.ConnectAsync(Need().ConsolePort, ct: ct);
        return await c.SendAsync(command, ct, timeout);
    }

    /// <summary>Hands the terminal over to adb, for interactive and streaming commands.</summary>
    public async Task<int> AttachAdbAsync(IEnumerable<string> args, CancellationToken ct = default)
    {
        // What this command prints goes straight to the terminal, so a lost connection has to be noticed before it.
        await AdbAsync(Need(), TimeSpan.FromSeconds(10), ct, "get-state");
        var psi = new ProcessStartInfo(paths.AdbExe) { UseShellExecute = false };
        foreach (var a in (string[])["-s", Need().Serial, .. args]) psi.ArgumentList.Add(a);
        foreach (var (k, v) in Env) psi.Environment[k] = v;
        using var p = Process.Start(psi) ?? throw new HalkaException("Could not start adb.");
        try
        {
            var exit = p.WaitForExitAsync(ct);
            // Copying a big file may take long, so only a phone that says nothing at all any more ends it.
            var copies = args.FirstOrDefault() is "push" or "pull";
            for (var silent = 0; copies && await Task.WhenAny(exit, Task.Delay(TimeSpan.FromSeconds(15), ct)) != exit;)
            {
                ct.ThrowIfCancellationRequested();
                silent = Current() is { } r && await IsBootedAsync(r, ct) ? 0 : silent + 1;
                if (silent < 4) continue;
                p.Kill(true);
                throw new HalkaException($"Android stopped answering, so the file was not copied. Run: {Command} stop, then: {Command} start");
            }
            await exit;
        }
        catch (OperationCanceledException) { if (!p.HasExited) p.Kill(true); throw; }
        return p.ExitCode;
    }

    public static readonly string[] Installable = [".apk", ".apks", ".xapk", ".apkm"];

    /// <summary>Installs an APK, or a bundle (.apks, .xapk, .apkm) that holds split APKs and game data.</summary>
    public async Task InstallApkAsync(string file, CancellationToken ct = default)
    {
        if (!File.Exists(file)) throw new HalkaException($"File not found: {file}");
        var ext = Path.GetExtension(file).ToLowerInvariant();
        if (!Installable.Contains(ext)) throw new HalkaException("Only .apk, .apks, .xapk and .apkm files can be installed.");
        var r = Need();
        if (ext == ".apk") { await RunInstall(r, ["install", "-r", Path.GetFullPath(file)], ct); return; }

        // Not in the PC's own temp folder: what the copy from the Store writes there is hidden from adb.
        var dir = Directory.CreateDirectory(Path.Combine(paths.Home, "tmp", "bundle-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var apks = new List<string>();
            var data = new List<string>();
            using (var zip = ZipFile.OpenRead(file))
                foreach (var e in zip.Entries)
                {
                    var kind = Path.GetExtension(e.Name).ToLowerInvariant();
                    if (kind is not (".apk" or ".obb")) continue;
                    // The archive's own folder names are ignored, so nothing can be written outside the temp folder.
                    var target = Path.Combine(dir, Path.GetFileName(e.Name));
                    if (File.Exists(target)) continue;
                    await Task.Run(() => e.ExtractToFile(target), ct);
                    (kind == ".apk" ? apks : data).Add(target);
                }
            // Bundletool archives also carry a single "universal" APK, which must not be mixed with the splits.
            if (apks.FirstOrDefault(a => Path.GetFileName(a) == "universal.apk") is { } universal) apks = [universal];
            if (apks.Count == 0) throw new HalkaException("There is no app inside this file.");
            await RunInstall(r, [apks.Count > 1 ? "install-multiple" : "install", "-r", .. apks], ct);
            foreach (var obb in data)
            {
                // main.<version>.<package>.obb
                var parts = Path.GetFileNameWithoutExtension(obb).Split('.', 3);
                if (parts.Length < 3) continue;
                var folder = "/sdcard/Android/obb/" + DeviceCommands.App(parts[2]);
                await ShellAsync("mkdir -p " + folder, ct);
                var push = await AdbAsync(r, TimeSpan.FromMinutes(10), ct, "push", obb, folder + "/");
                if (push.Code != 0) throw new HalkaException("The app was installed, but its game data could not be copied. " + push.Error);
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    async Task RunInstall(RunInfo r, string[] args, CancellationToken ct)
    {
        var res = await AdbAsync(r, TimeSpan.FromMinutes(10), ct, args);
        if (res.Code != 0 || !res.Text.Contains("Success")) throw new HalkaException(ExplainInstall(res.Text + "\n" + res.Error));
        await FlushAsync(r, ct);
    }

    /// <summary>Copies any file to the device's Download folder.</summary>
    public async Task PushAsync(string file, CancellationToken ct = default)
    {
        var res = await AdbAsync(Need(), TimeSpan.FromMinutes(10), ct, "push", Path.GetFullPath(file), "/sdcard/Download/");
        if (res.Code != 0) throw new HalkaException("Copy failed. " + res.Error);
        await FlushAsync(Need(), ct);
    }

    public static string WhyClosed(string log) => log.Contains("HV_UNSUPPORTED")
        ? "This Mac does not let programs run Android. Inside a virtual machine that is normal; Halka needs a real Mac."
        : "The emulator closed while starting.\n" + log;

    public static string ExplainInstall(string output) => output switch
    {
        _ when output.Contains("INSTALL_FAILED_NO_MATCHING_ABIS") =>
            Machine.IsAppleChip ? "This app has no version for 64-bit ARM phones, so it cannot run here."
                : "This app is built only for ARM phones and has no x86_64 version, so it cannot run here.",
        _ when output.Contains("INSTALL_FAILED_INSUFFICIENT_STORAGE") => "The device storage is full.",
        _ when output.Contains("INSTALL_FAILED_OLDER_SDK") => "This app needs a newer Android version than this device has.",
        _ when output.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE") =>
            "A version of this app signed by someone else is already installed. Remove it first.",
        _ => "Install failed: " + output.Trim(),
    };

    string OutputPath(string? file, string ext)
    {
        file = Path.GetFullPath(file ?? Path.Combine(HalkaPaths.Pictures, $"{paths.Device}-{DateTime.Now:yyyyMMdd-HHmmss}.{ext}"));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return file;
    }

    public async Task<string> ScreenshotAsync(string? file = null, CancellationToken ct = default)
    {
        var res = await AdbAsync(Need(), TimeSpan.FromSeconds(60), ct, "exec-out", "screencap", "-p");
        if (res.Code != 0 || res.Bytes.Length < 8 || res.Bytes[0] != 0x89)
            throw new HalkaException("Screenshot failed. " + res.Error);
        file = OutputPath(file, "png");
        await File.WriteAllBytesAsync(file, res.Bytes, ct);
        return file;
    }

    public async Task<string> RecordAsync(int seconds, string? file = null, CancellationToken ct = default)
    {
        if (seconds is < 1 or > 180) throw new HalkaException("Recording length must be from 1 to 180 seconds.");
        var r = Need();
        const string remote = "/sdcard/halka-record.mp4";
        var rec = await AdbAsync(r, TimeSpan.FromSeconds(seconds + 30), ct, "shell", "screenrecord", "--time-limit", seconds.ToString(), remote);
        // Android records a picture only when the screen changes, and a slow PC can miss the first one. Once more, with details.
        if (rec.Code != 0)
        {
            await Task.Delay(1000, ct);
            rec = await AdbAsync(r, TimeSpan.FromSeconds(seconds + 30), ct, "shell", "screenrecord", "--verbose", "--time-limit", seconds.ToString(), remote);
        }
        if (rec.Code != 0)
            throw new HalkaException((rec.Text + rec.Error).Contains("recorded 0 frames")
                ? "Nothing on the screen moved, so there was nothing to record. Start recording, then use the phone."
                : $"Recording failed (code {rec.Code}). {rec.Text} {rec.Error}".Trim());
        file = OutputPath(file, "mp4");
        var pull = await AdbAsync(r, TimeSpan.FromMinutes(2), ct, "pull", remote, file);
        await AdbAsync(r, TimeSpan.FromSeconds(10), ct, "shell", "rm", remote);
        return pull.Code == 0 ? file : throw new HalkaException("Could not copy the recording. " + pull.Error);
    }

    /// <summary>No run file means that someone stopped it on purpose; one without a process means that it crashed.</summary>
    public bool WasStopped => !File.Exists(paths.RunFile);

    /// <summary>
    /// A busy PC, or another program that restarted adb, can make a healthy phone look dead. Restarting it then would
    /// throw away what the person is doing, so the connection is renewed and Android gets a second, longer chance.
    /// </summary>
    /// <returns>Null while Android restarts itself: it answers but is not ready yet, or has not come back to adb.</returns>
    async Task<bool?> IsAliveAsync(RunInfo r, CancellationToken ct)
    {
        if (await IsBootedAsync(r, ct)) return true;
        try
        {
            await StartAdbServerAsync(ct);
            await Shell.RunAsync(paths.AdbExe, ["reconnect", "offline"], TimeSpan.FromSeconds(10), Env, ct);
            if ((await Shell.RunAsync(paths.AdbExe, ["-s", r.Serial, "get-state"], TimeSpan.FromSeconds(8), Env, ct)).Error.Contains("not found")) await AnnounceAsync(r, ct);
            await Task.Delay(2000, ct);
            var res = await AdbAsync(r, TimeSpan.FromSeconds(25), ct, "shell", "getprop", "sys.boot_completed");
            return res.Code == 0 ? res.Text == "1" ? true : null : IsReconnecting(res.Error, r.Serial) ? null : false;
        }
        catch (HalkaException) { return false; }
    }

    /// <summary>
    /// The engine says goodbye when Android was switched off from its own menu. When it crashes or is killed it says nothing.
    /// </summary>
    public static bool SwitchedOff(string endOfLog) => endOfLog.Contains("is gone due to Stream removed");

    /// <summary>Runs until cancelled, restarting the device when it stops answering.</summary>
    public async Task WatchAsync(bool embedded, Action<WatchdogAction> onAction, CancellationToken ct)
    {
        // Watching begins when Android has started, so silence is a fault at once, not only after the time that a boot may take.
        var policy = new WatchdogPolicy(started: true);
        var flushed = Stopwatch.StartNew();
        var restarting = new Stopwatch();
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            var r = Current();
            if (r is null && WasStopped)
            {
                // A snapshot that does not wake up is started again from elsewhere; that leaves a short gap.
                await Task.Delay(TimeSpan.FromSeconds(6), ct);
                if (WasStopped) return;
                continue;
            }
            if (IsBeingStopped) continue;
            if (r is null && SwitchedOff(LogTail(6))) { Forget(); return; }
            var alive = r is null ? false : await IsAliveAsync(r, ct);
            if (alive is null)
            {
                // Restart in Android's own menu takes a minute or more. Starting it over would only make that longer.
                restarting.Start();
                if (restarting.Elapsed < TimeSpan.FromMinutes(4)) continue;
            }
            restarting.Reset();
            var action = policy.Observe(alive == true, DateTimeOffset.UtcNow);
            if (action == WatchdogAction.None)
            {
                // The proxy's own process may have been ended, by an update of Halka for example.
                if (r is not null && alive == true) try { await new ProxyControl(this).KeepAsync(ct); } catch (Exception e) when (IsTrouble(e)) { }
                // Then a crash or a power cut costs a minute of work at most.
                if (r is not null && flushed.Elapsed > TimeSpan.FromMinutes(1)) { await FlushAsync(r, ct); flushed.Restart(); }
                continue;
            }
            // Stopped while it was asked: it must not come back.
            ct.ThrowIfCancellationRequested();
            if (WasStopped) return;
            if (IsBeingStopped) continue;
            if (action == WatchdogAction.Restart)
            {
                // Both may take seconds, and the window must stay usable meanwhile.
                await Task.Run(() =>
                {
                    if (r is not null) Kill(r); else Forget();
                    Start(HalkaConfig.Load(paths), embedded);
                }, CancellationToken.None);
            }
            onAction(action);
            if (action == WatchdogAction.GiveUp) return;
        }
    }
}
