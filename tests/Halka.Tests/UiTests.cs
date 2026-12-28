// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Halka.App;
using Halka.Core;

namespace Halka.Tests;

public sealed class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Renders the real window without a display. Set HALKA_SHOTS to a folder to keep the images.</summary>
public class UiTests
{
    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    internal static Task Render(string name, Action<MainViewModel, MainWindow> arrange, Action<MainViewModel, MainWindow>? check = null,
        Action<DeviceManager>? prepare = null) =>
        Session.Dispatch(() =>
        {
            var home = Directory.CreateTempSubdirectory("halka ui ").FullName;
            try
            {
                var paths = new HalkaPaths(home);
                prepare?.Invoke(new DeviceManager(paths));
                var fleet = new Fleet(paths);
                var vm = new MainViewModel(fleet, paths) { PcMemoryBytes = 32L << 30 };
                vm.Ram = vm.Rams.First(r => r.Value == "2560");
                vm.Cores = vm.CoreChoices.First(c => c.Value == "4");
                var w = new MainWindow { DataContext = vm };
                w.SetRenderScaling(2);
                // The window itself is transparent; a plain desktop colour behind it makes the kept pictures honest.
                w.Background = Avalonia.Media.Brush.Parse("#D5D9DF");
                w.Show();
                arrange(vm, w);
                Dispatcher.UIThread.RunJobs();
                using var frame = w.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("HALKA_SHOTS") is { Length: > 0 } dir && name != "") frame.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                check?.Invoke(vm, w);
                w.DataContext = null;
                w.Close();
                vm.Dispose();
            }
            finally { Directory.Delete(home, true); }
        }, CancellationToken.None);

    [Fact] public Task Setup_is_the_first_screen() => Render("setup", (_, _) => { }, (vm, _) => Assert.True(vm.IsSetup));

    [Fact]
    public Task Setup_shows_license_and_blocks_download_until_accepted() => Render("license",
        (vm, _) => { vm.SetImages([Play, Older]); vm.LicenseText = string.Join("\n\n", Enumerable.Repeat("(License text from Google appears here.)", 14)); },
        (vm, _) =>
        {
            Assert.False(vm.DownloadCommand.CanExecute(null));
            vm.Accepted = true;
            Assert.True(vm.DownloadCommand.CanExecute(null));
        });

    [Fact]
    public Task Download_progress() => Render("download", (vm, _) =>
    {
        vm.LicenseText = "(License text from Google appears here.)";
        vm.Accepted = true;
        vm.IsDownloading = true;
        vm.ShowProgress(new(SetupStage.Downloading, Play.Package, 432_000_000, 2_466_342_817));
    }, (vm, _) => Assert.Contains("432 / 2466 MB", vm.SetupLine));

    [Fact]
    public Task A_setting_leaves_what_the_terminal_changed() => Render("", (vm, _) =>
    {
        HalkaConfig.Load(vm.Paths).With("cores", "6").Save(vm.Paths);
        vm.Ram = vm.Rams.First(r => r.Value == "4096");
        Assert.Equal((4096, 6), (HalkaConfig.Load(vm.Paths).RamMb, HalkaConfig.Load(vm.Paths).Cores));
    });

    [Fact]
    public Task Keys_are_let_go_when_the_window_loses_the_keyboard() => Render("", (vm, _) =>
    {
        vm.KeyStep = 1;
        vm.PickSpot(0.5, 0.5);
        vm.MappedKey("W", true);
        vm.Phase = Phase.Running;
        Assert.True(vm.MappedKey("W", true));
        Assert.True(vm.HoldsKeys);
        vm.ReleaseKeys();
        Assert.False(vm.HoldsKeys);
    });

    [Fact]
    public Task The_icon_next_to_the_clock_hides_and_shows() => Session.Dispatch(() =>
    {
        var home = Directory.CreateTempSubdirectory("halka tray ").FullName;
        try
        {
            var fleet = new Fleet(new HalkaPaths(home));
            var w = fleet.Open(HalkaPaths.DefaultDevice);
            w.Show();
            var tray = new Tray(fleet, AppUpdater.Shared);
            fleet.Find(HalkaPaths.DefaultDevice)!.Phase = Phase.Off;
            fleet.NotifyChanged();
            string[] Texts() => tray.Menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).Select(i => i.Header!).ToArray();
            void Click(string text) => ((Avalonia.Controls.INativeMenuItemExporterEventsImplBridge)tray.Menu.Items.OfType<NativeMenuItem>().First(i => i.Header == text)).RaiseClicked();
            Assert.Equal(["Hide Halka", "Start Android 17", "Quit"], Texts());
            Click("Hide Halka");
            Assert.False(w.IsVisible);
            Click("Show Halka");
            Assert.True(w.IsVisible);
            var closed = false;
            w.Closed += (_, _) => closed = true;
            Click("Hide Halka");
            Click("Quit");
            Assert.True(closed);
            Assert.Empty(fleet.Phones);
        }
        finally { Directory.Delete(home, true); }
    }, CancellationToken.None);

    [Theory, InlineData(WindowState.Normal), InlineData(WindowState.Minimized)]
    public Task A_second_phone_never_opens_out_of_reach(WindowState first) => Session.Dispatch(() =>
    {
        var home = Directory.CreateTempSubdirectory("halka beside ").FullName;
        try
        {
            var fleet = new Fleet(new HalkaPaths(home));
            var a = fleet.Open(HalkaPaths.DefaultDevice);
            a.Show();
            // Where Windows puts a minimised window; the other one was pulled almost out of the screen.
            a.Position = first == WindowState.Minimized ? new(-32000, -32000) : a.Screens.Primary!.WorkingArea.BottomRight - new PixelPoint(20, 20);
            a.WindowState = first;
            var b = fleet.Open("second");
            if (first == WindowState.Minimized) Assert.Equal(WindowStartupLocation.CenterScreen, b.WindowStartupLocation);
            b.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(b.Screens.Primary!.WorkingArea.Contains(b.Position), b.Position.ToString());
            fleet.CloseAll();
        }
        finally { Directory.Delete(home, true); }
    }, CancellationToken.None);

    [Fact] public Task Booting() => Render("booting", (vm, _) => vm.Phase = Phase.Booting);

    [Fact] public Task Off() => Render("off", (vm, _) => vm.Phase = Phase.Off);

    [Theory, InlineData(false), InlineData(true)]
    public Task A_new_version_is_offered_over_the_phone(bool running) => Render(running ? "update-live" : "update", (vm, w) =>
    {
        vm.Phase = running ? Phase.Running : Phase.Off;
        if (running) w.Width = w.MinWidth;
        vm.Updater.Announce("9.9.9");
    }, (vm, w) =>
    {
        var offer = w.FindControl<Border>("UpdateOffer")!;
        try
        {
            Assert.True(offer.IsEffectivelyVisible);
            Assert.Contains("9.9.9", vm.Updater.Offer);
            vm.Updater.LaterCommand.Execute(null);
            Assert.False(offer.IsVisible);
            Assert.True(vm.Updater.IsWaiting);
        }
        finally { vm.Updater.IsReady = vm.Updater.IsOffered = false; vm.Updater.Status = ""; }
    });

    [Theory, InlineData(true), InlineData(false)]
    public Task An_error_can_be_reported(bool error) => Render(error ? "report" : "", (vm, _) =>
    {
        vm.Phase = Phase.Off;
        vm.Notice = "The engine stopped by itself. Try: Settings, Graphics: Without GPU.";
        vm.NoticeIsError = error;
    }, (vm, w) =>
    {
        Assert.Equal(error, w.FindControl<Button>("ReportError")!.IsEffectivelyVisible);
        Assert.Equal(error, vm.ReportLink.Contains("engine%20stopped"));
    });

    [Theory, InlineData(true), InlineData(false)]
    public Task Counting_is_asked_once(bool update) => Render("usage", (vm, _) => { vm.Phase = Phase.Off; vm.Usage.IsAsking = true; }, (vm, w) =>
    {
        var ask = w.FindControl<Border>("UsageAsk")!;
        Assert.True(ask.IsEffectivelyVisible);
        Assert.False(vm.Usage.IsAllowed);
        // "Yes" is not pressed here: it would really send.
        if (update) { vm.Updater.Announce("9.9.9"); try { Assert.False(ask.IsVisible); } finally { vm.Updater.IsReady = vm.Updater.IsOffered = false; vm.Updater.Status = ""; } return; }
        vm.Usage.NoCommand.Execute(null);
        Assert.False(ask.IsVisible);
        Assert.False(new UsageCount(vm.Paths, new HttpClient()).Allowed);
    });

    [Fact]
    public Task Settings_panel_grows_the_window() => Render("settings", (vm, _) => { vm.Phase = Phase.Off; vm.TogglePanelCommand.Execute("settings"); },
        (vm, w) =>
        {
            Assert.Equal((780 - 36) * 0.45 + 60 + 304, w.Width, 1.0); // the phone's own shape without the handle, the rail, the panel
            Assert.Matches(@"^Halka \d+\.\d+\.\d+$", vm.Updater.Version);
        });

    [Fact]
    public Task Proxy_is_saved_from_the_panel() => Render("proxy", (vm, w) =>
    {
        vm.Phase = Phase.Off;
        vm.TogglePanelCommand.Execute("sim");
        vm.ProxyText = "203.0.113.7:8080:me:secret";
        vm.ProxyStatus = "203.0.113.7\nTokyo, Japan\nAsia/Tokyo";
        Dispatcher.UIThread.RunJobs();
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Avalonia.Controls.TextBox>().First(t => t.Name == "ProxyBox").BringIntoView(new Avalonia.Rect(0, -40, 100, 340));
    }, (vm, _) =>
    {
        new ProxyControl(new EmulatorHost(vm.Paths)).SetAsync(vm.ProxyText, true, true).Wait();
        // Another setting must not undo a proxy that was set elsewhere.
        vm.Watchdog = !vm.Watchdog;
        Assert.Equal("203.0.113.7:8080:me:secret", HalkaConfig.Load(vm.Paths).Proxy);
    });

    [Fact]
    public Task The_handle_floats_above_a_running_phone_and_resizes_it() => Render("handle", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        w.Show(new Frame(72, 160, Enumerable.Repeat((byte)120, 72 * 160 * 4).ToArray()));
        Dispatcher.UIThread.RunJobs();
    }, (_, w) =>
    {
        void Press(string name) { w.FindControl<Avalonia.Controls.Button>(name)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
        Border Stage() => w.FindControl<Border>("Stage")!;
        var before = Stage().Bounds;
        // Nothing of the phone lies under the handle.
        Assert.True(w.FindControl<Border>("Handle")!.Bounds.Bottom <= before.Top);
        Press("Smaller");
        var small = Stage().Bounds;
        Assert.True(small.Height < before.Height);
        Assert.Equal(0.45, small.Width / small.Height, 0.01);
        Press("Larger");
        Assert.Equal(before.Height, Stage().Bounds.Height, 2.0);
        for (var i = 0; i < 20; i++) Press("Smaller");
        Assert.True(w.Height >= w.MinHeight);
    });

    [Theory, InlineData(0), InlineData(1)]
    public Task The_handle_stays_under_the_mouse(int turned) => Render("", (vm, w) => { vm.Phase = Phase.Running; vm.Rotation = turned; }, (vm, w) =>
    {
        void Press(string name) { w.FindControl<Avalonia.Controls.Button>(name)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
        double Middle() { var h = w.FindControl<Border>("Handle")!; return w.PointToScreen(h.TranslatePoint(new(h.Bounds.Width / 2, 0), w)!.Value).X; }
        for (var i = 0; i < 2; i++) Press("Smaller");
        w.Position = new(400, 100);
        Dispatcher.UIThread.RunJobs();
        var at = Middle();
        for (var i = 0; i < 3; i++) Press("Smaller");
        Assert.Equal(at, Middle(), 4.0);
        // An open panel does not change how small the phone may be, and minus never makes it larger.
        for (var i = 0; i < 20; i++) Press("Smaller");
        var least = w.FindControl<Border>("Stage")!.Bounds.Width;
        w.Settle();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(least, w.FindControl<Border>("Stage")!.Bounds.Width, 1.0);
        vm.TogglePanelCommand.Execute("settings");
        Dispatcher.UIThread.RunJobs();
        Press("Smaller");
        Assert.Equal(least, w.FindControl<Border>("Stage")!.Bounds.Width, 1.0);
    });

    [Fact]
    public Task A_panel_opened_in_full_screen_is_visible() => Render("full-panel", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        w.WindowState = WindowState.FullScreen;
        Dispatcher.UIThread.RunJobs();
        var width = w.Width;
        vm.TogglePanelCommand.Execute("tools");
        Dispatcher.UIThread.RunJobs();
        Assert.True(w.Width < width + 304); // not grown beyond the screen
        w.WindowState = WindowState.Normal;
    }, (_, w) =>
    {
        var stage = w.FindControl<Border>("Stage")!.Bounds;
        Assert.Equal(w.Width - 364, stage.Width, 1.0);
        Assert.Equal(0.45, stage.Width / stage.Height, 0.01);
    });

    [Fact]
    public Task Dns_is_chosen_in_the_panel() => Render("dns", (vm, w) =>
    {
        vm.Phase = Phase.Off;
        vm.TogglePanelCommand.Execute("sim");
        vm.Dns = vm.DnsChoices.First(c => c.Label.StartsWith("AdGuard"));
        Dispatcher.UIThread.RunJobs();
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Avalonia.Controls.ComboBox>().First(t => t.Name == "DnsBox").BringIntoView(new Avalonia.Rect(0, -40, 100, 340));
    }, (vm, _) =>
    {
        Assert.False(vm.DnsIsOwn);
        vm.Dns = vm.DnsChoices[^1];
        Assert.True(vm.DnsIsOwn);
        vm.DnsText = "adgard";
        vm.ApplyDnsCommand.Execute(null);
        Wait(() => !vm.ApplyDnsCommand.IsRunning);
        Assert.StartsWith("Give the name", vm.DnsStatus);
        Assert.False(vm.HasNotice);
        // Changed from the terminal: the panel shows it when it is opened again.
        new DnsControl(new EmulatorHost(vm.Paths)).SetAsync("quad9").Wait();
        vm.TogglePanelCommand.Execute("sim");
        vm.TogglePanelCommand.Execute("sim");
        Wait(() => vm.Dns!.Value == "dns.quad9.net");

        static void Wait(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
            Assert.True(done());
        }
    });

    [Theory, InlineData(0.4, 360, 800), InlineData(0.6, 540, 1200), InlineData(1.4, 720, 1600)]
    public void Streams_only_the_pixels_that_are_shown(double shown, int width, int height) =>
        Assert.Equal((width, height), MainWindow.ScaledFor(720, 1600, shown));

    [Fact]
    public void Window_stays_inside_a_small_screen()
    {
        var area = new Avalonia.PixelRect(0, 0, 1024, 720);
        Assert.Equal(677, MainWindow.HeightFor(760, 677, 516));
        Assert.Equal(760, MainWindow.HeightFor(760, 1000, 516));
        Assert.Equal(new Avalonia.PixelPoint(274, 0), MainWindow.Inside(new(297, -20), new(750, 677), area));
        Assert.Equal(new Avalonia.PixelPoint(0, 0), MainWindow.Inside(new(50, 10), new(1100, 760), area));
    }

    [Theory]
    [InlineData(370, 1015, 1015)] // pulled down only: the width follows
    [InlineData(500, 780, 1111.1)] // pulled sideways only: the height follows
    public void The_side_that_was_pulled_decides(double width, double height, double result) =>
        Assert.Equal(result, MainWindow.HeightAfterPull(new(351, 780), new(width, height), 0.45), 0.1);

    [Theory, InlineData(false, 0.45), InlineData(true, 1 / 0.45)]
    public Task No_bands_however_the_window_is_pulled(bool turned, double shape) => Render(turned ? "pulled-wide" : "pulled", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        w.Show(new Frame(72, 160, Enumerable.Repeat((byte)120, 72 * 160 * 4).ToArray()));
        if (turned) vm.Rotation = 1;
        vm.TogglePanelCommand.Execute("settings");
        Dispatcher.UIThread.RunJobs();
        (w.Width, w.Height) = (750, 1015);
    }, (_, w) =>
    {
        var stage = w.FindControl<Border>("Stage")!.Bounds;
        Assert.Equal(shape, stage.Width / stage.Height, 0.01);
        // On a slow machine the window may already have settled by itself, so its size is read, not assumed.
        Assert.True(stage.Width <= w.Width - 364 + 1 && stage.Height <= w.Height + 1);
        if (turned) return;
        w.Settle();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((w.Height - 36) * shape, w.Width - 364, 1.0);
        Assert.Equal(w.Height - 36, w.FindControl<Border>("Stage")!.Bounds.Height, 1.0);
    });

    [Fact]
    public Task Error_notice() => Render("error", (vm, _) =>
    {
        vm.Phase = Phase.Off;
        vm.Notice = EmulatorHost.ExplainInstall("INSTALL_FAILED_NO_MATCHING_ABIS");
        vm.NoticeIsError = true;
    }, (vm, _) => Assert.Equal("Off", vm.StatusText));

    [Fact]
    public void Black_below_the_status_bar_is_black_and_a_dark_page_is_not()
    {
        const int w = 72, h = 160;
        var px = GC.AllocateArray<byte>(w * h * 4, pinned: true);
        for (var i = 0; i < w * 5 * 4; i++) px[i] = 255; // the clock and the battery
        bool IsBlack() { return MainWindow.IsBlack(System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(px, 0), w, h, w * 4); }
        Assert.True(IsBlack());
        for (var y = 12; y < 18; y++) px.AsSpan(y * w * 4, w * 4).Fill(0x1F); // Chrome's bar in dark colours
        Assert.False(IsBlack());
    }

    [Fact]
    public Task Running_with_sim_panel() => Render("sim", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        vm.MemoryBytes = 2_400_000_000;
        vm.Number = "01700000000";
        vm.TogglePanelCommand.Execute("sim");
        var px = new byte[72 * 128 * 4];
        for (var i = 0; i < px.Length; i += 4) { px[i] = 0x1B; px[i + 1] = 0x4B; px[i + 2] = 0x3C; px[i + 3] = 255; }
        w.Show(new Frame(72, 128, px));
    });

    internal static readonly AndroidImage Play = new(AndroidImage.Recommended, new(SdkPart.SystemImage, "8", "https://dl.google.com/x.zip", 2_466_342_817, "aa", AndroidImage.Recommended), "0");
    internal static readonly AndroidImage Older = new("android-34;default;x86_64", new(SdkPart.SystemImage, "4", "https://dl.google.com/y.zip", 720_747_116, "bb", "android-34;default;x86_64"), "0");

    [Fact]
    public Task Devices_panel_lists_clones() => Render("devices", (vm, _) => { vm.Phase = Phase.Off; vm.SetImages([Play, Older]); vm.TogglePanelCommand.Execute("devices"); },
        (vm, _) => Assert.Equal(["halka", "halka-2", "halka-3", "office"], vm.Devices.Select(d => d.Name)),
        d => { d.Clone("halka"); d.Clone("halka"); d.Create("office", "android-34;default;x86_64"); });

    [Fact]
    public Task Tools_panel_maps_a_key() => Render("tools", (vm, _) =>
    {
        vm.Phase = Phase.Running;
        vm.TogglePanelCommand.Execute("tools");
        Assert.False(vm.MappedKey("W", true));
        vm.AddKeyCommand.Execute(null);
        Assert.True(vm.PickSpot(0.25, 0.75));
        Assert.True(vm.MappedKey("W", true));
    }, (vm, _) =>
    {
        Assert.Equal("W", vm.KeyRows.Single().Key);
        Assert.True(vm.MappedKey("w", true));
        Assert.True(vm.MappedKey("w", false));
    });

    static IEnumerable<T> Shown<T>(MainWindow w) where T : Control =>
        w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    static void Smallest(MainWindow w)
    {
        (w.Width, w.Height) = (w.MinWidth, w.MinHeight);
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public Task The_smallest_window_still_shows_the_license_and_every_button() => Render("small", (vm, w) =>
    {
        vm.SetImages([Play, Older]);
        vm.LicenseText = string.Join("\n\n", Enumerable.Repeat("(License text from Google appears here.)", 14));
        Smallest(w);
    }, (_, w) =>
    {
        Assert.True(Shown<SelectableTextBlock>(w).First(t => t.Text!.StartsWith("(License")).FindAncestorOfType<ScrollViewer>()!.Bounds.Height > 100);
        var groups = w.FindControl<Grid>("Rail")!.Children;
        Assert.True(groups[0].Bounds.Bottom <= groups[1].Bounds.Top, $"{groups[0].Bounds} {groups[1].Bounds}");
        Assert.True(groups[1].Bounds.Bottom <= w.MinHeight);
    });

    [Fact]
    public Task Messages_do_not_pile_up() => Render("messages", (vm, w) =>
    {
        vm.Phase = Phase.Off;
        Smallest(w);
        vm.Usage.IsAsking = true;
        vm.Notice = string.Join(' ', Enumerable.Repeat("There is not enough free memory to start this device.", 20));
        vm.NoticeIsError = true;
    }, (vm, w) =>
    {
        var stage = w.FindControl<Border>("Stage")!;
        var report = w.FindControl<Button>("ReportError")!;
        Assert.True(report.TranslatePoint(new(0, report.Bounds.Height), stage)!.Value.Y < stage.Bounds.Height);
        Assert.False(w.FindControl<Border>("UsageAsk")!.IsVisible);
        vm.DismissNoticeCommand.Execute(null);
        Assert.True(w.FindControl<Border>("UsageAsk")!.IsVisible);
    });

    [Fact]
    public Task Clicks_beside_a_message_reach_android() => Render("", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        w.Show(new Frame(72, 160, Enumerable.Repeat((byte)120, 72 * 160 * 4).ToArray()));
        vm.Notice = "Saved";
    }, (_, w) =>
    {
        var stage = w.FindControl<Border>("Stage")!;
        Assert.Same(w.FindControl<Image>("Screen"), Avalonia.Input.InputExtensions.InputHitTest(w, stage.TranslatePoint(new(stage.Bounds.Width / 2, 8), w)!.Value));
    });

    [Fact]
    public Task Every_button_has_a_name() => Render("", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        vm.KeyRows.Add(new("W", ""));
        foreach (var panel in new[] { "devices", "sim", "tools", "settings" })
        {
            vm.TogglePanelCommand.Execute(panel);
            Dispatcher.UIThread.RunJobs();
            foreach (var b in Shown<Button>(w).Where(b => b.TemplatedParent is null))
                Assert.False(string.IsNullOrEmpty(Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(b).GetName()), $"{panel}: {string.Join(' ', b.Classes)} {b.Bounds}");
        }
    });

    [Fact]
    public Task A_question_does_not_wait_unseen() => Render("", (vm, _) =>
    {
        vm.Phase = Phase.Running;
        vm.TogglePanelCommand.Execute("devices");
        vm.DeleteDeviceCommand.Execute(vm.Devices[1]);
        vm.DeleteDeviceCommand.Execute(vm.Devices[2]);
        Assert.Equal([false, false, true], vm.Devices.Select(d => d.Confirming));
        vm.TogglePanelCommand.Execute("tools");
        Assert.DoesNotContain(vm.Devices, d => d.Confirming);
        vm.AddKeyCommand.Execute(null);
        vm.TogglePanelCommand.Execute("tools");
        Assert.False(vm.PickSpot(0.5, 0.5));
    }, prepare: d => { d.Clone("halka"); d.Clone("halka"); });

    [Fact]
    public Task Wrong_input_is_explained() => Render("", (vm, _) =>
    {
        vm.Phase = Phase.Running;
        void Says(string start, System.Windows.Input.ICommand press)
        {
            vm.DismissNoticeCommand.Execute(null);
            press.Execute(null);
            Assert.StartsWith(start, vm.Notice);
            Assert.True(vm.HasError);
        }
        vm.Location = "Dhaka";
        Says("Write the location as two numbers", vm.ApplyLocationCommand);
        vm.Location = "123, 500";
        Says("Latitude must be", vm.ApplyLocationCommand);
        Says("Give a phone number", vm.CallCommand);
        Says("The message is empty", vm.SendSmsCommand);
        vm.DismissNoticeCommand.Execute(null);
        vm.ApplyProxyCommand.Execute(null);
        Assert.StartsWith("Write the proxy above", vm.ProxyStatus);
        Assert.False(vm.CanRemoveProxy);
        vm.RecordMacroCommand.Execute(null);
        vm.RecordMacroCommand.Execute(null);
        Assert.StartsWith("Nothing was tapped", vm.Notice);
    });

    [Fact]
    public Task Panels_show_what_the_terminal_changed() => Render("", (vm, w) =>
    {
        vm.Phase = Phase.Off;
        (HalkaConfig.Load(vm.Paths).With("ram", "5120").With("cores", "3") with { Proxy = "203.0.113.7:8080" }).Save(vm.Paths);
        vm.TogglePanelCommand.Execute("settings");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("5 GB", "3"), (vm.Ram?.Label, vm.Cores?.Label));
        Assert.Contains(Shown<ComboBox>(w), c => c.SelectedItem is Choice { Label: "5 GB" });
        vm.TogglePanelCommand.Execute("sim");
        Assert.Equal("203.0.113.7:8080", vm.ProxyText);
        Assert.True(vm.CanRemoveProxy);
        // Showing them must not have changed them.
        Assert.Equal((5120, 3), (HalkaConfig.Load(vm.Paths).RamMb, HalkaConfig.Load(vm.Paths).Cores));
    });

    [Fact]
    public Task A_recorded_macro_is_kept_when_the_phone_stops() => Render("", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        vm.RecordMacroCommand.Execute(null);
        vm.Input(new() { X = 0.5, Y = 0.5, Down = true });
        _ = vm.ShutDownAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.IsRecordingMacro);
        Assert.Single(vm.MacroNames);
    });

    [Theory, InlineData(Phase.Off), InlineData(Phase.Running)]
    public Task Panels_fit_the_usual_window_without_scrolling(Phase phase) => Render("", (vm, w) =>
    {
        vm.Phase = phase;
        vm.SetImages([Play, Older]);
        vm.Gpu = vm.Gpus.First(g => g.Value == "swiftshader_indirect");
        vm.Dns = vm.DnsChoices[^1];
        vm.ProxyStatus = "The proxy residential.proxy.example.com:10000 did not answer: " + string.Join(' ', Enumerable.Repeat("The connection was refused.", 3));
        vm.MacroNames.Add("macro 2026-12-28 10-00-00");
        foreach (var k in "WASD") vm.KeyRows.Add(new(k.ToString(), ""));
        foreach (var panel in new[] { "devices", "sim", "tools", "settings" })
        {
            vm.TogglePanelCommand.Execute(panel);
            Dispatcher.UIThread.RunJobs();
            var scroll = Shown<TextBlock>(w).First(t => t.Text == vm.PanelTitle).FindAncestorOfType<ScrollViewer>()!;
            Assert.True(scroll.Extent.Height <= scroll.Viewport.Height, $"{panel}: {scroll.Extent.Height} in {scroll.Viewport.Height}");
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width, $"{panel}: {scroll.Extent.Width} in {scroll.Viewport.Width}");
        }
    }, prepare: d => { d.Clone("halka"); d.Clone("halka"); d.Create("office", "android-34;default;x86_64"); });

    [Fact]
    public Task Every_choice_can_be_read_in_its_closed_box() => Render("", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        foreach (var panel in new[] { "sim", "settings" })
        {
            vm.TogglePanelCommand.Execute(panel);
            Dispatcher.UIThread.RunJobs();
            foreach (var box in Shown<ComboBox>(w).ToList())
                for (var i = 0; i < box.ItemCount; i++)
                {
                    box.SelectedIndex = i;
                    Dispatcher.UIThread.RunJobs();
                    var place = box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.IsEffectivelyVisible && p.Child is TextBlock);
                    using var full = new Avalonia.Media.TextFormatting.TextLayout(((TextBlock)place.Child!).Text, new(box.FontFamily), box.FontSize, null);
                    Assert.True(full.Width <= place.Bounds.Width - place.Padding.Left - place.Padding.Right + 0.5, $"{box.SelectedItem}: {full.Width} in {place.Bounds.Width}, {place.Padding}");
                }
        }
    });

    [Fact]
    public Task A_recorded_macro_is_chosen_in_the_list() => Render("macro", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        vm.TogglePanelCommand.Execute("tools");
        for (var i = 0; i < 2; i++)
        {
            vm.RecordMacroCommand.Execute(null);
            vm.Input(new() { X = 0.5, Y = 0.5, Down = true });
            vm.RecordMacroCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(vm.Macro);
            Assert.Equal(vm.Macro, Shown<ComboBox>(w).Single().SelectedItem);
        }
    });

    [Fact]
    public Task Landscape_reshapes_the_window() => Render("landscape", (vm, w) =>
    {
        vm.Phase = Phase.Running;
        w.Show(new Frame(72, 128, Enumerable.Repeat((byte)120, 72 * 128 * 4).ToArray()));
        vm.Rotation = 1;
    }, (_, w) =>
    {
        Assert.InRange((w.Width - 60) / (w.Height - 36), 2.2, 2.25);
        // The two groups of buttons must not lie on each other, however low the window is.
        w.Height = w.MinHeight;
        Dispatcher.UIThread.RunJobs();
        var groups = w.FindControl<Avalonia.Controls.Grid>("Rail")!.Children;
        Assert.True(groups[0].Bounds.Bottom <= groups[1].Bounds.Top, $"{groups[0].Bounds} {groups[1].Bounds}");
        Assert.True(groups[1].Bounds.Bottom <= w.MinHeight);
    });
}
