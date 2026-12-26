using System.Globalization;
using System.Reflection;
using Halka.Core;

namespace Halka.Cli;

public sealed class Commands(HalkaPaths paths, TextReader input, TextWriter output)
{
    public const string Help = """
        Halka Emulator - a light Android 14 emulator you can run from the terminal

        halka setup                         Download the Android engine from Google (once)
        halka doctor                        Check that this PC is ready
        halka start [--window] [--watch]    Start Android and wait until it is ready
                                              --window  also show the engine's own window
                                              --watch   stay open and restart it if it hangs
        halka stop                          Save the state and turn it off
        halka status                        Show whether it runs and how much memory it uses

        Apps
        halka install <file.apk> ...        Install apps
        halka apps [all]                    List installed apps
        halka open|close|clear|uninstall <app>
        halka url <address>                 Open a web address

        SIM and connections
        halka sms <number> <text>           Receive an SMS on the device (simulated)
        halka call|hangup <number>          Receive or end a call (simulated)
        halka network <full|5g|4g|3g|edge|2g|off>
        halka signal <0-4>                  Set the signal bars
        halka wifi|data|bluetooth|airplane <on|off>

        Device
        halka gps <latitude> <longitude>
        halka battery <0-100> [charging|unplugged]
        halka rotate <auto|portrait|landscape>
        halka dark <on|off>
        halka brightness <0-100>
        halka font <0.5-2>
        halka setting <list|get|set|reset> <system|secure|global> [name] [value]

        Touch and keys
        halka tap <x> <y>
        halka swipe <x1> <y1> <x2> <y2> [ms]
        halka type <text>
        halka key <back|home|recents|power|volume-up|...>

        Files and screen
        halka push <file> [device folder]   Copy to the device (default: Download)
        halka pull <device file> [folder]
        halka screenshot [file.png]
        halka record <seconds> [file.mp4]   Record the screen, up to 180 seconds

        Direct access
        halka shell [command]               Android's own shell
        halka logcat [options]              Live system log
        halka adb <arguments>               Any adb command for this device
        halka console <command>             Any emulator console command

        Halka itself
        halka config [name] [value]         ram, cores, gpu, width, height, density, watchdog, quickboot
        halka update                        Update the Android engine to Google's newest stable
        halka version

        The SIM is simulated: calls and SMS never reach a real mobile operator.
        """;

    readonly EmulatorHost _host = new(paths);

    static HalkaException Usage(string text) => new("Usage: halka " + text);

    static double Num(string s, string usage) =>
        double.TryParse(s.TrimEnd(','), CultureInfo.InvariantCulture, out var d) ? d : throw Usage(usage);

