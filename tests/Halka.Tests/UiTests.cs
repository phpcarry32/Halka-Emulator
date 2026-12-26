using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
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

    static Task Render(string name, Action<MainViewModel, MainWindow> arrange, Action<MainViewModel, MainWindow>? check = null) =>
        Session.Dispatch(() =>
        {
            var home = Directory.CreateTempSubdirectory("halka ui ").FullName;
            try
            {
                var vm = new MainViewModel(new HalkaPaths(home)) { PcMemoryBytes = 32L << 30 };
                vm.Ram = vm.Rams.First(r => r.Value == "2048");
                vm.Cores = vm.CoreChoices.First(c => c.Value == "4");
                var w = new MainWindow { DataContext = vm };
                w.SetRenderScaling(2);
                w.Show();
                arrange(vm, w);
                Dispatcher.UIThread.RunJobs();
                using var frame = w.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("HALKA_SHOTS") is { Length: > 0 } dir) frame.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                check?.Invoke(vm, w);
                w.DataContext = null;
                w.Close();
            }
            finally { Directory.Delete(home, true); }
        }, CancellationToken.None);

    [Fact] public Task Setup_is_the_first_screen() => Render("setup", (_, _) => { }, (vm, _) => Assert.True(vm.IsSetup));

    [Fact]
    public Task Setup_shows_license_and_blocks_download_until_accepted() => Render("license",
        (vm, _) => vm.LicenseText = string.Join("\n\n", Enumerable.Repeat("(License text from Google appears here.)", 14)),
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
        vm.ShowProgress(new(SetupStage.Downloading, SdkPart.SystemImage, 432_000_000, 720_747_116));
    }, (vm, _) => Assert.Contains("432 / 721 MB", vm.SetupLine));

    [Fact] public Task Booting() => Render("booting", (vm, _) => vm.Phase = Phase.Booting);

    [Fact] public Task Off() => Render("off", (vm, _) => vm.Phase = Phase.Off);

    [Fact]
    public Task Settings_panel_grows_the_window() => Render("settings", (vm, _) => { vm.Phase = Phase.Off; vm.TogglePanelCommand.Execute("settings"); },
        (_, w) => Assert.Equal(446 + 292, w.Width));

    [Fact]
    public Task Error_notice() => Render("error", (vm, _) =>
    {
        vm.Phase = Phase.Off;
        vm.Notice = EmulatorHost.ExplainInstall("INSTALL_FAILED_NO_MATCHING_ABIS");
        vm.NoticeIsError = true;
    }, (vm, _) => Assert.Equal("Off", vm.StatusText));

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
}
