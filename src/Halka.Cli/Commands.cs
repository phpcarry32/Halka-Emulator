// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Globalization;
using System.Reflection;
using Halka.Core;

namespace Halka.Cli;

public sealed class Commands(HalkaPaths root, TextReader input, TextWriter output)
{
    public const string Help = """
        Halka Emulator - a light Android emulator you can run from the terminal

        halka setup                         Download Android 17 with Google Play (once)
        halka setup --android 14            ... or any other version Google offers
                                              --type play|google|light
        halka images [all]                  List the Android versions you can choose
                                              all       betas and special builds too
        halka images install <version>      Download one more version
        halka images remove <id>            Free the space again
        halka doctor                        Check that this computer is ready
        halka start [--window] [--watch]    Start Android and wait until it is ready
                                              --window  also show the engine's own window
                                              --watch   stay open and restart it if it hangs
                                              --all     start every device
        halka stop [--all]                  Save the state and turn it off
        halka status                        Show whether it runs and how much memory it uses
                                            (exit code 0 while it runs, otherwise 3)

        Many devices
        halka devices                       List all devices
        halka new [name]                    Create an empty device
                                              --android 16             with that Android version
                                              --type play|google|light
        halka clone <device> [name]         Copy a device with its apps and data
        halka clone <device> --count 10     Make many copies at once
        halka reset <device>                Erase its apps and data
        halka delete <device> ...           Remove devices for good
        halka -d <device> <command>         Use any command below on that device
        halka -d all <command>              Use it on every running device

        Apps
        halka install <file> ...            Install .apk, .apks, .xapk or .apkm
        halka apps [all]                    List installed apps
        halka open|close|clear|uninstall <app>
        halka url <address>                 Open a web address

        SIM and connections
        halka sms <number> <text>           Receive an SMS on the device (simulated)
        halka call|hangup <number>          Receive or end a call (simulated)
        halka network <full|5g|4g|3g|edge|2g|off>
        halka signal <0-4>                  Set the signal bars
        halka proxy                         Show the proxy of this device
        halka proxy <proxy|off>             host:port, host:port:user:password or socks5://user:password@host:port
                                              The time zone follows the proxy and Chrome's WebRTC cannot go around it.
                                              Add --keep-timezone or --allow-webrtc to leave either alone.
        halka dns                           Show the DNS of this device
        halka dns <name|off>                Choose the DNS (Android 9 or newer): adguard,
                                              adguard-family, cloudflare, google, quad9 or a server
                                              of your own such as abc123.d.adguard-dns.com
        halka route <file.gpx> [km/h]       Move along a GPX track
        halka wifi|data|bluetooth|airplane <on|off>

        Device
        halka gps <latitude> <longitude>
        halka battery <0-100> [charging|unplugged]
        halka rotate <auto|portrait|landscape>
        halka dark <on|off>
        halka brightness <0-100>
        halka font <0.5-2>
        halka volume <0-100>
        halka timezone <Asia/Dhaka>
        halka fingerprint [1-10]            Touch the test fingerprint sensor
        halka picture-test                  Check how pictures travel from Android to the window
        halka snapshot <list|save|load|delete> [name]
        halka setting <list|get|set|reset> <system|secure|global> [name] [value]

        Touch and keys
        halka tap <x> <y>
        halka swipe <x1> <y1> <x2> <y2> [ms]
        halka type <text>
        halka macro <list|play|delete> [name] [times]
                                            Macros are recorded in the Halka window
        halka keymap [set <key> <x> <y> | remove <key>]
                                            Put a key on a spot, from 0 to 1: set W 0.5 0.9
        halka key <back|home|recents|power|volume-up|...>

        Files and screen
        halka push <file> [device folder]   Copy to the device (default: Download)
        halka pull <device file> [folder]
        halka screenshot [file.png]
        halka record <seconds> [file.mp4]   Record the screen, up to 180 seconds

        Direct access
        halka shell [command]               Android's own shell
        halka logcat [options]              Live system log
        halka logs                          The engine's own log
        halka adb <arguments>               Any adb command for this device
        halka console <command>             Any emulator console command

        Halka itself
        halka config [name] [value]         ram, cores, gpu, width, height, density, watchdog, quickboot
                                              gpu host                  the GPU of this computer
                                              gpu host-no-vulkan        the same, if Chrome stays black
                                              gpu swiftshader_indirect  without GPU, slow
                                              gpu auto                  the engine chooses
        halka usage [on|off]                Whether the app window counts this Halka once a day
        halka report [what went wrong]      A link that opens a bug report with the details filled in
        halka update                        Update the Android engine to Google's newest stable
        halka update app                    Update Halka itself
        halka version

        The SIM is simulated: calls and SMS never reach a real mobile operator.
        """;