    static int Whole(string s, string usage) => int.TryParse(s, out var n) ? n : throw Usage(usage);

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var command = args.Length == 0 ? "help" : args[0].ToLowerInvariant();
        var a = args.Skip(1).ToArray();
        switch (command)
        {
            case "help" or "-h" or "--help": output.WriteLine(Help); return 0;
            case "version" or "-v" or "--version":
                output.WriteLine("halka " + Assembly.GetExecutingAssembly().GetName().Version!.ToString(3)); return 0;
            case "setup": return await SetupAsync(ct);
            case "update": return await UpdateAsync(ct);
            case "doctor": return await DoctorAsync(ct);
            case "start": return await StartAsync(a, ct);
            case "stop":
                await _host.StopAsync(ct); output.WriteLine("Stopped."); return 0;
            case "status": return await StatusAsync(ct);
            case "install":
                if (a.Length == 0) throw Usage("install <file.apk> ...");
                foreach (var f in a) { output.WriteLine($"Installing {Path.GetFileName(f)} ..."); await _host.InstallApkAsync(f, ct); output.WriteLine("Installed."); }
                return 0;
            case "sms":
                if (a.Length < 2) throw Usage("sms <number> <text>");
                return await Send(ct, ConsoleCommands.Sms(a[0], string.Join(' ', a.Skip(1))));
            case "call":
                if (a.Length != 1) throw Usage("call <number>");
                return await Send(ct, ConsoleCommands.Call(a[0]));
            case "hangup":
                if (a.Length != 1) throw Usage("hangup <number>");
                return await Send(ct, ConsoleCommands.HangUp(a[0]));
            case "network":
                if (a.Length != 1) throw Usage("network <full|5g|4g|3g|edge|2g|off>");
                return await Send(ct, ConsoleCommands.Network(a[0]));
            case "signal":
                if (a.Length != 1) throw Usage("signal <0-4>");
                return await Send(ct, ConsoleCommands.Signal(Whole(a[0], "signal <0-4>")));
            case "gps":
                const string gps = "gps <latitude> <longitude>   e.g. halka gps 23.8103 90.4125";
                if (a.Length != 2) throw Usage(gps);
                return await Send(ct, ConsoleCommands.Gps(Num(a[0], gps), Num(a[1], gps)));
            case "battery":
                const string bat = "battery <0-100> [charging|unplugged]";
                if (a.Length is 0 or > 2 || (a.Length == 2 && a[1] is not ("charging" or "unplugged"))) throw Usage(bat);
                return await Send(ct, ConsoleCommands.Battery(Whole(a[0].TrimEnd('%'), bat), a.Length == 2 ? a[1] == "charging" : null));
            case "screenshot":
                output.WriteLine("Saved: " + await _host.ScreenshotAsync(a.FirstOrDefault(), ct)); return 0;
            case "record":
                const string rec = "record <seconds> [file.mp4]";
                if (a.Length is 0 or > 2) throw Usage(rec);
                output.WriteLine("Recording ...");
                output.WriteLine("Saved: " + await _host.RecordAsync(Whole(a[0], rec), a.ElementAtOrDefault(1), ct)); return 0;
            case "config": return Config(a);
            case "apps": return await Print(DeviceCommands.Apps(a.Contains("all")), ct, t => string.Join('\n', t.Split('\n').Select(l => l.Trim().Replace("package:", "")).Order()));
            case "open": return await Shell(DeviceCommands.Open(One(a, "open <app>")), ct);
            case "close": return await Shell(DeviceCommands.Close(One(a, "close <app>")), ct);
            case "clear": return await Shell(DeviceCommands.Clear(One(a, "clear <app>")), ct);
            case "uninstall": return await Shell(DeviceCommands.Uninstall(One(a, "uninstall <app>")), ct);
            case "url": return await Shell(DeviceCommands.Url(One(a, "url <address>")), ct);
            case "wifi": return await Shell(DeviceCommands.Wifi(One(a, "wifi <on|off>")), ct);
            case "data": return await Shell(DeviceCommands.Data(One(a, "data <on|off>")), ct);
            case "bluetooth": return await Shell(DeviceCommands.Bluetooth(One(a, "bluetooth <on|off>")), ct);
            case "airplane": return await Shell(DeviceCommands.Airplane(One(a, "airplane <on|off>")), ct);
            case "dark": return await Shell(DeviceCommands.Dark(One(a, "dark <on|off>")), ct);
            case "brightness": return await Shell(DeviceCommands.Brightness(One(a, "brightness <0-100>")), ct);
            case "font": return await Shell(DeviceCommands.FontSize(One(a, "font <0.5-2>")), ct);
            case "rotate": return await Shell(DeviceCommands.Rotate(One(a, "rotate <auto|portrait|landscape>")), ct);
            case "key": return await Shell(DeviceCommands.Key(One(a, "key <name>")), ct);
            case "type": return await Shell(DeviceCommands.Text(string.Join(' ', a)), ct);
            case "tap":
                if (a.Length != 2) throw Usage("tap <x> <y>");
                return await Shell(DeviceCommands.Tap(a[0], a[1]), ct);
            case "swipe":
                if (a.Length is not (4 or 5)) throw Usage("swipe <x1> <y1> <x2> <y2> [ms]");
                return await Shell(DeviceCommands.Swipe(a[0], a[1], a[2], a[3], a.ElementAtOrDefault(4) ?? "300"), ct);
            case "setting":
                return a.FirstOrDefault() is "list" or "get" ? await Print(DeviceCommands.Setting(a), ct) : await Shell(DeviceCommands.Setting(a), ct);
            case "push":
                if (a.Length is 0 or > 2) throw Usage("push <file> [device folder]");
                if (!File.Exists(a[0]) && !Directory.Exists(a[0])) throw new HalkaException($"File not found: {a[0]}");
                return await _host.AttachAdbAsync(["push", Path.GetFullPath(a[0]), a.ElementAtOrDefault(1) ?? "/sdcard/Download/"], ct);
            case "pull":
                if (a.Length is 0 or > 2) throw Usage("pull <device file> [folder]");
                return await _host.AttachAdbAsync(["pull", a[0], Path.GetFullPath(a.ElementAtOrDefault(1) ?? ".")], ct);
            case "shell": return await _host.AttachAdbAsync(["shell", .. a], ct);
            case "logcat": return await _host.AttachAdbAsync(["logcat", .. a], ct);
            case "adb":
                if (a.Length == 0) throw Usage("adb <arguments>");
                return await _host.AttachAdbAsync(a, ct);
            case "console":
                if (a.Length == 0) throw Usage("console <command>   e.g. halka console help");
                output.WriteLine(await _host.ConsoleQueryAsync(string.Join(' ', a), ct)); return 0;
            default: throw new HalkaException($"Unknown command '{command}'. Run: halka help");
        }
    }

    static string One(string[] a, string usage) => a.Length == 1 ? a[0] : throw Usage(usage);

    async Task<int> Shell(string line, CancellationToken ct)
    {
        await _host.ShellAsync(line, ct);
        output.WriteLine("Done.");
        return 0;
    }

    async Task<int> Print(string line, CancellationToken ct, Func<string, string>? shape = null)
    {
        var text = await _host.ShellAsync(line, ct);
        output.WriteLine(shape is null ? text : shape(text));
        return 0;
    }

    async Task<int> Send(CancellationToken ct, params string[] commands)
    {
        await _host.ConsoleAsync(ct, commands);
        output.WriteLine("Done.");
        return 0;
    }

    int Config(string[] a)
    {
        var c = HalkaConfig.Load(paths);
        if (a.Length == 0) { foreach (var k in HalkaConfig.Keys) output.WriteLine($"{k,-10} {c.Get(k)}"); return 0; }
        if (a.Length == 1) { output.WriteLine(c.Get(a[0])); return 0; }
        c = c.With(a[0], a[1]);
        c.Save(paths);
        output.WriteLine($"{a[0]} = {c.Get(a[0])}  (takes effect the next time you start)");
        return 0;
    }

    static HttpClient NewHttp() => new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Shows Google's license and returns the config only once the person has typed "yes".</summary>
    async Task<HalkaConfig?> AskLicenseAsync(SdkManager sdk, CancellationToken ct)
    {
        var config = HalkaConfig.Load(paths);
        var text = await sdk.FetchLicenseAsync(ct);
        var hash = SdkCatalog.LicenseHash(text);
        if (config.AcceptedLicense == hash) return config;
        output.WriteLine(text);
        output.WriteLine();
        output.WriteLine($"Also at {SdkCatalog.TermsUrl}");
        output.Write("Do you accept the Android SDK license above? Type yes to accept: ");
        output.Flush();
        if (!string.Equals(input.ReadLine()?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
        {
            output.WriteLine("Not accepted. Nothing was downloaded.");
            return null;
        }
        config = config with { AcceptedLicense = hash };
        config.Save(paths);
        return config;
    }

    public async Task<int> SetupAsync(CancellationToken ct)
    {
        using var http = NewHttp();
        var sdk = new SdkManager(paths, http);
        if (paths.IsInstalled) { output.WriteLine("Already set up. Run: halka start"); return 0; }
        var missing = sdk.Missing(await sdk.SetupPackagesAsync(ct));
        output.WriteLine($"This downloads {missing.Sum(p => p.Size) / 1e6:0} MB from Google into {paths.Sdk}");
        if (await AskLicenseAsync(sdk, ct) is not { } config) return 1;
        await sdk.InstallAsync(missing, config, new LineProgress(output), ct);
        output.WriteLine("\nReady. Run: halka start");
        return 0;
    }

    async Task<int> UpdateAsync(CancellationToken ct)
    {
        using var http = NewHttp();
        var sdk = new SdkManager(paths, http);
        var newer = sdk.Missing(await sdk.LatestAsync(ct));
        if (newer.Length == 0) { output.WriteLine("The Android engine is up to date."); return 0; }
        foreach (var p in newer) output.WriteLine($"{p.Part}: {sdk.Installed().GetValueOrDefault(p.Part.ToString(), "none")} -> {p.Version}  ({p.Size / 1e6:0} MB)");
        if (_host.Current() is not null) throw new HalkaException("Stop the emulator before updating: halka stop");
        if (await AskLicenseAsync(sdk, ct) is not { } config) return 1;
        await sdk.InstallAsync(newer, config, new LineProgress(output), ct);
        output.WriteLine("\nUpdated.");
        return 0;
    }

    async Task<int> DoctorAsync(CancellationToken ct)
    {
        var checks = await Doctor.RunAsync(paths, HalkaConfig.Load(paths), ct);
        foreach (var c in checks)
        {
            output.WriteLine($"[{(c.Ok ? "ok" : "!!")}] {c.Name}: {c.Detail}");
            if (!c.Ok && c.Fix is not null) output.WriteLine("     " + c.Fix);
        }
        return checks.All(c => c.Ok) ? 0 : 1;
    }

    async Task<int> StartAsync(string[] a, CancellationToken ct)
    {
        if (a.FirstOrDefault(x => x is not ("--watch" or "--window")) is { } bad) throw new HalkaException($"Unknown option {bad}");
        var config = HalkaConfig.Load(paths);
        var hidden = !a.Contains("--window");
        var t = System.Diagnostics.Stopwatch.StartNew();
        var run = _host.Start(config, hidden);
        output.WriteLine("Starting Android ...");
        await _host.WaitBootAsync(run, WatchdogPolicy.BootLimit, ct);
        output.WriteLine($"Ready in {t.Elapsed.TotalSeconds:0} s. adb device: {run.Serial}");
        if (!a.Contains("--watch")) return 0;
        output.WriteLine("Watching. Press Ctrl+C to stop watching; Android keeps running.");
        var gaveUp = false;
        try
        {
            await _host.WatchAsync(config, hidden, x =>
            {
                gaveUp = x == WatchdogAction.GiveUp;
                output.WriteLine($"{DateTime.Now:HH:mm:ss} " + (gaveUp
                    ? "It keeps failing, giving up. Try: halka config gpu auto" : "Not responding, restarted."));
            }, ct);
        }
        catch (OperationCanceledException) { }
        return gaveUp ? 1 : 0;
    }

    async Task<int> StatusAsync(CancellationToken ct)
    {
        var state = await _host.StateAsync(ct);
        output.WriteLine(state switch
        {
            EmulatorState.Stopped => "Stopped", EmulatorState.Booting => "Starting",
            EmulatorState.Running => "Running", _ => "Not responding",
        });
        if (_host.Current() is { } r)
            output.WriteLine($"Device {r.Serial}, memory {_host.MemoryBytes() / 1073741824.0:0.0} GB, up {DateTimeOffset.UtcNow - r.StartedAt:hh\\:mm\\:ss}");
        return state == EmulatorState.Running ? 0 : 3;
    }

    sealed class LineProgress(TextWriter output) : IProgress<SetupProgress>
    {
        string _last = "";
        public void Report(SetupProgress p)
        {
            if (p.Stage == SetupStage.Done) return;
            var line = $"{p.Part} {p.Stage.ToString().ToLowerInvariant()} {(p.Total > 0 ? 100 * p.Done / p.Total : 0)}%";
            if (line == _last) return;
            _last = line;
            output.Write("\r" + line.PadRight(48));
        }
    }
}
