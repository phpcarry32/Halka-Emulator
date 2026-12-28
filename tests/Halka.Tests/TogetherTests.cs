// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;
using Halka.App;
using Halka.Core;

namespace Halka.Tests;

/// <summary>The window, the terminal and a start at the same moment.</summary>
public class TogetherTests
{
    [Fact]
    public async Task Settings_changed_at_the_same_moment_are_all_kept()
    {
        using var h = new TempHome();
        HalkaConfig.DefaultsForThisPc().Save(h.Paths);
        async Task Change(Func<int, Task> set, Func<int, HalkaConfig, bool> kept)
        {
            // Nobody else writes this one, so it has to be there still.
            for (var i = 0; i < 60; i++) { await set(i); Assert.True(kept(i, HalkaConfig.Load(h.Paths))); await Task.Yield(); Assert.True(kept(i, HalkaConfig.Load(h.Paths))); }
        }
        Task With(string key, int from) => Task.Run(() => Change(i => { HalkaConfig.Change(h.Paths, c => c.With(key, $"{from + i}")); return Task.CompletedTask; }, (i, c) => c.Get(key) == $"{from + i}"));
        await Task.WhenAll(With("ram", 3000), With("width", 700),
            Task.Run(() => Change(i => new DnsControl(new EmulatorHost(h.Paths)).SetAsync($"dns{i}.example.com"), (i, c) => c.Dns == $"dns{i}.example.com")),
            Task.Run(() => Change(i => new ProxyControl(new EmulatorHost(h.Paths)).SetAsync($"10.1.1.1:{i + 1}", true, true), (i, c) => c.Proxy == $"10.1.1.1:{i + 1}")));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(h.Paths.ConfigFile)!));
    }

    [Fact]
    public async Task Asking_for_the_phone_while_its_file_goes_away_is_no_error()
    {
        using var h = new TempHome();
        var host = new EmulatorHost(h.Paths);
        var text = JsonSerializer.Serialize(new RunInfo(1, 5554, 8554, DateTimeOffset.UtcNow), HalkaJson.Default.RunInfo);
        using var end = new CancellationTokenSource(1500);
        var others = Task.Run(() => { while (!end.IsCancellationRequested) { AtomicFile.Write(h.Paths.RunFile, text); AtomicFile.Delete(h.Paths.RunFile); } });
        while (!end.IsCancellationRequested) Assert.Null(host.Current());
        await others;
    }

    [LinuxFact]
    public async Task Two_starts_at_once_give_one_engine()
    {
        using var p = new FakePhone();
        p.LetStart(20);
        var c = HalkaConfig.Load(p.Paths);
        var runs = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => new EmulatorHost(p.Paths).Start(c, true))));
        Assert.Single(runs.Select(r => r.Pid).Distinct());
        Assert.Equal(1, p.Starts);
        p.Host.Kill(runs[0]);
    }

    [LinuxFact]
    public void Without_quick_start_nobody_waits_for_a_quick_start()
    {
        using var p = new FakePhone();
        p.LetStart(20);
        Directory.CreateDirectory(Path.Combine(p.Paths.AvdDir, "snapshots", "default_boot"));
        var run = p.Host.Start(HalkaConfig.Load(p.Paths) with { QuickBoot = false }, true);
        Assert.False(p.Host.IsQuickStart());
        p.Host.Kill(run);
    }

    [LinuxFact]
    public async Task A_file_that_cannot_be_used_does_not_end_the_start()
    {
        using var p = new FakePhone();
        p.Hook(FakePhone.Up);
        HalkaConfig.Change(p.Paths, c => c with { Dns = "dns.google" });
        Directory.CreateDirectory(Path.Combine(p.Paths.RunDir, "halka.dns.lock"));
        var run = p.Host.Current()!;
        Assert.Equal(run, await p.Host.WaitBootAsync(run, TimeSpan.FromMinutes(1)));
        Assert.Contains("dns.lock", p.Host.Trouble);
    }

    [LinuxFact]
    public async Task A_phone_in_use_is_not_started_over_when_Halka_finds_it_again()
    {
        using var p = new FakePhone();
        p.Hook(FakePhone.Up.Replace("Window{1 u0 home}", "null"));
        AtomicFile.Write(p.Paths.OpenFile, "quick");
        Directory.CreateDirectory(Path.Combine(p.Paths.AvdDir, "snapshots", "default_boot"));
        var run = p.Host.Current()!;
        await Task.Delay(3000);
        await new EmulatorHost(p.Paths) { QuickHome = TimeSpan.FromSeconds(1) }.WaitBootAsync(run, TimeSpan.FromSeconds(2.5));
        Assert.Equal(run, p.Host.Current());
    }

    [LinuxFact]
    public async Task A_proxy_removed_while_it_is_being_set_does_not_stay_in_Android()
    {
        using var p = new FakePhone();
        using var stop = new CancellationTokenSource();
        var proxy = new ProxyControl(p.Host);
        var relay = proxy.ServeAsync(stop.Token);
        HalkaConfig.Change(p.Paths, c => c with { Proxy = "gate.example.com:8080" });
        p.Hook("case \"$*\" in *10.0.2.2*) touch asked; while [ ! -f go ]; do sleep 0.05; done;; *zone*|*chrome*) exit 0;; esac");
        var folder = Path.GetDirectoryName(p.Paths.AdbExe)!;
        var start = proxy.ApplyAsync();
        Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => File.Exists(Path.Combine(folder, "asked")), 20000)));
        await new ProxyControl(new EmulatorHost(p.Paths)).SetAsync(null, true, true);
        File.WriteAllText(Path.Combine(folder, "go"), "");
        Assert.Null(await start);
        Assert.Equal(":0", p["http_proxy"]);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => relay);
    }

    static Task InWindow(Action<MainViewModel, FakePhone> act) => UiTests.Render("", (_, _) =>
    {
        using var p = new FakePhone();
        using var vm = new MainViewModel(new Fleet(p.Paths), p.Paths);
        act(vm, p);
    });

    static void Until(Func<bool> done, int ms = 20000)
    {
        for (var t = Stopwatch.StartNew(); !done() && t.ElapsedMilliseconds < ms; Thread.Sleep(10)) Dispatcher.UIThread.RunJobs();
        Assert.True(done());
    }

    [LinuxFact]
    public Task Touches_fit_the_phone_that_runs_not_the_settings_for_the_next_start() => InWindow((vm, p) =>
    {
        var run = p.Host.Current()!;
        AtomicFile.Write(p.Paths.RunFile, JsonSerializer.Serialize(run with { Width = 720, Height = 1600 }, HalkaJson.Default.RunInfo));
        vm.Phase = Phase.Off;
        _ = vm.InitAsync();
        HalkaConfig.Change(p.Paths, c => c.With("width", "1080").With("height", "2400"));
        vm.TogglePanelCommand.Execute("settings");
        Assert.Equal(1080, vm.Config.Width);
        Assert.Equal((720, 1600), vm.ScreenSize);
        Assert.Equal(720, vm.ScreenWidth);
        p.TurnOff();
        var off = vm.ShutDownAsync();
        Until(() => off.IsCompleted);
        Assert.Equal((1080, 2400), vm.ScreenSize);
    });

    [LinuxFact]
    public Task A_start_can_be_stopped_from_its_first_moment() => InWindow((vm, p) =>
    {
        p.LetStart(3);
        vm.Phase = Phase.Off;
        var connected = 0;
        vm.Connected += (_, _) => connected++;
        Task start, again, stop;
        Directory.CreateDirectory(p.Paths.RunDir);
        using (File.Open(Path.Combine(p.Paths.RunDir, "start.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            start = vm.TogglePowerCommand.ExecuteAsync(null);
            Assert.True(vm.IsLive);
            Assert.True(vm.TogglePowerCommand.CanExecute(null));
            again = vm.StartAsync();
            stop = vm.ShutDownAsync();
        }
        Until(() => start.IsCompleted && again.IsCompleted && stop.IsCompleted);
        Assert.Equal((Phase.Off, 0, 1), (vm.Phase, connected, p.Starts));
        Assert.Null(p.Host.Current());
        Assert.False(vm.HasNotice, vm.Notice);
    });

    static RunInfo StartedAgain(FakePhone p)
    {
        // Another program found it silent, ended it and started it again.
        p.TurnOff();
        p.TurnOn();
        return p.Host.Current()!;
    }

    [LinuxFact]
    public void Ending_an_old_engine_does_not_lose_the_one_started_since()
    {
        using var p = new FakePhone();
        var old = p.Host.Current()!;
        var now = StartedAgain(p);
        p.Host.Kill(old);
        Assert.Equal(now, p.Host.Current());
    }

    [LinuxFact]
    public async Task A_phone_started_again_while_a_stop_ends_is_not_lost()
    {
        using var p = new FakePhone();
        using var console = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        console.Start();
        AtomicFile.Write(p.Paths.RunFile, JsonSerializer.Serialize(p.Host.Current()! with { ConsolePort = ((System.Net.IPEndPoint)console.LocalEndpoint).Port }, HalkaJson.Default.RunInfo));
        var stop = p.Host.StopAsync();
        using var c = await console.AcceptTcpClientAsync();
        using var to = new StreamWriter(c.GetStream()) { AutoFlush = true };
        using var from = new StreamReader(c.GetStream());
        await to.WriteAsync("Android Console\r\nOK\r\n");
        while (await from.ReadLineAsync() is { } line && line != "kill") await to.WriteAsync("OK\r\n");
        await to.WriteAsync("OK: killing emulator, bye bye\r\n");
        var now = StartedAgain(p);
        await stop.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(now, p.Host.Current());
    }

    [LinuxFact]
    public void A_start_that_cannot_be_written_down_leaves_no_engine_behind()
    {
        using var p = new FakePhone();
        p.LetStart(20);
        var c = HalkaConfig.Load(p.Paths);
        // The run file cannot be written, so nobody could find the engine again.
        Directory.CreateDirectory(p.Paths.RunFile);
        Assert.ThrowsAny<Exception>(() => p.Host.Start(c, true));
        Assert.DoesNotContain(Process.GetProcessesByName("emulator"), x => File.ReadAllText($"/proc/{x.Id}/cmdline").Contains(p.Paths.Home));
    }

    [LinuxFact]
    public void An_engine_that_cannot_be_run_costs_no_quick_start()
    {
        using var p = new FakePhone();
        p.LetStart(20);
        var c = HalkaConfig.Load(p.Paths);
        File.WriteAllText(p.Paths.WrittenFile, "");
        // Longer than the system allows for one argument, so that starting fails before the engine runs.
        Assert.ThrowsAny<Exception>(() => p.Host.Start(c with { Gpu = new string('x', 1 << 20) }, true));
        Assert.Equal(0, p.Starts);
        Assert.False(p.Host.MustStartFresh);
        Assert.True(File.Exists(p.Paths.WrittenFile));
    }

    [LinuxFact]
    public void Only_another_holder_of_a_lock_is_waited_for()
    {
        using var h = new TempHome();
        Directory.CreateDirectory(h.Paths.RunDir);
        var file = Path.Combine(h.Paths.RunDir, h.Paths.Device + ".config.lock");
        // Stands for a disk that refuses to write.
        File.CreateSymbolicLink(file, "/proc/nowhere/lock");
        var t = Stopwatch.StartNew();
        Assert.ThrowsAny<IOException>(() => HalkaConfig.Change(h.Paths, c => c));
        Assert.True(t.ElapsedMilliseconds < 2000);
        File.Delete(file);
        using (File.Open(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.Contains("Try again", Assert.Throws<HalkaException>(() => HalkaConfig.Change(h.Paths, c => c)).Message);
    }

    [LinuxFact]
    public Task Stopped_from_the_terminal_while_it_starts_is_no_error() => InWindow((vm, p) =>
    {
        p.Hook("[ \"$2\" = sys.boot_completed ] && exit; [ \"$*\" = 'shell echo up' ] && exit 1");
        vm.Phase = Phase.Off;
        var start = vm.InitAsync();
        Until(() => p.Calls > 0);
        Assert.Equal(Phase.Booting, vm.Phase);
        // What StopAsync does in the terminal: the engine ends, and a moment later its file goes.
        p.TurnOff();
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 500; Thread.Sleep(10)) Dispatcher.UIThread.RunJobs();
        File.Delete(p.Paths.RunFile);
        Until(() => start.IsCompleted);
        Assert.Equal(Phase.Off, vm.Phase);
        Assert.False(vm.HasNotice, vm.Notice);
    });

    [LinuxFact]
    public async Task A_phone_that_closes_by_itself_while_starting_is_still_an_error()
    {
        using var p = new FakePhone();
        var run = p.Host.Current()!;
        p.TurnOff();
        Assert.Contains("closed while starting", (await Assert.ThrowsAsync<HalkaException>(() => p.Host.WaitBootAsync(run, TimeSpan.FromMinutes(1)))).Message);
    }

    [LinuxFact]
    public async Task The_watchdog_leaves_a_phone_alone_that_is_being_stopped()
    {
        using var p = new FakePhone();
        p.LetStart(60);
        p.TurnOn();
        p.TurnOff(); // gone, but the one who stops it has not taken its file away yet
        File.WriteAllText(p.Paths.RunFile.Replace(".json", ".stopping"), "");
        var starts = p.Starts;
        using var end = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.Host.WatchAsync(true, _ => { }, end.Token));
        Assert.Equal(starts, p.Starts);
    }

    [Fact]
    public Task After_a_restart_only_the_new_picture_is_drawn() => UiTests.Render("", (vm, _) =>
    {
        void Pump(int ms) { for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; Thread.Sleep(5)) Dispatcher.UIThread.RunJobs(); }
        Delegate Event(string name) => (Delegate)typeof(MainViewModel).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(vm)!;
        using var session = new CancellationTokenSource();
        using var silent = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        silent.Start();
        // Nobody listens there any more, so its loop is mostly waiting for the next try.
        Event("Connected").DynamicInvoke(new RunInfo(1, 5554, 1, DateTimeOffset.UtcNow), session.Token);
        Pump(300);
        Event("Disconnected").DynamicInvoke();
        Event("Connected").DynamicInvoke(new RunInfo(2, 5554, ((System.Net.IPEndPoint)silent.LocalEndpoint).Port, DateTimeOffset.UtcNow), session.Token);
        var now = vm.Client;
        Assert.NotNull(now);
        Pump(1500);
        Assert.Same(now, vm.Client);
        session.Cancel();
        Pump(50);
    });

    [LinuxFact]
    public Task A_phone_quickly_stopped_and_started_from_the_terminal_is_shown_again() => InWindow((vm, p) =>
    {
        p.Hook(FakePhone.Up);
        vm.Phase = Phase.Off;
        var shown = new List<int>();
        vm.Connected += (r, _) => shown.Add(r.Pid);
        _ = vm.InitAsync();
        Until(() => vm.IsRunning);
        var first = p.Engine;
        p.TurnOff();
        p.TurnOn();
        Until(() => shown.Count == 2 && vm.IsRunning);
        Assert.Equal([first, p.Engine], shown);
        p.TurnOff();
        var off = vm.ShutDownAsync();
        Until(() => off.IsCompleted);
    });

    [LinuxFact]
    public Task A_proxy_that_does_not_work_says_that_it_stays() => InWindow((vm, p) =>
    {
        p.Hook("exit 1");
        vm.Phase = Phase.Running;
        vm.ProxyText = "203.0.113.7:99999";
        vm.ApplyProxyCommand.Execute(null);
        Until(() => !vm.ApplyProxyCommand.IsRunning);
        Assert.DoesNotContain(vm.L["proxyStays"], vm.ProxyStatus);
        vm.ProxyText = "203.0.113.7:8080";
        vm.ApplyProxyCommand.Execute(null);
        Until(() => !vm.ApplyProxyCommand.IsRunning);
        Assert.EndsWith(vm.L["proxyStays"], vm.ProxyStatus);
        Assert.True(vm.CanRemoveProxy);
    });

    [LinuxFact]
    public async Task A_phone_that_hangs_does_not_take_minutes_to_stop()
    {
        using var p = new FakePhone();
        // The engine takes the call and never says a word.
        using var silent = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        silent.Start();
        AtomicFile.Write(p.Paths.RunFile, JsonSerializer.Serialize(p.Host.Current()! with { ConsolePort = ((System.Net.IPEndPoint)silent.LocalEndpoint).Port }, HalkaJson.Default.RunInfo));
        var time = Stopwatch.StartNew();
        await new EmulatorHost(p.Paths) { AskToStop = TimeSpan.FromSeconds(1) }.StopAsync();
        Assert.Null(p.Host.Current());
        Assert.InRange(time.Elapsed.TotalSeconds, 0, 16);
    }

    [LinuxFact]
    public Task A_phone_turned_off_while_the_watchdog_restarts_it_stays_off() => InWindow((vm, p) =>
    {
        p.LetStart(12);
        p.Hook(FakePhone.Up);
        p.TurnOn();
        vm.Phase = Phase.Off;
        _ = vm.InitAsync();
        Until(() => vm.Phase == Phase.Running);
        Task off;
        // The restart is held up between the end of the old engine and the start of the new one.
        using (new FileStream(Path.Combine(p.Paths.RunDir, "start.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            p.TurnOff();
            Until(() => p.Host.WasStopped, 40000);
            off = vm.ShutDownAsync();
            for (var i = 0; i < 50; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        }
        Until(() => off.IsCompleted && p.Starts == 2, 60000);
        // An engine that nobody waited for is written down a moment after its start.
        for (var i = 0; i < 200; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Assert.Equal(Phase.Off, vm.Phase);
        Assert.Null(p.Host.Current());
    });
}