    readonly HalkaPaths home = root;
    readonly DeviceManager _devices = new(root);
    HalkaPaths paths = root;
    EmulatorHost _host = new(root);

    void Use(string device)
    {
        paths = _devices.Need(device);
        _host = new EmulatorHost(paths);
    }

    List<string> Running() => _devices.Running();

    static HalkaException Usage(string text) => new("Usage: halka " + text);

    static double Num(string s, string usage) =>
        double.TryParse(s.TrimEnd(','), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw Usage(usage);

    static int Whole(string s, string usage) => int.TryParse(s, out var n) ? n : throw Usage(usage);

    /// <summary>How to call this device in the terminal, so that the advice does not start another one.</summary>
    string Me => paths.Device == HalkaPaths.DefaultDevice ? "halka" : $"halka -d {paths.Device}";

    /// <summary>What to tell the person, or null when it is a fault in Halka itself.</summary>
    public static string? Explain(Exception e) => e switch
    {
        Grpc.Core.RpcException => "The emulator stopped answering. Try: halka status",
        InvalidDataException => "The file is damaged, or is not what its name says.",
        HalkaException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception => e.Message,
        _ => null,
    };

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        if (args.FirstOrDefault() is not ("-d" or "--device")) return await RunOneAsync(args, ct);
        if (args.Length < 3) throw Usage("-d <device|all> <command>");
        if (!args[1].Equals("all", StringComparison.OrdinalIgnoreCase)) { Use(args[1]); return await RunOneAsync(args[2..], ct); }

        var command = args[2].ToLowerInvariant();
        if (command == "start") throw new HalkaException("To start every device use: halka start --all");
        if (command == "screenshot" && args.Length > 3) throw new HalkaException("Leave out the file name: every device would write to the same file.");
        if (command == "macro" && args.ElementAtOrDefault(3) != "play") throw new HalkaException("Macros belong to all devices already. Leave out: -d all");
        if (command is not ("install" or "sms" or "call" or "hangup" or "network" or "signal" or "gps" or "battery" or "screenshot" or "stop" or "status"
            or "open" or "close" or "clear" or "uninstall" or "url" or "wifi" or "data" or "bluetooth" or "airplane" or "dark" or "brightness" or "font"
            or "rotate" or "key" or "type" or "tap" or "swipe" or "setting" or "volume" or "proxy" or "dns" or "timezone" or "macro" or "apps" or "push" or "snapshot" or "fingerprint"))
            throw new HalkaException($"'{args[2]}' cannot be used with all devices at once.");
        var running = Running();
        if (running.Count == 0) throw new HalkaException("No device is running.");
        var worst = 0;
        foreach (var d in running)
        {
            output.WriteLine($"[{d}]");
            Use(d);
            // One failing device must not stop the others.
            try { worst = Math.Max(worst, await RunOneAsync(args[2..], ct)); }
            catch (Exception e) when (Explain(e) is { } why) { output.WriteLine("Error: " + why); worst = Math.Max(worst, 1); }
        }
        return worst;
    }

