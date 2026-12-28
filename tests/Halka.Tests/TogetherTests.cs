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
}
