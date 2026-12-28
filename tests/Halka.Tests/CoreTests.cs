// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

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
    [InlineData(4, 2)]
    [InlineData(8, 4)]
    public void Defaults_follow_the_pc(int cpus, int cores)
    {
        var c = HalkaConfig.DefaultsFor(cpus);
        Assert.Equal((2560, cores), (c.RamMb, c.Cores));
    }

    [Fact]
    public void The_faster_graphics_card_and_more_memory_are_chosen_by_themselves()
    {
        Assert.Equal(HalkaConfig.MinRamMb, HalkaConfig.DefaultsFor(8, 16L << 30).RamMb);
        Assert.Equal(4096, HalkaConfig.DefaultsFor(8, (32L << 30) - (300 << 20)).RamMb);
        Assert.Equal("host", HalkaConfig.DefaultsForThisPc().Gpu);
        Assert.True(PcMemory.Total() > PcMemory.Free());

        var home = Directory.CreateTempSubdirectory("halka").FullName;
        var exe = Path.Combine(home, "emulator.exe");
        var qemu = Path.Combine(Directory.CreateDirectory(Path.Combine(home, "qemu", "windows-x86_64")).FullName, "qemu-system-x86_64.exe");
        File.WriteAllText(qemu, "");
        Assert.Equal([exe, qemu], GraphicsCard.Programs(exe));
        GraphicsCard.PreferFast(exe);
        if (!OperatingSystem.IsWindows()) return;
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences", true)!;
        Assert.Equal("GpuPreference=2;", key.GetValue(qemu));
        // What the person chose in Windows is not touched.
        key.SetValue(qemu, "GpuPreference=1;");
        GraphicsCard.PreferFast(exe);
        Assert.Equal("GpuPreference=1;", key.GetValue(qemu));
        // Only what Halka wrote goes when it is removed.
        GraphicsCard.Forget(exe);
        Assert.Null(key.GetValue(exe));
        Assert.Equal("GpuPreference=1;", key.GetValue(qemu));
        key.DeleteValue(qemu);
    }

    [Fact]
    public void A_program_that_ends_at_once_is_no_error()
    {
        for (var i = 0; i < 20; i++)
        {
            using var p = OperatingSystem.IsWindows()
                ? Detached.Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "exit"], new Dictionary<string, string>(), null)
                : Detached.Start("/bin/true", [], new Dictionary<string, string>(), null);
            Assert.True(p.WaitForExit(15000));
        }
    }

    [Fact]
    public void What_a_started_program_writes_is_in_its_file_and_it_gets_its_arguments()
    {
        using var h = new TempHome();
        var log = Path.Combine(h.Paths.Home, "a log.txt");
        var env = new Dictionary<string, string> { ["HALKA_TRY"] = "seen" };
        using var p = OperatingSystem.IsWindows()
            ? Detached.Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "echo", "%HALKA_TRY%", "two words"], env, log)
            : Detached.Start("/bin/sh", ["-c", "echo $HALKA_TRY \"$0\"", "two words"], env, log);
        Assert.True(p.WaitForExit(15000));
        Assert.Matches("^seen \"?two words\"?\\s*$", File.ReadAllText(log));
        if (OperatingSystem.IsWindows())
            Assert.Throws<System.ComponentModel.Win32Exception>(() => Detached.Start(Path.Combine(h.Paths.Home, "none.exe"), [], env, null));
    }

    [Fact]
    public void An_update_waits_while_another_Halka_from_the_same_folder_runs()
    {
        // Only asked on Windows. On a Mac the copied shell goes on under another name.
        if (OperatingSystem.IsMacOS()) return;
        var name = "hk" + Environment.ProcessId;
        // Not in the folder for temporary files: Windows may know that by a short and by a long name.
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "others", name)).FullName;
        var exe = Path.Combine(folder, OperatingSystem.IsWindows() ? name + ".exe" : name);
        File.Copy(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh", exe, true);
        Assert.False(AppUpdater.OthersIn(folder, name));
        // It waits for a line that never comes.
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            for (var i = 0; i < 100 && !AppUpdater.OthersIn(folder, name); i++) Thread.Sleep(50);
            Assert.True(AppUpdater.OthersIn(folder + Path.DirectorySeparatorChar, name));
            Assert.False(AppUpdater.OthersIn(AppContext.BaseDirectory, name));
        }
        finally { p.Kill(); p.WaitForExit(); }
    }

    [Fact]
    public void Changed_settings_do_not_wait_for_the_old_snapshot()
    {
        using var h = new TempHome();
        var (host, c) = (new EmulatorHost(h.Paths), new HalkaConfig());
        Directory.CreateDirectory(h.Paths.AvdDir);
        Assert.False(host.SettingsChanged(c)); // nothing was saved yet
        var saved = Directory.CreateDirectory(Path.Combine(h.Paths.AvdDir, "snapshots", "default_boot")).FullName;
        Assert.True(host.SettingsChanged(c)); // saved by an older Halka
        File.WriteAllText(h.Paths.StartedWithFile, "2560 2 720x1280 320 host");
        Assert.False(host.SettingsChanged(c));
        foreach (var (k, v) in new[] { ("gpu", "host-no-vulkan"), ("ram", "4096"), ("cores", "4"), ("height", "1600"), ("density", "280") })
            Assert.True(host.SettingsChanged(c.With(k, v)), k);
        Assert.False(host.SettingsChanged(c.With("watchdog", "off")));

        // Loading alone also writes into the folder. That is not a new snapshot, and the old one must not come back.
        var start = DateTime.UtcNow.AddMinutes(-1);
        File.WriteAllText(Path.Combine(saved, "ram.bin"), "");
        File.SetLastWriteTimeUtc(Path.Combine(saved, "ram.bin"), start.AddHours(-1));
        File.WriteAllText(Path.Combine(saved, "snapshot.pb"), "");
        Assert.False(host.SavedSince(start));
        File.SetLastWriteTimeUtc(Path.Combine(saved, "ram.bin"), start.AddSeconds(30));
        Assert.True(host.SavedSince(start));
    }

    [Theory]
    [InlineData("  mCurrentFocus=Window{4c1 u0 com.android.chrome/com.google.android.apps.chrome.Main}", true)]
    [InlineData("  mCurrentFocus=Window{4c1 u0 com.android.settings/com.android.settings.Settings}", false)]
    [InlineData("  mCurrentFocus=null", false)]
    public void Knows_when_Chrome_is_in_front(string focus, bool shown) => Assert.Equal(shown, EmulatorHost.ChromeShown(focus));

    [Fact]
    public async Task A_helper_that_keeps_the_pipe_open_cannot_hang_a_call()
    {
        if (OperatingSystem.IsWindows()) return;
        var t = System.Diagnostics.Stopwatch.StartNew();
        // The answer arrives although a child still holds the pipe, as adb's background server does.
        Assert.Equal("hi", (await Shell.RunAsync("/bin/sh", ["-c", "echo hi; sleep 20 &"], TimeSpan.FromSeconds(10))).Text);
        await Assert.ThrowsAsync<HalkaException>(() => Shell.RunAsync("/bin/sh", ["-c", "sleep 20"], TimeSpan.FromSeconds(1)));
        Assert.True(t.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Clone_waits_until_files_are_on_the_disk()
    {
        using var h = new TempHome();
        var d = new DeviceManager(h.Paths);
        Directory.CreateDirectory(Path.Combine(h.Paths.AvdDir, "snapshots", "default_boot"));
        Assert.Contains("not on the disk", Assert.Throws<HalkaException>(() => d.Clone("halka")).Message);
        File.WriteAllText(h.Paths.WrittenFile, "");
        Assert.Equal("halka-2", d.Clone("halka"));
    }

    [Fact]
    public void A_quick_start_is_known_without_the_log()
    {
        var home = Directory.CreateTempSubdirectory("halka-quick-").FullName;
        var p = new HalkaPaths(home);
        var host = new EmulatorHost(p);
        AtomicFile.Write(p.OpenFile, "quick");
        Assert.False(host.IsQuickStart()); // nothing was saved yet: the first start, or a new clone
        Directory.CreateDirectory(Path.Combine(p.AvdDir, "snapshots", "default_boot"));
        Assert.True(host.IsQuickStart());
        AtomicFile.Write(p.LogFile, "WARNING      | Failed to load snapshot 'default_boot'\n");
        Assert.False(host.IsQuickStart());
        File.Delete(p.LogFile);
        AtomicFile.Write(p.OpenFile, "fresh");
        Assert.False(host.IsQuickStart());
        Directory.Delete(home, true);
    }

    /// <summary>Runs the real command with stand-ins for Android's programs.</summary>
    [Theory]
    [InlineData("Application Not Responding: system", "tap 216 973")]
    [InlineData("com.android.launcher3/.Launcher", "")]
    public async Task Wait_is_pressed_only_when_Android_does_not_answer(string focus, string tapped)
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("halka-wait-").FullName;
        var command = DeviceCommands.PressWait.Replace("/data/local/tmp", dir);
        var r = await Shell.RunAsync("/bin/sh", ["-c", $$"""
            dumpsys() { echo '  mCurrentFocus=Window{1 u0 {{focus}}}'; }
            uiautomator() { echo '<node resource-id="android:id/aerr_close" bounds="[52,860][380,900]" /><node text="Wait" resource-id="android:id/aerr_wait" class="android.widget.Button" bounds="[52,930][380,1016]" /></hierarchy>' > $2; }
            input() { echo "$@"; }
            {{command}}
            true
            """], TimeSpan.FromSeconds(60));
        Assert.Equal(tapped, r.Text.Trim());
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("  mCurrentFocus=null", false)]
    [InlineData("  mCurrentFocus=Window{4c1 u0 com.android.settings/com.android.settings.FallbackHome}", false)]
    [InlineData("  mCurrentFocus=null\n  mCurrentFocus=Window{9e2 u0 com.android.launcher3/com.android.launcher3.uioverrides.QuickstepLauncher}", true)]
    [InlineData("  mCurrentFocus=Window{31381f6 u0 Application Not Responding: system}", false)]
    public void Ready_means_that_the_home_screen_is_there(string focus, bool shown) => Assert.Equal(shown, EmulatorHost.HomeShown(focus));

    [Theory]
    [InlineData("867.05 2093.47", 867.05)]
    [InlineData("", null)]
    [InlineData("error: device offline", null)]
    public void Reads_how_long_Android_is_on(string text, double? seconds) => Assert.Equal(seconds, EmulatorHost.Uptime(text));

    [Fact]
    public void After_a_crash_the_old_snapshot_is_not_loaded()
    {
        var paths = new HalkaPaths(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        var host = new EmulatorHost(paths);
        Assert.False(host.MustStartFresh);
        Directory.CreateDirectory(paths.AvdDir);
        File.WriteAllText(paths.OpenFile, "quick"); // left behind, because no stop took it away
        Assert.True(host.MustStartFresh);
        Assert.Contains("-no-snapshot-load", EmulatorHost.BuildArgs("halka", new HalkaConfig(), 5554, 8554, true, fresh: true));
        Directory.Delete(paths.Home, true);
    }

    [Fact]
    public void Looks_at_the_screen_often_only_when_nobody_reports_changes()
    {
        Assert.True(ScreenClient.LookAgainAfter(true, 100).TotalMilliseconds <= 33);
        Assert.True(ScreenClient.LookAgainAfter(true, 60_000).TotalMilliseconds >= 200);
        Assert.True(ScreenClient.LookAgainAfter(false, 60_000).TotalMilliseconds >= 1000);
    }

    [Fact]
    public void Saved_files_really_reach_the_disk() =>
        Assert.Equal(["-qemu", "-set", "drive.userdata.cache.no-flush=off"], EmulatorHost.BuildArgs("halka", new HalkaConfig(), 5554, 8554, true).TakeLast(3));

    [Fact]
    public void Knows_a_black_picture_from_no_picture()
    {
        Assert.True(ScreenClient.NeverWritten(new byte[400]));
        Assert.False(ScreenClient.NeverWritten([0, 0, 0, 255, 0, 0, 0, 255]));
    }

    [Fact]
    public void One_device_starts_on_a_pc_with_little_free_memory()
    {
        var c = new HalkaConfig { RamMb = 2560, Image = AndroidImage.Original };
        Assert.Equal(2048L << 20, PcMemory.Needed(c, alone: true));
        Assert.Equal(3072L << 20, PcMemory.Needed(c, alone: false));
        var play = c with { Image = "android-37.2;google_apis_playstore;x86_64" };
        Assert.True(PcMemory.Needed(play, true) > PcMemory.Needed(c, true));
        Assert.Equal(3584L << 20, PcMemory.StillToCome(play, 1L << 30));
        Assert.Equal(0, PcMemory.StillToCome(play, 6L << 30));
        Assert.Equal(0, PcMemory.StillToCome(c, 0));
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
        // A settings file from an older version has fewer lines. What is missing keeps its default.
        var old = new HalkaPaths(Directory.CreateTempSubdirectory("halka").FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(old.ConfigFile)!);
        File.WriteAllText(old.ConfigFile, """{ "ramMb": 3072, "quickBoot": false }""");
        var read = HalkaConfig.Load(old);
        Assert.Equal((3072, "host", true, false, true, 720), (read.RamMb, read.Gpu, read.Watchdog, read.QuickBoot, read.ProxyWebRtc, read.Width));
        var args = string.Join(' ', EmulatorHost.BuildArgs("halka", c.With("gpu", "host-no-vulkan"), 5554, 8554, true));
        Assert.Contains("-gpu host -", args);
        Assert.Contains("-feature -Vulkan", args);
        Assert.Throws<HalkaException>(() => c.With("nope", "1"));
    }

    [Fact]
    public void Damaged_file_is_reported_not_overwritten()
    {
        using var h = new TempHome();
        AtomicFile.Write(h.Paths.ConfigFile, "{ broken");
        Assert.Throws<HalkaException>(() => HalkaConfig.Load(h.Paths));
        Assert.Equal("{ broken", File.ReadAllText(h.Paths.ConfigFile));
    }

    [Fact]
    public void Avd_is_written_with_settings()
    {
        using var h = new TempHome();
        Avd.Write(h.Paths, new HalkaConfig { RamMb = 3072, Cores = 2 });
        var ini = File.ReadAllText(Path.Combine(h.Paths.AvdDir, "config.ini"));
        Assert.Contains("hw.ramSize=3072\n", ini);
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

public class TimeZoneTests
{
    /// <summary>Runs the real command against a pretend Android whose first request gets lost.</summary>
    [Fact]
    public void A_lost_request_is_repeated()
    {
        if (OperatingSystem.IsWindows()) return;
        using var h = new TempHome();
        void Tool(string name, string text)
        {
            var f = Path.Combine(h.Paths.Home, name);
            File.WriteAllText(f, "#!/bin/sh\n" + text);
            File.SetUnixFileMode(f, (UnixFileMode)0b111_101_101);
        }
        Directory.CreateDirectory(h.Paths.Home);
        Tool("cmd", "echo x >> \"$Z/asked\"; [ $(wc -l < \"$Z/asked\") -ge 2 ] && echo $3 > \"$Z/zone\"");
        Tool("getprop", "cat \"$Z/zone\" 2> /dev/null");
        Tool("sleep", "exec /bin/sleep 0.01");
        var info = new System.Diagnostics.ProcessStartInfo("/bin/sh", ["-c", DeviceCommands.TimeZone("Asia/Dhaka")]);
        info.Environment["Z"] = h.Paths.Home;
        info.Environment["PATH"] = h.Paths.Home + ":" + Environment.GetEnvironmentVariable("PATH");
        using var p = System.Diagnostics.Process.Start(info)!;
        Assert.True(p.WaitForExit(20000));
        Assert.Equal(0, p.ExitCode);
        Assert.Equal(2, File.ReadAllLines(Path.Combine(h.Paths.Home, "asked")).Length);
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
        Assert.Equal(WatchdogAction.None, w.Observe(false, T0.AddMinutes(9)));
        Assert.Equal(WatchdogAction.Restart, w.Observe(false, T0.AddMinutes(10)));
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
    public void Silence_right_after_a_start_is_a_hang()
    {
        var w = new WatchdogPolicy(started: true);
        w.Observe(false, T0); w.Observe(false, T0);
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
        var old = m.FolderFor(Package(zip));
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "stale.txt"), "old");

        m.AcceptedLicense = "x";
        await m.InstallAsync([Package(zip)]);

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
        await Assert.ThrowsAsync<HalkaException>(() => m.InstallAsync([Package(zip)]));
        m.AcceptedLicense = "x";
        var bad = Package(zip) with { Sha1 = new string('0', 40) };
        var e = await Assert.ThrowsAsync<HalkaException>(() => m.InstallAsync([bad]));
        Assert.Contains("checksum", e.Message);
        Assert.False(Directory.Exists(m.FolderFor(Package(zip))));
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

public class ReportTests
{
    [Fact]
    public void Icons_are_refreshed_once_for_each_version()
    {
        using var h = new TempHome();
        Assert.True(App.IconRefresh.IsNew(h.Paths, "1.0.0"));
        Assert.False(App.IconRefresh.IsNew(h.Paths, "1.0.0"));
        Assert.True(App.IconRefresh.IsNew(h.Paths, "1.0.1"));
        App.IconRefresh.Run();
    }

    [Theory]
    [InlineData(@"No access to C:\Users\Rahim Uddin\.halka\avd", @"No access to C:\Users\(name)\.halka\avd")]
    [InlineData("/home/rahim/.halka", "/home/(name)/.halka")]
    [InlineData("The proxy gate.example.com:8080 cannot be reached.", "The proxy (proxy):8080 cannot be reached.")]
    [InlineData("login secret9 for me, not for some", "login (proxy) for (proxy), not for some")]
    [InlineData("seen as 203.0.113.7, not 127.0.0.1 or 10.0.2.2", "seen as (address), not 127.0.0.1 or 10.0.2.2")]
    [InlineData("mail a.b@example.org or call +8801700000000", "mail (email) or call (number)")]
    [InlineData("Only 1.2 GB of memory is free", "Only 1.2 GB of memory is free")]
    public void Private_things_are_taken_out(string text, string clean) =>
        Assert.Equal(clean, ProblemReport.Clean(text, "gate.example.com:8080:me:secret9"));

    [Fact]
    public void The_link_carries_the_error_and_stays_short()
    {
        var c = HalkaConfig.DefaultsForThisPc() with { Proxy = "gate.example.com:8080:me:secret9" };
        var link = ProblemReport.Link("1.2.3", c, "It broke & stopped\n" + new string('\u0995', 5000));
        var u = new Uri(link);
        Assert.StartsWith(ProblemReport.Page + "?title=It%20broke%20%26%20stopped&body=", link);
        var body = Uri.UnescapeDataString(u.Query);
        Assert.Contains("Halka 1.2.3", body);
        Assert.Contains("proxy: yes", body);
        Assert.DoesNotContain("secret9", body);
        Assert.DoesNotContain("gate.example", body);
        Assert.True(ProblemReport.Link("1.2.3", c, new string('\u0995', 9000)).Length < 8000, $"{link.Length}");
        Assert.DoesNotContain("Halka said", Uri.UnescapeDataString(ProblemReport.Link("1.2.3", c, null)));
    }
}

public class UsageTests
{
    sealed class Server(string answer) : HttpMessageHandler
    {
        public List<(string Key, string Body)> Got { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Got.Add((r.Headers.GetValues("App-Key").Single(), await r.Content!.ReadAsStringAsync(ct)));
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(answer) };
        }
    }

    static readonly DateTimeOffset Day = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Nothing_is_sent_without_a_yes_and_then_once_a_day()
    {
        using var h = new TempHome();
        var server = new Server("{}");
        var u = new UsageCount(h.Paths, new HttpClient(server));
        Assert.Null(u.Allowed);
        Assert.False(await u.SendIfDueAsync("1.2.3", false, Day));
        u.Allow(false);
        Assert.False(await u.SendIfDueAsync("1.2.3", false, Day));
        Assert.Empty(server.Got);
        u.Allow(true);
        Assert.True(await u.SendIfDueAsync("1.2.3", false, Day));
        Assert.False(await u.SendIfDueAsync("1.2.3", false, Day.AddHours(3)));
        // Off and on again on the same day must not count twice.
        u.Allow(false); u.Allow(true);
        Assert.False(await u.SendIfDueAsync("1.2.3", false, Day.AddHours(4)));
        Assert.True(await u.SendIfDueAsync("1.2.3", false, Day.AddDays(1)));
        Assert.Equal(2, server.Got.Count);
    }

    [Fact]
    public async Task A_dropped_event_is_tried_again()
    {
        using var h = new TempHome();
        var server = new Server("{\"error\":\"Events are not being recorded.\"}");
        var u = new UsageCount(h.Paths, new HttpClient(server));
        u.Allow(true);
        Assert.False(await u.SendIfDueAsync("1.2.3", false, Day));
        Assert.False(await u.SendIfDueAsync("1.2.3", false, Day));
        Assert.Equal(2, server.Got.Count);
    }

    /// <summary>What the question promises. Adding a field here means changing the question and the README too.</summary>
    [Fact]
    public void Only_the_promised_facts_are_sent()
    {
        using var d = System.Text.Json.JsonDocument.Parse(UsageCount.Body("1.2.3", ("Windows", "11"), "17", false, Day));
        var r = d.RootElement;
        Assert.Equal(["timestamp", "sessionId", "eventName", "systemProps", "props"], r.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["isDebug", "osName", "osVersion", "appVersion", "sdkVersion"], r.GetProperty("systemProps").EnumerateObject().Select(p => p.Name));
        Assert.Equal("{\"android\":\"17\"}", r.GetProperty("props").GetRawText());
        Assert.NotEqual(UsageCount.Body("1", ("Windows", "11"), "17", false, Day), UsageCount.Body("1", ("Windows", "11"), "17", false, Day));
    }
}

public class MacTests
{
    [Fact]
    public void Says_so_when_a_virtual_Mac_cannot_run_Android()
    {
        Assert.Contains("real Mac", EmulatorHost.WhyClosed("INFO | x\nHVF error: HV_UNSUPPORTED\n"));
        Assert.EndsWith("something else", EmulatorHost.WhyClosed("something else"));
    }

    [Fact]
    public void Reads_the_free_memory_of_a_Mac() => Assert.Equal(16384L * (1000 + 2000 + 300), PcMemory.FromVmStat(
        "Mach Virtual Memory Statistics: (page size of 16384 bytes)\nPages free:                1000.\nPages active:              9000.\nPages inactive:            2000.\nPages speculative:          300."));

    [Fact]
    public void Terminal_line_is_written_once_and_follows_the_program()
    {
        var once = Halka.App.MacTerminal.Added("export A=1\n", "/Applications/Halka Emulator.app/Contents/MacOS/");
        Assert.Equal("export A=1\nexport PATH=\"$PATH:/Applications/Halka Emulator.app/Contents/MacOS\" # Halka Emulator\n", once);
        Assert.Equal(once, Halka.App.MacTerminal.Added(once, "/Applications/Halka Emulator.app/Contents/MacOS/"));
        Assert.DoesNotContain("/Applications/", Halka.App.MacTerminal.Added(once, "/Users/me/Halka Emulator.app/Contents/MacOS"));
    }

    [Fact]
    public void An_Apple_chip_gets_the_ARM_Android()
    {
        const string id = "android-36;default;arm64-v8a";
        var config = Avd.BuildConfig("x", new HalkaConfig { Image = id });
        Assert.Contains("abi.type=arm64-v8a\n", config);
        Assert.Contains("hw.cpu.arch=arm64\n", config);
        static string Archive(string arch) => $"<archive><complete><size>5</size><checksum type=\"sha1\">{arch}</checksum><url>{arch}.zip</url></complete><host-os>macosx</host-os><host-arch>{arch}</host-arch></archive>";
        var xml = $"<r><remotePackage path=\"emulator\"><revision><major>37</major></revision><channelRef ref=\"channel-0\"/><archives>{Archive("x64")}{Archive("aarch64")}</archives></remotePackage></r>";
        Assert.EndsWith("aarch64.zip", SdkCatalog.FindLatest(xml, SdkPart.Emulator, "macosx", SdkCatalog.RepositoryXml, "aarch64")!.Url);
        Assert.EndsWith("x64.zip", SdkCatalog.FindLatest(xml, SdkPart.Emulator, "macosx", SdkCatalog.RepositoryXml)!.Url);
    }
}

public class HostTests
{
    [Fact]
    public void Switching_off_inside_Android_is_not_a_crash()
    {
        Assert.True(EmulatorHost.SwitchedOff("INFO         | removeAll\nWARNING      | Netsim Wifi dns:///localhost:51138 is gone due to Stream removed (CANCELLED)"));
        Assert.False(EmulatorHost.SwitchedOff("INFO         | Boot completed in 62592 ms\nINFO         | Increasing screen off timeout, logcat buffer size to 2M."));
    }

    [Theory]
    [InlineData("adb: error: failed to get feature set: device offline", true)]
    [InlineData("error: device 'emulator-5554' not found", true)]
    [InlineData("error: device 'emulator-5556' not found", false)]
    [InlineData("cat: /sdcard/x: No such file or directory", false)]
    public void A_dropped_connection_is_told_apart(string error, bool away) =>
        Assert.Equal(away, EmulatorHost.IsReconnecting(error, "emulator-5554"));

    [Fact]
    public void Picks_free_ports() => Assert.Equal((5558, 8558), EmulatorHost.PickPorts(new HashSet<int> { 5555, 8556 }));

    [Fact]
    public void Args_reflect_settings()
    {
        Assert.Contains("-no-snapshot-load", EmulatorHost.BuildArgs("halka", new HalkaConfig(), 5554, 8554, true, fresh: true));
        Assert.DoesNotContain("-no-snapshot-load", EmulatorHost.BuildArgs("halka", new HalkaConfig(), 5554, 8554, true));
        var a = EmulatorHost.BuildArgs("halka", new HalkaConfig { RamMb = 2048, Cores = 4, QuickBoot = false }, 5554, 8554, true);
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
    public async Task Stop_before_the_first_start_is_fine()
    {
        using var h = new TempHome();
        Assert.Equal(0, (await Run(h, "stop")).Item1);
    }

    [Fact]
    public async Task Delete_checks_every_name_first()
    {
        using var h = new TempHome();
        await Run(h, "new", "work");
        await Assert.ThrowsAsync<HalkaException>(() => Run(h, "delete", "work", "wrok"));
        Assert.Contains("work", (await Run(h, "devices")).Item2);
    }

    [Fact]
    public async Task Damaged_settings_hide_no_device_and_leave_no_half_clone()
    {
        using var h = new TempHome();
        await Run(h, "new", "bad"); await Run(h, "new", "good");
        var bad = h.Paths.For("bad");
        File.WriteAllText(bad.ConfigFile, "{");
        Directory.CreateDirectory(bad.AvdDir);
        Assert.Contains("good", (await Run(h, "devices")).Item2);
        await Assert.ThrowsAsync<HalkaException>(() => Run(h, "clone", "bad", "copy"));
        Assert.False(Directory.Exists(h.Paths.For("copy").AvdDir));
    }

    [Fact]
    public async Task Help_config_and_status()
    {
        using var h = new TempHome();
        Assert.Contains("halka start", (await Run(h)).Item2);
        Assert.Equal(0, (await Run(h, "config", "ram", "3072")).Item1);
        Assert.Equal("3072", (await Run(h, "config", "ram")).Item2.Trim());
        Assert.Equal(3, (await Run(h, "status")).Item1);
        Assert.Contains("0.3.20", (await Run(h, "version")).Item2);
        Assert.Contains("phpcarry32", (await Run(h, "version")).Item2);
    }

    [Theory]
    [InlineData("sms", "123")] [InlineData("gps", "x", "y")] [InlineData("battery")] [InlineData("nonsense")] [InlineData("start", "--fast")]
    [InlineData("stop", "--al")] [InlineData("status", "x")] [InlineData("update", "x")] [InlineData("config", "ram", "3072", "x")] [InlineData("proxy", "--keep-timezone")]
    [InlineData("fingerprint", "11")] [InlineData("route", "")] [InlineData("pull", "x", "")] [InlineData("gps", "2,5", "1,5")] [InlineData("new", "all")] [InlineData("new", "con")]
    [InlineData("-d", "all", "screenshot", "a.png")] [InlineData("images", "--type", "light")] [InlineData("start", "--all", "--watch")]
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

public class ImageTests
{
    static string Entry(string id, int rev, string license = "android-sdk-license", string sha = "aa") => $"""
        <remotePackage path="system-images;{id}"><revision><major>{rev}</major></revision><uses-license ref="{license}"/>
        <dependencies><dependency path="emulator"><min-revision><major>36</major><minor>5</minor><micro>11</micro></min-revision></dependency></dependencies>
        <channelRef ref="channel-0"/><archives><archive><complete><size>10</size><checksum>{sha}</checksum><url>{sha}.zip</url></complete></archive></archives></remotePackage>
        """;

    static List<AndroidImage> All(params string[] entries) =>
        AndroidImage.Sort(SdkCatalog.FindImages($"<r>{string.Concat(entries)}</r>", "windows", SdkCatalog.ImageLists[0]));

    static readonly List<AndroidImage> List = All(
        Entry("android-34;default;x86_64", 4), Entry("android-37.2;google_apis_playstore_ps16k;x86_64", 8), Entry("android-37.2;google_apis_playstore;x86_64", 8),
        Entry("android-38.0-beta2;google_apis_playstore_ps16k;x86_64", 2), Entry("android-37.0;google_apis;x86_64", 8), Entry("android-29;google_apis_playstore;x86_64", 8, sha: "old"),
        Entry("android-29;google_apis_playstore;x86_64", 9, sha: "new"), Entry("android-37.2;google_apis_playstore;arm64-v8a", 8), Entry("android-canary-20261209;default;x86_64", 1),
        Entry("android-36;default;x86_64", 1, "some-other-license"), Entry("android-..;/../x;x86_64", 1));

    [Fact]
    public void Lists_only_usable_images_newest_first() => Assert.Equal(
        ["android-38.0-beta2;google_apis_playstore_ps16k;x86_64", "android-37.2;google_apis_playstore;x86_64", "android-37.2;google_apis_playstore_ps16k;x86_64",
         "android-37.0;google_apis;x86_64", "android-34;default;x86_64", "android-29;google_apis_playstore;x86_64", "android-canary-20261209;default;x86_64"], List.Select(i => i.Id));

    [Theory]
    [InlineData(null, null, "android-37.2;google_apis_playstore;x86_64")]
    [InlineData("17", null, "android-37.2;google_apis_playstore;x86_64")]
    [InlineData("17", "google", "android-37.0;google_apis;x86_64")]
    [InlineData("37.2", null, "android-37.2;google_apis_playstore;x86_64")]
    [InlineData("18", null, "android-38.0-beta2;google_apis_playstore_ps16k;x86_64")]
    [InlineData("14", null, "android-34;default;x86_64")]
    [InlineData("android-29;google_apis_playstore;x86_64", null, "android-29;google_apis_playstore;x86_64")]
    public void Finds_what_was_typed(string? version, string? type, string id) => Assert.Equal(id, AndroidImage.Find(List, version, type).Id);

    [Fact]
    public void Says_what_exists()
    {
        Assert.Contains("light", Assert.Throws<HalkaException>(() => AndroidImage.Find(List, "14", "play")).Message);
        Assert.Throws<HalkaException>(() => AndroidImage.Find(List, "99", null));
        Assert.Equal("new", List.Single(i => i.Id.Contains("-29;")).Package.Sha1);
        Assert.Equal("36.5.11", List[0].MinEngine);
        Assert.Equal("Android 18 beta with Google Play", List[0].Title);
    }

    [Fact]
    public void Old_settings_keep_android_14_and_new_ones_get_17()
    {
        var home = Directory.CreateTempSubdirectory("halka-img-").FullName;
        try
        {
            var p = new HalkaPaths(home);
            Assert.Equal(AndroidImage.Recommended, HalkaConfig.Load(p).Image);
            AtomicFile.Write(p.ConfigFile, """{ "ramMb": 2048, "cores": 2, "width": 720, "height": 1280, "density": 320, "gpu": "host" }""");
            Assert.Equal(AndroidImage.Original, HalkaConfig.Load(p).Image);
            var d = new DeviceManager(p);
            d.SetImage("halka", AndroidImage.Recommended);
            Assert.Equal(AndroidImage.Recommended, HalkaConfig.Load(p).Image);
            Avd.Write(p, HalkaConfig.Load(p));
            Assert.Contains("image.sysdir.1=system-images/android-37.2/google_apis_playstore/" + Machine.Abi + "/", File.ReadAllText(Path.Combine(p.AvdDir, "config.ini")));
            Assert.Contains("your data", Assert.Throws<HalkaException>(() => d.SetImage("halka", AndroidImage.Original)).Message);
            var copy = d.Clone("halka");
            Assert.Equal(AndroidImage.Recommended, HalkaConfig.Load(p.For(copy)).Image);
            d.Delete(copy);
            Assert.Equal(["halka"], d.List());
        }
        finally { Directory.Delete(home, true); }
    }
}

public class InputTests
{
    [Fact]
    public async Task Macros_survive_saving_and_play_in_order()
    {
        var home = Directory.CreateTempSubdirectory("halka-mac-").FullName;
        try
        {
            var m = new Macros(new HalkaPaths(home));
            var r = new MacroRecorder();
            r.Add(new() { X = 0.5, Y = 0.25, Down = true }, 1000);
            r.Add(new() { X = 0.5, Y = 0.25 }, 1030);
            r.Add(new() { Text = "hi" }, 1040);
            m.Save("login", r.Finish());
            var seen = new List<InputEvent>();
            await Macros.PlayAsync(m.Load("login"), 2, e => { seen.Add(e); return Task.CompletedTask; }, default);
            Assert.Equal([0, 30, 10, 0, 30, 10], seen.Select(e => e.Wait));
            Assert.Equal("hi", seen[2].Text);
            Assert.Throws<HalkaException>(() => m.Load("../config"));
        }
        finally { Directory.Delete(home, true); }
    }

    [Fact]
    public void Routes_keep_the_wanted_speed()
    {
        var p = GpsRoute.Read("""<gpx><trk><trkseg><trkpt lat="23.8" lon="90.4"/><trkpt lat="23.81" lon="90.4"/></trkseg></trk></gpx>""", 36);
        Assert.InRange(GpsRoute.Meters(p[0], p[1]), 9.9, 10.1);
        Assert.Equal((23.81, 90.4), p[^1]);
        Assert.Throws<HalkaException>(() => GpsRoute.Read("<gpx/>", 36));
        Assert.Throws<HalkaException>(() => GpsRoute.Read("not xml", 36));
    }

    [Theory]
    [InlineData("save", "a;b")]
    [InlineData("load", null)]
    [InlineData("format", "x")]
    public void Bad_snapshot_requests_are_refused(string action, string? name) => Assert.Throws<HalkaException>(() => ConsoleCommands.Snapshot(action, name));
}

public class QuoteTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("a b\\", "\"a b\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    public void Arguments_survive_windows_quoting(string arg, string quoted) => Assert.Equal(quoted, Detached.Quote(arg));
}

public class DnsTests
{
    [Theory]
    [InlineData("AdGuard", "dns.adguard-dns.com")]
    [InlineData("94.140.14.14", "dns.adguard-dns.com")]
    [InlineData(" tls://abc123.d.adguard-dns.com ", "abc123.d.adguard-dns.com")]
    [InlineData("automatic", "off")]
    public void Understands_what_people_type(string text, string dns) => Assert.Equal(dns, DnsControl.Parse(text));

    [Theory, InlineData(""), InlineData("192.168.0.2"), InlineData("https://dns.adguard-dns.com/dns-query"), InlineData("a.com; reboot"), InlineData("adgard")]
    public void Refuses_other_text(string text) => Assert.Throws<HalkaException>(() => DnsControl.Parse(text));

    [Fact]
    public async Task Is_kept_for_the_next_start()
    {
        var paths = new HalkaPaths(Directory.CreateTempSubdirectory().FullName);
        Assert.False(await new DnsControl(new EmulatorHost(paths)).SetAsync("quad9"));
        Assert.Equal("dns.quad9.net", HalkaConfig.Load(paths).Dns);
        (HalkaConfig.Load(paths) with { Image = "android-26;default;x86_64" }).Save(paths);
        await Assert.ThrowsAsync<HalkaException>(() => new DnsControl(new EmulatorHost(paths)).SetAsync("google"));
    }

    [Fact]
    public void Goes_back_to_what_was_set_before()
    {
        Assert.Equal("dns.google", DnsControl.Earlier("hostname\r\ndns.google\r\n"));
        Assert.Equal("off", DnsControl.Earlier("null\nnull"));
        Assert.Equal("dns.google", DnsControl.Earlier("hostname\nDNS.Google"));
        Assert.EndsWith("private_dns_mode off", DnsControl.BackTo("off\r\nnull"));
        Assert.Contains("opportunistic", DnsControl.BackTo("null\nnull"));
        Assert.Contains("private_dns_specifier dns.quad9.net", DeviceCommands.Dns("quad9"));
    }
}

public class ProxyTests
{
    [Theory]
    [InlineData("1.2.3.4:8080", false, "1.2.3.4", 8080, null, null)]
    [InlineData("proxy.example.com:8080:me:pa:ss", false, "proxy.example.com", 8080, "me", "pa:ss")]
    [InlineData("socks5://me:p%40ss@1.2.3.4:1080", true, "1.2.3.4", 1080, "me", "p@ss")]
    [InlineData("http://me:p@ss@host:1/", false, "host", 1, "me", "p@ss")]
    public void Reads_every_usual_form(string text, bool socks, string host, int port, string? user, string? password)
    {
        var p = ProxySpec.Parse(text);
        Assert.Equal(new ProxySpec(socks, host, port, user, password), p);
        if (password is not null) Assert.DoesNotContain(password, p.Shown);
    }

    [Theory, InlineData("nonsense"), InlineData("host:99999"), InlineData("https://h:1"), InlineData("a b:80"), InlineData("h:1:user"), InlineData("")]
    public void Refuses_other_text(string text) => Assert.Throws<HalkaException>(() => ProxySpec.Parse(text));

    [Fact]
    public void Password_is_not_readable_in_the_file_on_Windows()
    {
        var paths = new HalkaPaths(Directory.CreateTempSubdirectory("halka-test").FullName);
        (new HalkaConfig() with { Proxy = "gate.example.com:8080:me:secret9" }).Save(paths);
        var file = File.ReadAllText(paths.ConfigFile);
        Assert.Equal(OperatingSystem.IsWindows(), !file.Contains("secret9"));
        Assert.Equal("gate.example.com:8080:me:secret9", HalkaConfig.Load(paths).Proxy);
        // A file from an older Halka, and one that only another account can read.
        File.WriteAllText(paths.ConfigFile, """{"proxy":"a.example.com:1:me:pw"}""");
        Assert.Equal("a.example.com:1:me:pw", HalkaConfig.Load(paths).Proxy);
        File.WriteAllText(paths.ConfigFile, """{"proxy":"encrypted:AAAA"}""");
        Assert.Throws<HalkaException>(() => ProxySpec.Parse(HalkaConfig.Load(paths).Proxy!));
        Directory.Delete(paths.Home, true);
    }

    [Fact]
    public void Takes_only_real_zones_from_lookups()
    {
        Assert.Equal(new ProxyExit("8.8.8.8", "Dhaka, Bangladesh", "Asia/Dhaka"), ProxyControl.Read("""{"ip":"8.8.8.8","city":"Dhaka","country":"Bangladesh","timezone":{"id":"Asia/Dhaka"}}"""));
        Assert.Equal("Europe/Paris", ProxyControl.Read("""{"ip":"8.8.8.8","city":"Paris","country_name":"France","timezone":"Europe/Paris"}""")!.TimeZone);
        Assert.Null(ProxyControl.Read("""{"ip":"8.8.8.8","timezone":"Asia/Dhaka; rm -rf /"}"""));
        Assert.Null(ProxyControl.Read("<html>"));
        Assert.Contains('/', ProxyControl.LocalZone());
    }

    /// <summary>A small proxy that wants "me" and "secret", and a web site that only it can find.</summary>
    static async Task<string> Upstream(System.Net.Sockets.TcpListener l, bool socks)
    {
        using var c = await l.AcceptTcpClientAsync();
        var s = c.GetStream();
        var b = new byte[4096];
        string asked;
        if (socks)
        {
            await s.ReadExactlyAsync(b.AsMemory(0, 4)); await s.WriteAsync(new byte[] { 5, 2 });
            await s.ReadExactlyAsync(b.AsMemory(0, 11));
            var ok = System.Text.Encoding.ASCII.GetString(b, 2, 9) is "me\u0006secret";
            await s.WriteAsync(new byte[] { 1, (byte)(ok ? 0 : 1) });
            if (!ok) return "refused";
            await s.ReadExactlyAsync(b.AsMemory(0, 5));
            var n = b[4];
            await s.ReadExactlyAsync(b.AsMemory(0, n + 2));
            asked = System.Text.Encoding.ASCII.GetString(b, 0, n);
            await s.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
        }
        else
        {
            var head = System.Text.Encoding.ASCII.GetString(b, 0, await s.ReadAsync(b));
            asked = head.Split(' ')[1];
            if (!head.Contains("Basic bWU6c2VjcmV0")) { await s.WriteAsync("HTTP/1.1 407 No\r\n\r\n"u8.ToArray()); return "refused"; }
            await s.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray());
        }
        var got = await s.ReadAsync(b);
        await s.WriteAsync(b.AsMemory(0, got));
        return asked;
    }

    [Theory, InlineData("http"), InlineData("socks5")]
    public async Task Relay_logs_in_and_never_goes_around_the_proxy(string kind)
    {
        using var up = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        using var near = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        up.Start(); near.Start();
        int upPort = ((System.Net.IPEndPoint)up.LocalEndpoint).Port, port = ((System.Net.IPEndPoint)near.LocalEndpoint).Port;
        var text = $"{kind}://me:secret@127.0.0.1:{upPort}";
        using var end = new CancellationTokenSource();
        var run = new ProxyRelay("halka", () => ProxySpec.Parse(text)).RunAsync(near, end.Token);

        async Task<string> Ask(string send)
        {
            using var c = new System.Net.Sockets.TcpClient();
            await c.ConnectAsync("127.0.0.1", port);
            var s = c.GetStream();
            await s.WriteAsync("CONNECT only.the.proxy.knows:443 HTTP/1.1\r\n\r\n"u8.ToArray());
            var b = new byte[2048];
            var answer = System.Text.Encoding.UTF8.GetString(b, 0, await s.ReadAsync(b));
            if (!answer.Contains("200")) { return answer + System.Text.Encoding.UTF8.GetString(b, 0, await s.ReadAtLeastAsync(b, 2048, false)); }
            await s.WriteAsync(System.Text.Encoding.UTF8.GetBytes(send));
            return System.Text.Encoding.UTF8.GetString(b, 0, await s.ReadAsync(b));
        }

        var asked = Upstream(up, kind == "socks5");
        Assert.Equal("ping", await Ask("ping"));
        Assert.StartsWith("only.the.proxy.knows", await asked);

        text = $"{kind}://me:wrong!@127.0.0.1:{upPort}";
        asked = Upstream(up, kind == "socks5");
        Assert.Contains("refused the user name or password", await Ask("ping"));
        Assert.Equal("refused", await asked);

        up.Stop();
        // A Mac may still accept a connection for a moment and then drop it. What counts is that nothing gets through.
        Assert.StartsWith("HTTP/1.1 502", await Ask("ping"));
        await end.CancelAsync();
        await run;
    }
}