    async Task<int> RunOneAsync(string[] args, CancellationToken ct)
    {
        var command = args.Length == 0 ? "help" : args[0].ToLowerInvariant();
        var a = args.Skip(1).ToArray();
        if (command is "install" or "push" or "pull" or "screenshot" or "record" or "route" && a.Any(string.IsNullOrWhiteSpace)) throw new HalkaException("A file name is empty.");
        switch (command)
        {
            case "version" or "devices" or "doctor" or "status" or "logs" or "picture-test" when a.Length > 0: throw Usage(command);
            case "help" or "-h" or "--help": output.WriteLine(Help); return 0;
            case "version" or "-v" or "--version":
                output.WriteLine("halka " + Assembly.GetExecutingAssembly().GetName().Version!.ToString(3)); output.WriteLine(Credit.Text); return 0;
            case "setup": return await SetupAsync(a, ct);
            case "images": return await ImagesAsync(a, ct);
            case "devices": return Devices();
            case "new":
                var (rest, version, type) = Wish(a);
                if (rest.Length > 1) throw Usage("new [name] [--android <version>] [--type <play|google|light>]");
                var image = version is null && type is null ? AndroidImage.Recommended : (await PickAsync(version, type, ct)).Id;
                var created = _devices.Create(rest.FirstOrDefault(), image);
                output.WriteLine($"Created '{created}' with {AndroidImage.TitleOf(image)}. {(paths.HasImage(image) ? "Start it" : "Download that version")} with: halka -d {created} {(paths.HasImage(image) ? "start" : "setup")}");
                return 0;
            case "clone": return Clone(a, ct);
            case "delete":
                if (a.Length == 0) throw Usage("delete <device> ...");
                // A mistyped name must not leave the job half done.
                foreach (var d in a) _devices.Need(d);
                foreach (var d in a) { _devices.Delete(d); output.WriteLine($"Deleted '{d}'."); }
                return 0;
            case "reset":
                _devices.Reset(a.Length == 1 ? a[0] : throw Usage("reset <device>")); output.WriteLine("Apps and data were erased."); return 0;
            case "update" when a is ["app"]:
                if (Machine.IsStoreCopy) { output.WriteLine("The Microsoft Store keeps this copy up to date."); return 0; }
                var app = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "HalkaEmulator.exe" : "HalkaEmulator");
                if (!File.Exists(app)) throw new HalkaException("Only an installed Halka can update itself.");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app, "--update") { UseShellExecute = true });
                output.WriteLine("Halka updates itself in the background. Check with: halka version"); return 0;
            case "update" when a.Length > 0: throw Usage("update [app]");
            case "update": return await UpdateAsync(ct);
            case "doctor": return await DoctorAsync(ct);
            case "start": return await StartAsync(a, ct);
            case "stop":
                if (a.Length > 0 && a is not ["--all"]) throw Usage("stop [--all]");
                if (a.Length > 0)
                {
                    await Task.WhenAll(Running().Select(d => new EmulatorHost(home.For(d)).StopAsync(ct)));
                    output.WriteLine("All devices are stopped."); return 0;
                }
                // Nothing to stop, and before the first start not even a folder to look in.
                if (!_host.WasStopped) await _host.StopAsync(ct);
                output.WriteLine("Stopped."); return 0;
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
                if (a.Length > 1) throw Usage("screenshot [file.png]");
                output.WriteLine("Saved: " + await _host.ScreenshotAsync(a.FirstOrDefault(), ct)); return 0;
            case "record":
                const string rec = "record <seconds> [file.mp4]";
                if (a.Length is 0 or > 2) throw Usage(rec);
                var seconds = Whole(a[0], rec);
                output.WriteLine("Recording ...");
                output.WriteLine("Saved: " + await _host.RecordAsync(seconds, a.ElementAtOrDefault(1), ct)); return 0;
            case "config": return Config(a);
            case "report":
                output.WriteLine(ProblemReport.Link(Assembly.GetExecutingAssembly().GetName().Version!.ToString(3), HalkaConfig.Load(paths), string.Join(' ', a)));
                return 0;
            case "usage":
                var count = new UsageCount(paths, new HttpClient());
                if (a.Length > 0) count.Allow(a is ["on"] || (a is ["off"] ? false : throw Usage("usage [on|off]")));
                output.WriteLine(count.Allowed == true ? "on: the app window sends the Halka, system and Android versions once a day" : "off: nothing is sent");
                return 0;
            case "apps" when a.Length > 0 && a is not ["all"]: throw Usage("apps [all]");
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
            case "volume": return await Shell(DeviceCommands.Volume(One(a, "volume <0-100>")), ct);
            case "dns": return await DnsAsync(a, ct);
            case "proxy": return await ProxyAsync(a, ct);
            case "proxy-relay": await new ProxyControl(_host).ServeAsync(ct); return 0; // started by Halka itself
            case "timezone": return await Shell(DeviceCommands.TimeZone(One(a, "timezone <Asia/Dhaka>")), ct);
            case "picture-test":
                var on = _host.Current() ?? throw new HalkaException("The emulator is not running. Run: halka start");
                var shown = on.ScreenOr(HalkaConfig.Load(paths));
                using (var eye = new ScreenClient(on.GrpcPort, Discovery.Token(paths, on.GrpcPort)))
                    output.WriteLine(await eye.TestAsync(shown.Width / 2, shown.Height / 2, ct));
                return 0;
            case "snapshot":
                if (a.Length is 0 or > 2 || (a[0] == "list" && a.Length > 1)) throw Usage("snapshot <list|save|load|delete> [name]");
                output.WriteLine(await _host.SnapshotAsync(a[0], a.ElementAtOrDefault(1), ct) is { Length: > 0 } t ? t : "Done."); return 0;
            case "fingerprint":
                var finger = a.Length == 0 ? 1 : Whole(One(a, "fingerprint [1-10]"), "fingerprint [1-10]");
                if (finger is < 1 or > 10) throw Usage("fingerprint [1-10]");
                await _host.ConsoleAsync(ct, ConsoleCommands.Finger(finger, true)); await Task.Delay(300, ct);
                return await Send(ct, ConsoleCommands.Finger(finger, false));
            case "route":
                const string route = "route <file.gpx> [km/h]";
                if (a.Length is 0 or > 2) throw Usage(route);
                if (!File.Exists(a[0])) throw new HalkaException($"File not found: {a[0]}");
                var points = GpsRoute.Read(await File.ReadAllTextAsync(a[0], ct), a.Length == 2 ? Num(a[1], route) : 40);
                output.WriteLine($"Moving along the route for {TimeSpan.FromSeconds(points.Count):hh\\:mm\\:ss}. Press Ctrl+C to stop.");
                foreach (var (lat, lon) in points) { await _host.ConsoleAsync(ct, ConsoleCommands.Gps(lat, lon)); await Task.Delay(1000, ct); }
                return 0;
            case "macro": return await MacroAsync(a, ct);
            case "keymap": return KeyMapping(a);
            case "logs": output.WriteLine(_host.LogTail(200) is { Length: > 0 } log ? log : "The log is empty."); return 0;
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
                var pushed = await _host.AttachAdbAsync(["push", Path.GetFullPath(a[0]), a.ElementAtOrDefault(1) ?? "/sdcard/Download/"], ct);
                await _host.FlushAsync(ct);
                return pushed;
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
        if (a.Length > 2) throw Usage("config [name] [value]");
        var c = HalkaConfig.Load(paths);
        if (a.Length == 0) { foreach (var k in HalkaConfig.Keys) output.WriteLine($"{k,-10} {c.Get(k)}"); return 0; }
        if (a.Length == 1) { output.WriteLine(c.Get(a[0])); return 0; }
        c = HalkaConfig.Change(paths, now => now.With(a[0], a[1]));
        output.WriteLine($"{a[0]} = {c.Get(a[0])}  (takes effect the next time you start)");
        return 0;
    }

    async Task<int> DnsAsync(string[] a, CancellationToken ct)
    {
        if (a.Length > 1) throw Usage("dns [<name>|off]");
        if (a.Length == 0) { output.WriteLine(DnsControl.TitleOf(await new DnsControl(_host).GetAsync(ct))); return 0; }
        var now = await new DnsControl(_host).SetAsync(a[0], ct);
        output.WriteLine($"{DnsControl.TitleOf(DnsControl.Parse(a[0]))}. {(now ? "It is in use now." : "It is used when this device starts.")}");
        return 0;
    }

    async Task<int> ProxyAsync(string[] a, CancellationToken ct)
    {
        const string usage = "proxy [<proxy>|off] [--keep-timezone] [--allow-webrtc]";
        var options = a.Where(x => x.StartsWith("--")).ToList();
        var rest = a.Except(options).ToList();
        if (rest.Count > 1 || (rest.Count == 0 && options.Count > 0) || options.Except(["--keep-timezone", "--allow-webrtc"]).Any()) throw Usage(usage);
        var control = new ProxyControl(_host);
        if (rest.Count == 0)
        {
            var c = HalkaConfig.Load(_host.Paths);
            output.WriteLine(c.Proxy is null ? "No proxy" : $"{ProxySpec.Parse(c.Proxy).Shown}  (time zone {(c.ProxyTimeZone ? "follows it" : "is kept")}, WebRTC {(c.ProxyWebRtc ? "is protected" : "is open")})");
            return 0;
        }
        var off = rest[0] == "off";
        var exit = await control.SetAsync(off ? null : rest[0], !options.Contains("--keep-timezone"), !options.Contains("--allow-webrtc"), ct);
        output.WriteLine(off ? "The proxy is off." : exit is null ? "Saved. It is used when this device starts."
            : $"Connected: {exit.Ip}, {exit.Place}, {exit.TimeZone}");
        return 0;
    }

    static HttpClient NewHttp() => new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Shows Google's license and returns true only once the person has typed "yes".</summary>
    async Task<bool> AskLicenseAsync(SdkManager sdk, CancellationToken ct)
    {
        var text = await sdk.FetchLicenseAsync(ct);
        var hash = SdkCatalog.LicenseHash(text);
        if (sdk.AcceptedLicense == hash) return true;
        output.WriteLine(text);
        output.WriteLine();
        output.WriteLine($"Also at {SdkCatalog.TermsUrl}");
        output.Write("Do you accept the Android SDK license above? Type yes to accept: ");
        output.Flush();
        // On its own thread, or Ctrl+C would not end the question on a Mac.
        if (!string.Equals((await Task.Run(input.ReadLine, ct).WaitAsync(ct))?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
        {
            output.WriteLine("Not accepted. Nothing was downloaded.");
            return false;
        }
        sdk.AcceptedLicense = hash;
        return true;
    }

    /// <summary>Takes --android and --type out of the arguments.</summary>
    static (string[] Names, string? Version, string? Type) Wish(string[] a)
    {
        var rest = a.ToList();
        string? Take(string option)
        {
            var i = rest.IndexOf(option);
            if (i < 0) return null;
            if (i + 1 >= rest.Count) throw new HalkaException($"{option} needs a value.");
            var v = rest[i + 1];
            rest.RemoveRange(i, 2);
            return v;
        }
        var (version, type) = (Take("--android"), Take("--type"));
        return rest.FirstOrDefault(x => x.StartsWith("--")) is { } bad ? throw new HalkaException($"Unknown option {bad}") : ([.. rest], version, type);
    }

    async Task<AndroidImage> PickAsync(string? version, string? type, CancellationToken ct)
    {
        using var http = NewHttp();
        return AndroidImage.Find(await new SdkManager(paths, http).ImagesAsync(ct), version, type);
    }

    async Task<int> SetupAsync(string[] a, CancellationToken ct)
    {
        const string usage = "setup [--android <version>] [--type <play|google|light>]";
        var (rest, version, type) = Wish(a);
        if (rest.Length > 0) throw Usage(usage);
        var current = HalkaConfig.Load(paths).Image!;
        if (version is null && type is null && paths.HasImage(current)) { output.WriteLine($"{AndroidImage.TitleOf(current)} is ready. Run: {Me} start"); return 0; }
        var image = await PickAsync(version ?? (type is null ? current : null), type, ct);
        _devices.SetImage(paths.Device, image.Id);
        var code = await DownloadAsync(image, $"Ready. Run: {Me} start", ct);
        // After a no the device stays as it was, or it could not start any more.
        if (code != 0) _devices.SetImage(paths.Device, current);
        return code;
    }

    async Task<int> DownloadAsync(AndroidImage image, string done, CancellationToken ct)
    {
        using var http = NewHttp();
        var sdk = new SdkManager(paths, http);
        var missing = await sdk.SetupPackagesAsync(image, ct);
        if (missing.Length > 0)
        {
            output.WriteLine($"{image.Title} ({image.Detail})");
            output.WriteLine($"This downloads {AndroidImage.Megabytes(missing.Sum(p => p.Size))} from Google into {paths.Sdk}");
            if (!await AskLicenseAsync(sdk, ct)) return 1;
            await sdk.InstallAsync(missing, new LineProgress(output), ct);
            output.WriteLine();
        }
        output.WriteLine(done);
        return 0;
    }

    async Task<int> ImagesAsync(string[] a, CancellationToken ct)
    {
        const string usage = "images [all | install <version> [--type <play|google|light>] | remove <id>]";
        var (rest, version, type) = Wish(a);
        using var http = NewHttp();
        var sdk = new SdkManager(paths, http);
        switch (rest.FirstOrDefault())
        {
            case null or "all" when rest.Length <= 1 && version is null && type is null:
                var have = sdk.InstalledImages();
                var images = await sdk.ImagesAsync(ct);
                // Test builds, extension levels and 16 KB pages only clutter the list for most people.
                if (rest.Length == 0) images = [.. images.Where(i => have.Contains(i.Id) || !(AndroidImage.IsBeta(i.Id) || AndroidImage.HasLargePages(i.Id) || i.Id.Contains("-ext")))];
                output.WriteLine($"{"ANDROID",-38}{"DOWNLOAD",-10}{"",-11}ID");
                foreach (var i in images)
                    output.WriteLine($"{i.Title,-38}{i.Size,-10}{(have.Contains(i.Id) ? "installed" : ""),-11}{i.Id}");
                if (rest.Length == 0) output.WriteLine("\nBetas and special builds too: halka images all");
                return 0;
            case "install" when rest.Length == (version is null ? 2 : 1):
                var image = await PickAsync(version ?? rest[1], type, ct);
                return await DownloadAsync(image, $"{image.Title} is installed. Use it with: halka new --android {AndroidImage.ApiOf(image.Id)} --type {AndroidImage.TypeOf(image.Id)}", ct);
            case "remove" when rest.Length == 2: sdk.RemoveImage(rest[1]); output.WriteLine("Removed."); return 0;
            default: throw Usage(usage);
        }
    }

    async Task<int> UpdateAsync(CancellationToken ct)
    {
        using var http = NewHttp();
        var sdk = new SdkManager(paths, http);
        var newer = sdk.Missing(await sdk.LatestAsync(ct));
        if (newer.Length == 0) { output.WriteLine("The Android engine is up to date."); return 0; }
        foreach (var p in newer) output.WriteLine($"{p.Title}: {sdk.Installed().GetValueOrDefault(p.Key, "none")} -> {p.Version}  ({p.Size / 1e6:0} MB)");
        if (!await AskLicenseAsync(sdk, ct)) return 1;
        await sdk.InstallAsync(newer, new LineProgress(output), ct);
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
        if (a.FirstOrDefault(x => x is not ("--watch" or "--window" or "--all")) is { } bad) throw new HalkaException($"Unknown option {bad}");
        if (a.Contains("--all") && a.Contains("--watch")) throw new HalkaException("--watch works for one device at a time: halka -d <device> start --watch");
        if (a.Contains("--all")) return await StartAllAsync(!a.Contains("--window"), ct);
        var config = HalkaConfig.Load(paths);
        var hidden = !a.Contains("--window");
        var t = System.Diagnostics.Stopwatch.StartNew();
        var run = _host.Start(config, hidden);
        output.WriteLine("Starting Android ...");
        await _host.WaitBootAsync(run, WatchdogPolicy.BootLimit, ct);
        output.WriteLine($"Ready in {t.Elapsed.TotalSeconds:0} s. adb device: {run.Serial}");
        if (_host.Trouble is { } trouble) output.WriteLine(trouble);
        if (!a.Contains("--watch")) return 0;
        output.WriteLine("Watching. Press Ctrl+C to stop watching; Android keeps running.");
        var gaveUp = false;
        try
        {
            await _host.WatchAsync(hidden, x =>
            {
                gaveUp = x == WatchdogAction.GiveUp;
                output.WriteLine($"{DateTime.Now:HH:mm:ss} " + (gaveUp
                    ? "It keeps failing, giving up. Try: halka config gpu auto" : "Not responding, restarted."));
            }, ct);
        }
        catch (OperationCanceledException) { }
        return gaveUp ? 1 : 0;
    }

    async Task<int> StartAllAsync(bool hidden, CancellationToken ct)
    {
        var started = new List<(string Name, EmulatorHost Host, RunInfo Run)>();
        var failed = 0;
        foreach (var d in _devices.List())
        {
            var host = new EmulatorHost(home.For(d));
            if (host.Current() is not null) { output.WriteLine($"{d}: already running"); continue; }
            try
            {
                started.Add((d, host, host.Start(HalkaConfig.Load(home.For(d)), hidden)));
                output.WriteLine($"{d}: starting");
                // Lets each one claim its memory before the next is weighed against what is left.
                await Task.Delay(4000, ct);
            }
            catch (HalkaException e) { output.WriteLine($"{d}: not started. {e.Message}"); failed = 1; }
        }
        await Task.WhenAll(started.Select(async s =>
        {
            try { await s.Host.WaitBootAsync(s.Run, WatchdogPolicy.BootLimit, ct); lock (output) { output.WriteLine($"{s.Name}: ready ({s.Run.Serial})"); if (s.Host.Trouble is { } p) output.WriteLine($"{s.Name}: {p}"); } }
            catch (HalkaException e) { lock (output) output.WriteLine($"{s.Name}: {e.Message}"); failed = 1; }
        }));
        return failed;
    }

    int Devices()
    {
        output.WriteLine($"{"NAME",-34}{"ANDROID",-38}{"STATE",-10}{"MEMORY",-10}ADB");
        foreach (var d in _devices.List())
        {
            var p = home.For(d);
            var h = new EmulatorHost(p);
            var r = h.Current();
            // One damaged file must not hide the other devices.
            string kind;
            try { kind = AndroidImage.TitleOf(HalkaConfig.Load(p).Image!); } catch (HalkaException) { kind = "settings damaged"; }
            output.WriteLine($"{d,-34}{kind,-38}{(r is null ? "stopped" : "running"),-10}"
                + $"{(r is null ? "-" : $"{h.MemoryBytes() / 1073741824.0:0.0} GB"),-10}{r?.Serial ?? "-"}");
        }
        return 0;
    }

    int Clone(string[] a, CancellationToken ct)
    {
        const string usage = "clone <device> [new name] [--count <1-500>]";
        var count = 1;
        var i = Array.IndexOf(a, "--count");
        if (i >= 0)
        {
            count = i + 1 < a.Length ? Whole(a[i + 1], usage) : throw Usage(usage);
            a = [.. a[..i], .. a[(i + 2)..]];
        }
        if (a.Length is 0 or > 2 || count is < 1 or > 500 || (a.Length == 2 && count > 1)) throw Usage(usage);
        for (var n = 0; n < count; n++) output.WriteLine($"Created '{_devices.Clone(a[0], a.ElementAtOrDefault(1), ct)}'.");
        return 0;
    }

    async Task<int> MacroAsync(string[] a, CancellationToken ct)
    {
        const string usage = "macro <list|play|delete> [name] [times]";
        var macros = new Macros(home);
        switch (a.FirstOrDefault())
        {
            case "list" when a.Length == 1: foreach (var m in macros.List()) output.WriteLine(m); return 0;
            case "delete" when a.Length == 2: macros.Delete(a[1]); output.WriteLine("Deleted."); return 0;
            case "play" when a.Length is 2 or 3:
                var events = macros.Load(a[1]);
                var times = a.Length == 3 ? Whole(a[2], usage) : 1;
                var run = _host.Current() ?? throw new HalkaException("The emulator is not running. Run: halka start");
                var c = run.ScreenOr(HalkaConfig.Load(paths));
                using (var screen = new ScreenClient(run.GrpcPort, Discovery.Token(paths, run.GrpcPort)))
                    await Macros.PlayAsync(events, times, async e =>
                    {
                        if (!e.NeedsPaste()) { await e.SendAsync(screen, c.Width, c.Height, ct); return; }
                        await screen.SetClipboardAsync(e.Text!, ct);
                        await _host.ShellAsync(DeviceCommands.Key("paste"), ct);
                    }, ct);
                output.WriteLine("Done.");
                return 0;
            default: throw Usage(usage + "   Record macros in the Halka window.");
        }
    }

    int KeyMapping(string[] a)
    {
        const string usage = "keymap [set <key> <x 0-1> <y 0-1> | remove <key>]";
        var map = new KeyMap(paths);
        switch (a.FirstOrDefault())
        {
            case null: foreach (var (k, v) in map.Load()) output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{k,-10}{v[0]:0.###} {v[1]:0.###}")); return 0;
            case "set" when a.Length == 4: map.Set(a[1], Num(a[2], usage), Num(a[3], usage)); output.WriteLine("Saved."); return 0;
            case "remove" when a.Length == 2: output.WriteLine(map.Remove(a[1]) ? "Removed." : "That key was not set."); return 0;
            default: throw Usage(usage);
        }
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
            var line = $"{p.Package.Title}: {p.Stage.ToString().ToLowerInvariant()} {(p.Total > 0 ? 100 * p.Done / p.Total : 0)}%";
            if (line == _last) return;
            _last = line;
            output.Write("\r" + line.PadRight(48));
        }
    }
}
