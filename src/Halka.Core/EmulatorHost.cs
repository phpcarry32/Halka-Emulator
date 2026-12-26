using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace Halka.Core;

public sealed record RunInfo(int Pid, int ConsolePort, int GrpcPort, DateTimeOffset StartedAt)
{
    public string Serial => $"emulator-{ConsolePort}";
}

public enum EmulatorState { Stopped, Booting, Running, NotResponding }

/// <summary>Starts, stops and controls the one Halka device.</summary>
public sealed class EmulatorHost(HalkaPaths paths)
{
    public HalkaPaths Paths => paths;

    IReadOnlyDictionary<string, string> Env => new Dictionary<string, string>
    {
        ["ANDROID_HOME"] = paths.Sdk,
        ["ANDROID_SDK_ROOT"] = paths.Sdk,
        ["ANDROID_AVD_HOME"] = paths.Avds,
        ["ANDROID_EMULATOR_HOME"] = paths.Home,
    };

    public static List<string> BuildArgs(HalkaConfig c, int consolePort, int grpcPort, bool embedded)
    {
        var a = new List<string>
        {
            "-avd", Avd.Name, "-port", consolePort.ToString(),
            "-grpc", grpcPort.ToString(), "-grpc-use-token",
            "-gpu", c.Gpu, "-memory", c.RamMb.ToString(), "-cores", c.Cores.ToString(),
            "-no-boot-anim", "-no-metrics",
        };
        if (!c.QuickBoot) a.Add("-no-snapshot");
        // Halka draws the screen itself; the engine's own window stays hidden.
        if (embedded) a.Add("-qt-hide-window");
        return a;
    }

