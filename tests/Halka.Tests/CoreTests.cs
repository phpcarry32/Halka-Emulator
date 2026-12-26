using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Halka.App;
using Halka.Cli;
using Halka.Core;

namespace Halka.Tests;

public sealed class TempHome : IDisposable
{
    public HalkaPaths Paths { get; } = new(Directory.CreateTempSubdirectory("halka with space ").FullName);
    public void Dispose() => Directory.Delete(Paths.Home, true);
}

public class ConfigTests
{
    [Theory]
    [InlineData(4, 4, 1536, 2)]
    [InlineData(16, 8, 2048, 4)]
    public void Defaults_follow_the_pc(int gb, int cpus, int ram, int cores)
    {
        var c = HalkaConfig.DefaultsFor((long)gb << 30, cpus);
        Assert.Equal((ram, cores), (c.RamMb, c.Cores));
    }

    [Fact]
    public void Round_trips_and_rejects_bad_values()
    {
        using var h = new TempHome();
        HalkaConfig.DefaultsForThisPc().With("ram", "3072").With("watchdog", "off").Save(h.Paths);
        var c = HalkaConfig.Load(h.Paths);
        Assert.Equal((3072, false), (c.RamMb, c.Watchdog));
        Assert.Throws<HalkaException>(() => c.With("ram", "10"));
        Assert.Throws<HalkaException>(() => c.With("gpu", "magic"));
        Assert.Throws<HalkaException>(() => c.With("nope", "1"));
    }

    [Fact]
    public void Damaged_file_is_reported_not_overwritten()
    {
        using var h = new TempHome();
        File.WriteAllText(h.Paths.ConfigFile, "{ broken");
        Assert.Throws<HalkaException>(() => HalkaConfig.Load(h.Paths));
        Assert.Equal("{ broken", File.ReadAllText(h.Paths.ConfigFile));
    }

    [Fact]
    public void Avd_is_written_with_settings()
    {
        using var h = new TempHome();
        Avd.Write(h.Paths, new HalkaConfig { RamMb = 1536, Cores = 2 });
        var ini = File.ReadAllText(Path.Combine(h.Paths.AvdDir, "config.ini"));
        Assert.Contains("hw.ramSize=1536\n", ini);
        Assert.Contains("hw.gsmModem=yes\n", ini);
        Assert.Contains(h.Paths.AvdDir, File.ReadAllText(h.Paths.AvdIni));
    }
}

public class ConsoleCommandTests
{
    [Fact]
    public void Builds_commands()
    {
        Assert.Equal("sms send +8801700000000 হ্যালো\\nworld", ConsoleCommands.Sms("+880 1700-000000", "হ্যালো\nworld"));
        Assert.Equal("geo fix 90.4125 23.8103", ConsoleCommands.Gps(23.8103, 90.4125));
        Assert.Equal(["gsm data off", "gsm voice off"], ConsoleCommands.Network("off"));
        Assert.Contains("network speed 5g", ConsoleCommands.Network("5g"));
        Assert.Contains("network speed lte", ConsoleCommands.Network("4G"));
        Assert.Equal(["power capacity 40", "power ac off", "power status discharging"], ConsoleCommands.Battery(40, false));
    }

    [Fact]
    public void Rejects_bad_input()
    {
        Assert.Throws<HalkaException>(() => ConsoleCommands.Sms("12\nkill", "x"));
        Assert.Throws<HalkaException>(() => ConsoleCommands.Sms("123", " "));
        Assert.Throws<HalkaException>(() => ConsoleCommands.Gps(91, 0));
        Assert.Throws<HalkaException>(() => ConsoleCommands.Gps(double.NaN, 0));
        Assert.Throws<HalkaException>(() => ConsoleCommands.Battery(101));
        Assert.Throws<HalkaException>(() => ConsoleCommands.Signal(5));
        Assert.Throws<HalkaException>(() => ConsoleCommands.Network("6g"));
    }

    [Fact]
    public async Task Talks_to_a_console_and_authenticates()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var got = new List<string>();
        var server = Task.Run(async () =>
        {
            using var c = await l.AcceptTcpClientAsync();
            using var r = new StreamReader(c.GetStream());
            var w = new StreamWriter(c.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
            await w.WriteLineAsync("Android Console: Authentication required");
            await w.WriteLineAsync("OK");
            while (await r.ReadLineAsync() is { } line)
            {
                got.Add(line);
                await w.WriteLineAsync(line == "bad" ? "KO: unknown command" : "OK");
            }
        });
        using (var c = await ConsoleClient.ConnectAsync(((IPEndPoint)l.LocalEndpoint).Port, "secret"))
        {
            await c.SendAsync("gsm call 123");
            Assert.Contains("unknown command", (await Assert.ThrowsAsync<HalkaException>(() => c.SendAsync("bad"))).Message);
            await Assert.ThrowsAsync<HalkaException>(() => c.SendAsync("a\nb"));
        }
        await server;
        Assert.Equal(["auth secret", "gsm call 123", "bad"], got);
    }
}

public class DeviceCommandTests
{
    [Fact]
    public void Quotes_text_for_the_device_shell()
    {
        Assert.Equal("input text 'it'\\''s%s$(reboot)'", DeviceCommands.Text("it's $(reboot)"));
        Assert.Equal("settings put global x '; reboot'", DeviceCommands.Setting(["set", "global", "x", "; reboot"]));
        Assert.Equal("am start -a android.intent.action.VIEW -d 'https://a.b/?x=1&y=2'", DeviceCommands.Url("https://a.b/?x=1&y=2"));
    }

    [Fact]
    public void Builds_and_validates()
    {
        Assert.Equal("svc wifi disable", DeviceCommands.Wifi("off"));
        Assert.Equal("input keyevent KEYCODE_HOME", DeviceCommands.Key("Home"));
        Assert.EndsWith("screen_brightness 127", DeviceCommands.Brightness("50"));
        Assert.Throws<HalkaException>(() => DeviceCommands.Uninstall("com.a; reboot"));
        Assert.Throws<HalkaException>(() => DeviceCommands.Tap("1", "$(x)"));
        Assert.Throws<HalkaException>(() => DeviceCommands.Setting(["set", "global", "a b", "1"]));
        Assert.Throws<HalkaException>(() => DeviceCommands.Setting(["get", "nowhere", "a"]));
        Assert.Throws<HalkaException>(() => DeviceCommands.Dark("maybe"));
        Assert.Throws<HalkaException>(() => DeviceCommands.Text("বাংলা"));
    }
}

public class WatchdogTests
{
    static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Slow_boot_is_not_a_hang_until_the_limit()
    {
        var w = new WatchdogPolicy();
        Assert.Equal(WatchdogAction.None, w.Observe(false, T0));
        Assert.Equal(WatchdogAction.None, w.Observe(false, T0.AddMinutes(4)));
        Assert.Equal(WatchdogAction.Restart, w.Observe(false, T0.AddMinutes(5)));
    }

    [Fact]
    public void Three_misses_restart_and_one_success_resets()
    {
        var w = new WatchdogPolicy();
        w.Observe(true, T0);
        w.Observe(false, T0); w.Observe(false, T0); w.Observe(true, T0);
        Assert.Equal(WatchdogAction.None, w.Observe(false, T0));
        Assert.Equal(WatchdogAction.None, w.Observe(false, T0));
        Assert.Equal(WatchdogAction.Restart, w.Observe(false, T0));
    }

    [Fact]
    public void Gives_up_after_repeated_restarts()
    {
        var w = new WatchdogPolicy(failuresToRestart: 1);
        for (var i = 0; i < 3; i++) { w.Observe(true, T0); Assert.Equal(WatchdogAction.Restart, w.Observe(false, T0)); }
        w.Observe(true, T0);
        Assert.Equal(WatchdogAction.GiveUp, w.Observe(false, T0));
    }
}