    public RunInfo? Current()
    {
        if (!File.Exists(paths.RunFile)) return null;
        try
        {
            var r = JsonSerializer.Deserialize(File.ReadAllText(paths.RunFile), HalkaJson.Default.RunInfo);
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
        throw new HalkaException("No free port for the emulator (5554-5680 are all in use).");
    }

    static HashSet<int> BusyPorts() =>
        [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select((IPEndPoint e) => e.Port)];

    public RunInfo Start(HalkaConfig config, bool embedded)
    {
        if (!paths.IsInstalled) throw new HalkaException("The Android engine is not installed yet. Run: halka setup");
        if (Current() is { } running) return running;
        Avd.Write(paths, config);
        var (console, grpc) = PickPorts(BusyPorts());
        var psi = new ProcessStartInfo(paths.EmulatorExe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(paths.EmulatorExe)!,
        };
        foreach (var arg in BuildArgs(config, console, grpc, embedded)) psi.ArgumentList.Add(arg);
        foreach (var (k, v) in Env) psi.Environment[k] = v;

        var p = Process.Start(psi) ?? throw new HalkaException("The emulator could not be started.");
        var log = TextWriter.Synchronized(new StreamWriter(paths.LogFile, append: false) { AutoFlush = true });
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) log.WriteLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) log.WriteLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        var info = new RunInfo(p.Id, console, grpc, new DateTimeOffset(p.StartTime.ToUniversalTime()));
        AtomicFile.Write(paths.RunFile, JsonSerializer.Serialize(info, HalkaJson.Default.RunInfo));
        return info;
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (Current() is not { } r) { File.Delete(paths.RunFile); return; }
        try
        {
            using var c = await ConsoleClient.ConnectAsync(r.ConsolePort, ct: ct);
            await c.SendAsync("kill", ct);
        }
        catch (HalkaException) { }
        // Saving the quick-boot snapshot takes a while; only force it after that.
        for (var i = 0; i < 60 && Current() is not null; i++) await Task.Delay(500, ct);
        Kill(r);
    }

    public void Kill(RunInfo r)
    {
        using var p = FindProcess(r);
        if (p is not null)
        {
            try { p.Kill(entireProcessTree: true); p.WaitForExit(5000); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
        File.Delete(paths.RunFile);
    }

    public Task<ShellResult> AdbAsync(RunInfo r, TimeSpan timeout, CancellationToken ct, params string[] args) =>
        Shell.RunAsync(paths.AdbExe, ["-s", r.Serial, .. args], timeout, Env, ct);

    public async Task<bool> IsBootedAsync(RunInfo r, CancellationToken ct = default)
    {
        try { return (await AdbAsync(r, TimeSpan.FromSeconds(8), ct, "shell", "getprop", "sys.boot_completed")).Text == "1"; }
        catch (HalkaException) { return false; }
    }

    public async Task<EmulatorState> StateAsync(CancellationToken ct = default)
    {
        if (Current() is not { } r) return EmulatorState.Stopped;
        if (await IsBootedAsync(r, ct)) return EmulatorState.Running;
        return DateTimeOffset.UtcNow - r.StartedAt < WatchdogPolicy.BootLimit ? EmulatorState.Booting : EmulatorState.NotResponding;
    }

    public async Task<RunInfo> WaitBootAsync(RunInfo r, TimeSpan limit, CancellationToken ct = default)
    {
        await StartAdbServerAsync(ct);
        var until = DateTimeOffset.UtcNow + limit;
        while (DateTimeOffset.UtcNow < until)
        {
            if (Current() is null) throw new HalkaException($"The emulator closed while starting.\n{LogTail()}");
            if (await IsBootedAsync(r, ct)) return r;
            await Task.Delay(700, ct);
        }
        throw new HalkaException($"Android did not finish starting within {limit.TotalMinutes:0} minutes.\n{LogTail()}");
    }

    /// <summary>
    /// Starts adb's background server without output pipes. If a later piped call had to start it, the server
    /// could hold that pipe open and the call would appear to hang.
    /// </summary>
    async Task StartAdbServerAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo(paths.AdbExe, "start-server") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var (k, v) in Env) psi.Environment[k] = v;
        using var p = Process.Start(psi);
        if (p is null) return;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
    }

    public string LogTail(int lines = 8)
    {
        if (!File.Exists(paths.LogFile)) return "";
        using var s = new FileStream(paths.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new StreamReader(s);
        return string.Join('\n', r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(lines));
    }

    /// <summary>Resident memory of the emulator and the engine process it launches.</summary>
    public long MemoryBytes()
    {
        if (Current() is null) return 0;
        long sum = 0;
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.ProcessName.StartsWith("qemu-system", StringComparison.OrdinalIgnoreCase)
                        && p.MainModule?.FileName.StartsWith(paths.Sdk, StringComparison.OrdinalIgnoreCase) == true)
                        sum += p.WorkingSet64;
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        return sum;
    }

    RunInfo Need() => Current() ?? throw new HalkaException("The emulator is not running. Run: halka start");

    public async Task ConsoleAsync(CancellationToken ct = default, params string[] commands)
    {
        using var c = await ConsoleClient.ConnectAsync(Need().ConsolePort, ct: ct);
        foreach (var cmd in commands) await c.SendAsync(cmd, ct);
    }

    /// <summary>Runs one line in Android's shell and returns what it printed.</summary>
    public async Task<string> ShellAsync(string line, CancellationToken ct = default)
    {
        var res = await AdbAsync(Need(), TimeSpan.FromSeconds(60), ct, "shell", line);
        var text = res.Text;
        // Some Android tools report failure only in their text, with exit code 0.
        if (res.Code != 0 || text.StartsWith("Failure", StringComparison.Ordinal) || text.Contains("No activities found to run"))
            throw new HalkaException("Android answered: " + (res.Error + "\n" + text).Trim());
        return text;
    }

    public async Task<string> ConsoleQueryAsync(string command, CancellationToken ct = default)
    {
        using var c = await ConsoleClient.ConnectAsync(Need().ConsolePort, ct: ct);
        return await c.SendAsync(command, ct);
    }

    /// <summary>Hands the terminal over to adb, for interactive and streaming commands.</summary>
    public async Task<int> AttachAdbAsync(IEnumerable<string> args, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(paths.AdbExe) { UseShellExecute = false };
        foreach (var a in (string[])["-s", Need().Serial, .. args]) psi.ArgumentList.Add(a);
        foreach (var (k, v) in Env) psi.Environment[k] = v;
        using var p = Process.Start(psi) ?? throw new HalkaException("Could not start adb.");
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { if (!p.HasExited) p.Kill(true); throw; }
        return p.ExitCode;
    }

    public async Task InstallApkAsync(string apk, CancellationToken ct = default)
    {
        if (!File.Exists(apk)) throw new HalkaException($"File not found: {apk}");
        if (!apk.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            throw new HalkaException("Only .apk files can be installed.");
        var res = await AdbAsync(Need(), TimeSpan.FromMinutes(5), ct, "install", "-r", Path.GetFullPath(apk));
        if (res.Code != 0 || !res.Text.Contains("Success")) throw new HalkaException(ExplainInstall(res.Text + "\n" + res.Error));
    }

    public static string ExplainInstall(string output) => output switch
    {
        _ when output.Contains("INSTALL_FAILED_NO_MATCHING_ABIS") =>
            "This app is built only for ARM phones and has no x86_64 version, so it cannot run here.",
        _ when output.Contains("INSTALL_FAILED_INSUFFICIENT_STORAGE") => "The device storage is full.",
        _ when output.Contains("INSTALL_FAILED_OLDER_SDK") => "This app needs a newer Android version than 14.",
        _ when output.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE") =>
            "A version of this app signed by someone else is already installed. Remove it first.",
        _ => "Install failed: " + output.Trim(),
    };

    static string OutputPath(string? file, string ext)
    {
        file = Path.GetFullPath(file ?? Path.Combine(HalkaPaths.Pictures, $"halka-{DateTime.Now:yyyyMMdd-HHmmss}.{ext}"));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return file;
    }

    public async Task<string> ScreenshotAsync(string? file = null, CancellationToken ct = default)
    {
        var res = await AdbAsync(Need(), TimeSpan.FromSeconds(20), ct, "exec-out", "screencap", "-p");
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
        if (rec.Code != 0) throw new HalkaException("Recording failed. " + rec.Error);
        file = OutputPath(file, "mp4");
        var pull = await AdbAsync(r, TimeSpan.FromMinutes(2), ct, "pull", remote, file);
        await AdbAsync(r, TimeSpan.FromSeconds(10), ct, "shell", "rm", remote);
        return pull.Code == 0 ? file : throw new HalkaException("Could not copy the recording. " + pull.Error);
    }

    /// <summary>Runs until cancelled, restarting the device when it stops answering.</summary>
    public async Task WatchAsync(HalkaConfig config, bool embedded, Action<WatchdogAction> onAction, CancellationToken ct)
    {
        var policy = new WatchdogPolicy();
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            var r = Current();
            // No run file means someone stopped it on purpose; a run file without a process means it crashed.
            if (r is null && !File.Exists(paths.RunFile)) return;
            var action = policy.Observe(r is not null && await IsBootedAsync(r, ct), DateTimeOffset.UtcNow);
            if (action == WatchdogAction.None) continue;
            if (!File.Exists(paths.RunFile)) return;
            if (action == WatchdogAction.Restart)
            {
                if (r is not null) Kill(r); else File.Delete(paths.RunFile);
                Start(config, embedded);
            }
            onAction(action);
            if (action == WatchdogAction.GiveUp) return;
        }
    }
}