public class SdkTests
{
    const string Xml = """
        <r><license id="android-sdk-license" type="text">Terms here</license>
        <remotePackage path="emulator"><revision><major>40</major><minor>1</minor><micro>2</micro></revision><channelRef ref="channel-3"/>
          <archives><archive><complete><size>1</size><checksum type="sha1">AA</checksum><url>canary.zip</url></complete><host-os>windows</host-os></archive></archives></remotePackage>
        <remotePackage path="emulator"><revision><major>37</major><minor>3</minor><micro>9</micro></revision><channelRef ref="channel-0"/>
          <archives><archive><complete><size>1</size><checksum type="sha1">AA</checksum><url>old.zip</url></complete><host-os>windows</host-os></archive></archives></remotePackage>
        <remotePackage path="emulator"><revision><major>37</major><minor>3</minor><micro>10</micro></revision><channelRef ref="channel-0"/>
          <archives><archive><complete><size>5</size><checksum type="sha1">BB</checksum><url>linux.zip</url></complete><host-os>linux</host-os></archive>
          <archive><complete><size>6</size><checksum type="sha1">CC</checksum><url>arm.zip</url></complete><host-os>windows</host-os><host-arch>aarch64</host-arch></archive>
          <archive><complete><size>7</size><checksum type="sha1">DD</checksum><url>win.zip</url></complete><host-os>windows</host-os><host-arch>x64</host-arch></archive></archives></remotePackage></r>
        """;

    [Fact]
    public void Finds_newest_stable_for_this_os()
    {
        var p = SdkCatalog.FindLatest(Xml, SdkPart.Emulator, "windows", SdkCatalog.RepositoryXml)!;
        Assert.Equal(("37.3.10", SdkCatalog.BaseUrl + "win.zip", 7L, "dd"), (p.Version, p.Url, p.Size, p.Sha1));
        Assert.Null(SdkCatalog.FindLatest(Xml, SdkPart.PlatformTools, "windows", SdkCatalog.RepositoryXml));
        Assert.Equal("Terms here", SdkCatalog.ParseLicense(Xml));
    }

    [Fact]
    public void Ignores_archives_from_other_hosts() => Assert.Null(SdkCatalog.FindLatest(
        Xml.Replace("win.zip", "https://evil.example/win.zip").Replace("old.zip", "https://evil.example/old.zip"),
        SdkPart.Emulator, "windows", SdkCatalog.RepositoryXml));

    sealed class FakeServer(byte[] body, int cutAt) : HttpMessageHandler
    {
        public List<long?> Ranges { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var from = req.Headers.Range?.Ranges.Single().From;
            Ranges.Add(from);
            var slice = from is null ? body[..cutAt] : body[(int)from..];
            return Task.FromResult(new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
            { Content = new StreamContent(new MemoryStream(slice)) });
        }
    }

    static byte[] Zip(params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (n, t) in files) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(t); }
        return ms.ToArray();
    }

    static SdkPackage Package(byte[] b) => new(SdkPart.PlatformTools, "1.0.0", "https://dl.google.com/x/tools.zip", b.Length, Convert.ToHexStringLower(SHA1.HashData(b)));

    [Fact]
    public async Task Resumes_a_cut_download_verifies_and_replaces_the_old_version()
    {
        using var h = new TempHome();
        var zip = Zip(("platform-tools/adb.txt", "new"), ("platform-tools/lib/a.txt", "a"));
        var server = new FakeServer(zip, zip.Length / 2);
        var m = new SdkManager(h.Paths, new HttpClient(server));
        var old = m.FolderFor(SdkPart.PlatformTools);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "stale.txt"), "old");

        await m.InstallAsync([Package(zip)], new HalkaConfig { AcceptedLicense = "x" });

        Assert.Equal([null, zip.Length / 2], server.Ranges);
        Assert.Equal("new", File.ReadAllText(Path.Combine(old, "adb.txt")));
        Assert.False(File.Exists(Path.Combine(old, "stale.txt")));
        Assert.Empty(m.Missing([Package(zip)]));
        Assert.Empty(Directory.GetFiles(h.Paths.Downloads));
    }

    [Fact]
    public async Task Needs_license_and_matching_checksum()
    {
        using var h = new TempHome();
        var zip = Zip(("a/b", "c"));
        var m = new SdkManager(h.Paths, new HttpClient(new FakeServer(zip, zip.Length)));
        await Assert.ThrowsAsync<HalkaException>(() => m.InstallAsync([Package(zip)], new HalkaConfig()));
        var bad = Package(zip) with { Sha1 = new string('0', 40) };
        var e = await Assert.ThrowsAsync<HalkaException>(() => m.InstallAsync([bad], new HalkaConfig { AcceptedLicense = "x" }));
        Assert.Contains("checksum", e.Message);
        Assert.False(Directory.Exists(m.FolderFor(SdkPart.PlatformTools)));
    }

    [Fact]
    public void Refuses_paths_that_escape()
    {
        using var h = new TempHome();
        var file = Path.Combine(h.Paths.Home, "x.zip");
        File.WriteAllBytes(file, Zip(("a/../../evil.txt", "x")));
        var m = new SdkManager(h.Paths, new HttpClient());
        Assert.Throws<HalkaException>(() => m.Extract(Package([]), file, null, default));
    }
}

public class HostTests
{
    [Fact]
    public void Picks_free_ports() => Assert.Equal((5558, 8558), EmulatorHost.PickPorts(new HashSet<int> { 5555, 8556 }));

    [Fact]
    public void Args_reflect_settings()
    {
        var a = EmulatorHost.BuildArgs(new HalkaConfig { RamMb = 2048, Cores = 4, QuickBoot = false }, 5554, 8554, true);
        Assert.Contains("-qt-hide-window", a);
        Assert.Contains("-no-snapshot", a);
        Assert.Equal("2048", a[a.IndexOf("-memory") + 1]);
    }

    [Fact]
    public void Start_without_engine_explains()
    {
        using var h = new TempHome();
        Assert.Contains("halka setup", Assert.Throws<HalkaException>(() => new EmulatorHost(h.Paths).Start(new(), true)).Message);
    }

    [Fact]
    public void Path_edit_is_idempotent_and_reversible()
    {
        const string p = @"C:\a;%USERPROFILE%\bin";
        var added = UserPath.Added(p, @"C:\Halka\current\");
        Assert.Equal(p + @";C:\Halka\current", added);
        Assert.Equal(added, UserPath.Added(added, @"c:\halka\current"));
        Assert.Equal(p, UserPath.Removed(added, @"C:\Halka\current"));
    }
}

public class CliTests
{
    static async Task<(int, string)> Run(TempHome h, params string[] args)
    {
        var o = new StringWriter();
        return (await new Commands(h.Paths, new StringReader(""), o).RunAsync(args, default), o.ToString());
    }

    [Fact]
    public async Task Help_config_and_status()
    {
        using var h = new TempHome();
        Assert.Contains("halka start", (await Run(h)).Item2);
        Assert.Equal(0, (await Run(h, "config", "ram", "3072")).Item1);
        Assert.Equal("3072", (await Run(h, "config", "ram")).Item2.Trim());
        Assert.Equal(3, (await Run(h, "status")).Item1);
        Assert.Contains("0.1.0", (await Run(h, "version")).Item2);
    }

    [Theory]
    [InlineData("sms", "123")] [InlineData("gps", "x", "y")] [InlineData("battery")] [InlineData("nonsense")] [InlineData("start", "--fast")]
    public async Task Bad_usage_is_a_clear_error(params string[] args)
    {
        using var h = new TempHome();
        await Assert.ThrowsAsync<HalkaException>(() => Run(h, args));
    }

    [Fact]
    public async Task Commands_need_a_running_device()
    {
        using var h = new TempHome();
        Assert.Contains("not running", (await Assert.ThrowsAsync<HalkaException>(() => Run(h, "call", "12345"))).Message);
    }
}
