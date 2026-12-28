// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Halka.Core;

namespace Halka.App;

public enum Phase { Setup, Off, Booting, Running, Stopping }

public sealed record Choice(string Value, string Label) { public override string ToString() => Label; }

/// <summary>One line of the device list.</summary>
public partial class DeviceRow(string name, string kind, bool running, bool isOriginal) : ObservableObject
{
    public string Name => name;
    public string Kind => kind;
    public bool Running => running;
    public Avalonia.Media.Imaging.Bitmap Photo => Photos.For(name, 96);
    public bool Stopped => !running;
    public bool CanDelete => !running && !isOriginal;
    static readonly Strings L = new();
    // Each row's buttons say which device they are for, also to a screen reader.
    public string OpenTip => $"{L["open"]} {name}";
    public string CloneTip => $"{L["clone"]} {name}";
    public string DeleteTip => $"{L["delete"]} {name}";
    [ObservableProperty] private bool _confirming;
}

public sealed record KeyRow(string Key, string Spot) { public string RemoveTip => $"{new Strings()["remove"]} {Key}"; }
public sealed record SetupItem(string Name, string Size);

public partial class MainViewModel : ObservableObject, IDisposable
{
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly Fleet _fleet;
    readonly EmulatorHost _host;
    readonly SdkManager _sdk;
    CancellationTokenSource? _session;
    CancellationTokenSource? _setup;
    CancellationTokenSource? _noticeTimer;

    public MainViewModel(Fleet fleet, HalkaPaths paths)
    {
        _fleet = fleet;
        _host = new(paths);
        _sdk = new(paths, Http);
        try { _config = HalkaConfig.Load(paths); }
        catch (HalkaException e) { _config = HalkaConfig.DefaultsForThisPc(); _notice = e.Message; _noticeIsError = true; }
        _phase = paths.HasImage(_config.Image) ? Phase.Off : Phase.Setup;
        BuildChoices();
        DnsChoices = [new(DnsControl.Off, L["dnsAuto"]), .. DnsControl.Known.Select(k => new Choice(k.Host, k.Title)), new("", L["dnsOwn"])];
        ReadDns();
        ReadProxy();
        RefreshDevices();
        RefreshMacros();
        RefreshKeys();
        _fleet.Changed += OnFleetChanged;
        _ = SendInputAsync();
    }

    public string Title => _host.Paths.Device == HalkaPaths.DefaultDevice ? "Halka Emulator" : $"{_host.Paths.Device} - Halka";
    public string DeviceName => _host.Paths.Device;

    public void Dispose()
    {
        _fleet.Changed -= OnFleetChanged;
        _input.Writer.TryComplete();
        _macroRun?.Cancel();
        _setup?.Cancel();
    }

    void OnFleetChanged() => Dispatcher.UIThread.Post(() => { RefreshDevices(); RefreshMacros(); OnPropertyChanged(nameof(Sync)); });

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Facts), nameof(Headline), nameof(RamGb), nameof(Watchdog), nameof(QuickBoot), nameof(CanRemoveProxy), nameof(ScreenWidth), nameof(ScreenHeight))]
    private HalkaConfig _config;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsOff), nameof(IsBusy), nameof(IsRunning), nameof(IsLive), nameof(StatusText), nameof(StatusBrush), nameof(ShowPlaceholder))]
    [NotifyPropertyChangedFor(nameof(CanSetDns), nameof(CanRemoveProxy))]
    private Phase _phase;

    public bool IsSetup => Phase == Phase.Setup;
    public bool IsOff => Phase == Phase.Off;
    public bool IsBusy => Phase is Phase.Booting or Phase.Stopping;
    public bool IsRunning => Phase == Phase.Running;
    public bool IsLive => Phase is Phase.Booting or Phase.Running;
    public bool ShowPlaceholder => IsOff || IsBusy;

    public string StatusText => Phase switch
    {
        Phase.Booting => L[Directory.Exists(Path.Combine(_host.Paths.AvdDir, "snapshots", "default_boot")) ? "booting" : "firstStart"], Phase.Running => L["running"], Phase.Stopping => L["stopping"],
        Phase.Setup => L["setupTitle"], _ => L["off"],
    };

    public IBrush StatusBrush => new SolidColorBrush(Color.Parse(Phase switch
    {
        Phase.Running => "#4CC38A", Phase.Booting or Phase.Stopping => "#F0A33C", _ => "#E9EAEC",
    }));

    public Strings L { get; } = new();
    public AppUpdater Updater => AppUpdater.Shared;
    public UsageQuestion Usage => _fleet.Usage;
    public HalkaPaths Paths => _host.Paths;

    // ---- memory "weight" ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WeightText), nameof(WeightPercent))] private long _memoryBytes;
    static readonly long PcTotal = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    public long PcMemoryBytes { get; set; } = PcTotal;
    public string WeightText => string.Create(CultureInfo.InvariantCulture, $"{MemoryBytes / 1073741824.0:0.0} / {PcMemoryBytes / 1073741824.0:0} GB");
    public double WeightPercent => 100.0 * MemoryBytes / PcMemoryBytes;
    public string RamGb => string.Create(CultureInfo.InvariantCulture, $"{Config.RamMb / 1024.0:0.#} GB");
    public string Headline => AndroidImage.AndroidOf(Config.Image!) is { } a ? $"Android {a}" : "Android";
    public string Facts => (AndroidImage.TypeOf(Config.Image!) switch { "play" => "with Google Play\n", "google" => "with Google services\n", _ => "" }) + $"{RamGb} memory, {Config.Cores} {L["coresUnit"]}";
    public Avalonia.Media.Imaging.Bitmap Photo => Photos.For(DeviceName, 720);
    /// <summary>The original phone needs no label; clones show their name.</summary>
    public string Label => DeviceName == HalkaPaths.DefaultDevice ? "halka" : DeviceName;

    // ---- notices ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotice), nameof(HasError))] private string? _notice;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private bool _noticeIsError;
    public bool HasNotice => !string.IsNullOrEmpty(Notice);
    public bool HasError => HasNotice && NoticeIsError;

    void Say(string text, bool error = false)
    {
        NoticeIsError = error;
        Notice = text;
        _noticeTimer?.Cancel();
        // Errors stay until dismissed, so there is time to read them.
        if (error) return;
        var cts = _noticeTimer = new();
        _ = Task.Delay(4000, cts.Token).ContinueWith(t => { if (!t.IsCanceled) Dispatcher.UIThread.Post(() => Notice = null); }, TaskScheduler.Default);
    }

    [RelayCommand] void DismissNotice() => Notice = null;

    /// <summary>The report page with what is known filled in, and with the error if one is on screen.</summary>
    public string ReportLink => ProblemReport.Link(AppUpdater.Number, Config, HasNotice && NoticeIsError ? Notice : null);

    [RelayCommand]
    Task ReportAsync() => Try(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReportLink) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    });

    async Task Try(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (HalkaException e) { Say(e.Message, true); }
        catch (InvalidDataException) { Say(L["badFile"], true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or HttpRequestException)
        { Say($"{L["failed"]}: {e.Message}", true); }
    }

    // ---- side panel ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PanelOpen), nameof(SimOpen), nameof(SettingsOpen), nameof(DevicesOpen), nameof(ToolsOpen), nameof(PanelTitle))] private string _panel = "";
    public bool PanelOpen => Panel != "";
    public bool SimOpen => Panel == "sim";
    public bool DevicesOpen => Panel == "devices";
    public bool ToolsOpen => Panel == "tools";
    public bool SettingsOpen => Panel == "settings";
    public string PanelTitle => PanelOpen ? L[Panel] : "";
    [RelayCommand]
    void TogglePanel(string name)
    {
        Panel = Panel == name ? "" : name;
        if (DevicesOpen) _ = Try(LoadImagesAsync);
        if (SimOpen) { _ = Try(RefreshProxy); _ = Try(RefreshDnsAsync); }
        if (SettingsOpen) _ = Try(() => { ReadConfig(); return Task.CompletedTask; });
    }

    // A question that was left unanswered must not wait, unseen, for the next click.
    partial void OnPanelChanged(string value)
    {
        if (!ToolsOpen) KeyStep = 0;
        foreach (var d in Devices) d.Confirming = false;
    }

    // ---- setup ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLicense), nameof(NeedsLicense))] private string? _licenseText;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(DownloadCommand))] private bool _accepted;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotDownloading)), NotifyCanExecuteChangedFor(nameof(DownloadCommand))] private bool _isDownloading;
    [ObservableProperty] private double _setupPercent;
    [ObservableProperty] private string _setupLine = "";
    /// <summary>Android versions to choose from. Starts with what is known without asking Google.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShownImages))] private List<AndroidImage> _images = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShownImages))] private bool _showAllImages;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SetupItems)), NotifyCanExecuteChangedFor(nameof(DownloadCommand)), NotifyCanExecuteChangedFor(nameof(NewDeviceCommand))]
    private AndroidImage? _chosenImage;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImages))] private bool _imagesLoaded;
    public bool HasImages => ImagesLoaded;

    public List<AndroidImage> ShownImages => ShowAllImages ? Images
        : [.. Images.Where(i => !(AndroidImage.IsBeta(i.Id) || AndroidImage.HasLargePages(i.Id) || i.Id.Contains("-ext")))];

    partial void OnShowAllImagesChanged(bool value) => ChosenImage ??= ShownImages.FirstOrDefault();

    public void SetImages(List<AndroidImage> images)
    {
        Images = images;
        ImagesLoaded = images.Count > 0;
        var want = IsSetup ? Config.Image : AndroidImage.Recommended;
        ChosenImage = ShownImages.FirstOrDefault(i => i.Id == want) ?? ShownImages.FirstOrDefault();
    }

    async Task LoadImagesAsync() { if (!ImagesLoaded) SetImages(await _sdk.ImagesAsync()); }

    public SetupItem[] SetupItems =>
    [
        new(ChosenImage?.Title ?? AndroidImage.TitleOf(Config.Image!), ChosenImage?.Size ?? ""),
        .. _host.Paths.IsInstalled ? Array.Empty<SetupItem>() : [new(L["Emulator"], "457 MB"), new(L["PlatformTools"], "8 MB")],
    ];
    public bool HasLicense => LicenseText is not null;
    public bool NeedsLicense => LicenseText is null;
    public bool NotDownloading => !IsDownloading;
    bool CanDownload => Accepted && ChosenImage is not null && !IsDownloading;

    [RelayCommand] Task LoadLicense() => Try(async () => { await LoadImagesAsync(); LicenseText = await _sdk.FetchLicenseAsync(); });

    [RelayCommand(CanExecute = nameof(CanDownload))]
    Task Download() => Try(async () =>
    {
        IsDownloading = true;
        (SetupLine, SetupPercent) = (L["proxyTrying"], 0);
        _setup = new();
        try
        {
            _sdk.AcceptedLicense = SdkCatalog.LicenseHash(LicenseText!);
            var image = ChosenImage!;
            _fleet.Devices.SetImage(DeviceName, image.Id);
            Config = HalkaConfig.Load(_host.Paths);
            var packages = await _sdk.SetupPackagesAsync(image, _setup.Token);
            await _sdk.InstallAsync(packages, new Progress<SetupProgress>(ShowProgress), _setup.Token);
            Phase = Phase.Off;
            _fleet.NotifyChanged();
        }
        finally { IsDownloading = false; }
    });

    [RelayCommand] void PauseDownload() => _setup?.Cancel();

    public void ShowProgress(SetupProgress p)
    {
        SetupPercent = p.Total > 0 ? 100.0 * p.Done / p.Total : 0;
        var size = p.Stage == SetupStage.Downloading ? $"  {p.Done / 1e6:0} / {p.Total / 1e6:0} MB" : "";
        SetupLine = $"{p.Package.Title}: {L["stage" + p.Stage]}{size}";
    }

    // ---- power ----
    public event Action<RunInfo, CancellationToken>? Connected;
    public event Action? Disconnected;

    public Task InitAsync(bool start = false) => Try(async () =>
    {
        // Another window may have finished the download since this one was created.
        if (Phase == Phase.Setup && _host.Paths.HasImage(Config.Image)) Phase = Phase.Off;
        // Reattach when the device was left running or was started from the terminal.
        if (Phase == Phase.Setup)
        {
            // Offers the versions right away; without internet the license button reports the problem.
            try { await LoadImagesAsync(); } catch (HalkaException) { }
        }
        else if (Phase == Phase.Off && _host.Current() is { } r) await AttachAsync(r);
        else if (Phase == Phase.Off && start) await StartNowAsync();
    });

    public Task StartAsync() => InitAsync(true);

    async Task StartNowAsync()
    {
        // What went wrong before is over; if it happens again it is said again.
        if (HasError) Notice = null;
        ReadConfig();
        // Shown as starting from the first moment: it can be stopped, a second start waits for nothing, and a closed window leaves no phone behind.
        Phase = Phase.Booting;
        _begun = Environment.TickCount64;
        var launch = Task.Run(() => _host.Start(Config, embedded: true));
        _launch = launch;
        RunInfo run;
        try { run = await launch; }
        catch { if (Phase == Phase.Booting) Phase = Phase.Off; throw; }
        if (Phase == Phase.Booting) await AttachAsync(run);
    }
    Task _launch = Task.CompletedTask, _watch = Task.CompletedTask;
    long _begun = -1000;

    /// <summary>The settings may have been changed from the terminal since this window opened.</summary>
    void ReadConfig()
    {
        Config = HalkaConfig.Load(_host.Paths);
        ShowConfig();
    }

    // The start lasts until Android is up, and it must be possible to stop it before that.
    [RelayCommand(AllowConcurrentExecutions = true)]
    Task TogglePower() => Try(async () =>
    {
        if (Phase == Phase.Off) await StartNowAsync();
        // The second half of a double click is no wish to stop.
        else if (IsLive && Environment.TickCount64 - _begun > 600) await ShutDownAsync();
    });

    volatile bool _inUse = true;
    public void InUse(bool inUse) { _inUse = inUse; _ = Task.Run(() => _host.Prefer(inUse)); }

    Task _stopping = Task.CompletedTask;
    /// <summary>Whoever asks while the phone is already stopping waits for that same stop.</summary>
    public Task ShutDownAsync() => IsLive ? _stopping = StopNowAsync() : _stopping;

    async Task StopNowAsync()
    {
        Phase = Phase.Stopping;
        EndSession();
        try
        {
            // An engine that is only just being started could not be found yet.
            await Task.WhenAny(_launch);
            // The same for one that the watchdog is just starting again: it would run on, unseen.
            await Task.WhenAny(_watch);
            await _host.StopAsync();
        }
        finally { Phase = Phase.Off; _fleet.NotifyChanged(); }
    }

    public void WarnBlack() => Say(L[Config.Gpu switch { "swiftshader_indirect" => "blackAnyway", HalkaConfig.NoVulkan => "blackStill", _ => "black" }], true);

    /// <returns>True when Chrome is in front and the person was told what helps.</returns>
    public async Task<bool> WarnBlackChromeAsync()
    {
        var session = _session;
        if (!await _host.IsChromeInFrontAsync() || !IsRunning || session != _session) return false;
        Say(L["blackChrome"], true);
        return true;
    }

    void EndSession()
    {
        _session?.Cancel();
        _session = null;
        RunningScreen = null;
        MemoryBytes = 0;
        IsRecordingScreen = false;
        KeyStep = 0;
        _macroRun?.Cancel();
        // Its button is out of reach while the phone is off, so what was recorded is kept now.
        if (IsRecordingMacro) RecordMacroCommand.Execute(null);
        Disconnected?.Invoke();
    }

    async Task AttachAsync(RunInfo r)
    {
        Phase = Phase.Booting;
        RunningScreen = r.ScreenOr(Config);
        var session = _session = new();
        var ct = session.Token;
        Connected?.Invoke(r, ct);
        _ = PollMemoryAsync(ct);
        _fleet.NotifyChanged();
        try
        {
            r = await _host.WaitBootAsync(r, WatchdogPolicy.BootLimit, ct);
            // Turned off in the very last moment of the start: it must not come back as "running".
            ct.ThrowIfCancellationRequested();
            _shown = r.Pid;
            Phase = Phase.Running;
            if (_host.Trouble is { } trouble) Say(trouble, true);
            _ = PollRotationAsync(r, ct);
        }
        // Stopped from the terminal.
        catch (StoppedException) when (!ct.IsCancellationRequested) { ShowOff(); return; }
        catch (HalkaException) when (!ct.IsCancellationRequested)
        {
            EndSession();
            _host.Kill(_host.Current() ?? r);
            Phase = Phase.Off;
            _fleet.NotifyChanged();
            throw;
        }
        if (Config.Watchdog) _watch = Try(() => _host.WatchAsync(true, a => Dispatcher.UIThread.Post(() => OnWatchdog(a, session)), ct));
    }

    void ShowOff() { EndSession(); Phase = Phase.Off; _fleet.NotifyChanged(); }

    void OnWatchdog(WatchdogAction a, CancellationTokenSource session)
    {
        if (_session != session) return;
        if (a == WatchdogAction.GiveUp)
        {
            EndSession();
            if (_host.Current() is { } r) _host.Kill(r);
            Phase = Phase.Off;
            _fleet.NotifyChanged();
            Say(L["gaveup"], true);
            return;
        }
        Say(L["restarted"]);
        if (_host.Current() is not { } again) return;
        Phase = Phase.Booting;
        RunningScreen = again.ScreenOr(Config);
        Disconnected?.Invoke();
        Connected?.Invoke(again, session.Token);
        _ = Try(async () =>
        {
            RunInfo r;
            try { r = await _host.WaitBootAsync(again, WatchdogPolicy.BootLimit, session.Token); }
            catch (StoppedException) when (_session == session) { ShowOff(); return; }
            session.Token.ThrowIfCancellationRequested();
            _shown = r.Pid;
            Phase = Phase.Running;
        });
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScreenWidth), nameof(ScreenHeight))] private (int Width, int Height)? _runningScreen;
    /// <summary>Of the phone that runs. A size changed in the settings meanwhile would send every touch to a wrong place.</summary>
    public (int Width, int Height) ScreenSize => RunningScreen ?? (Config.Width, Config.Height);
    public double ScreenWidth => ScreenSize.Width;
    public double ScreenHeight => ScreenSize.Height;

    /// <summary>0 to 3 quarter turns, as Android reports them. Apps such as games turn the screen on their own.</summary>
    [ObservableProperty] private int _rotation;

    async Task PollRotationAsync(RunInfo r, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var res = await _host.AdbAsync(r, TimeSpan.FromSeconds(10), ct, "shell", "dumpsys display | grep -m1 -o 'mCurrentOrientation=[0-3]'");
                    if (res.Text.Length > 0 && char.IsDigit(res.Text[^1])) Rotation = res.Text[^1] - '0';
                }
                catch (HalkaException) { }
                // Each look costs a little on both sides, so a phone in the background is asked less often.
                await Task.Delay(_inUse ? 1500 : 6000, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>The engine whose picture the window shows.</summary>
    int _shown;

    async Task PollMemoryAsync(CancellationToken ct)
    {
        int gone = 0, other = 0;
        while (!ct.IsCancellationRequested)
        {
            var (m, run) = await Task.Run(() => (_host.MemoryBytes(), _host.Current()), CancellationToken.None);
            if (ct.IsCancellationRequested) return;
            // It may have been started again from elsewhere, with new settings.
            if (run is { Width: > 0 }) RunningScreen = run.ScreenOr(Config);
            MemoryBytes = m;
            // Stopped from the terminal, or gone with nobody watching it: show that it is off. A restart takes a moment, so look more than once.
            gone = IsRunning && run is null && (!Config.Watchdog || _host.WasStopped) ? gone + 1 : 0;
            if (gone == 3) { ShowOff(); return; }
            // Stopped and started from the terminal faster than that: it is another engine, maybe on other ports, and the picture would stand still for ever.
            // The watchdog's own restart says so by itself within a moment.
            other = IsRunning && run is not null && run.Pid != _shown ? other + 1 : 0;
            if (other == 2) { EndSession(); _ = Try(() => AttachAsync(run!)); return; }
            try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { return; }
        }
    }

    // ---- device actions ----
    /// <summary>Installs apps and copies every other file to the device's Download folder.</summary>
    public Task TakeFilesAsync(IReadOnlyList<string> files) => Try(async () =>
    {
        var problems = new List<string>();
        foreach (var f in files.Where(File.Exists))
        {
            var app = EmulatorHost.Installable.Contains(Path.GetExtension(f).ToLowerInvariant());
            Hold($"{L["installing"]}: {Path.GetFileName(f)}");
            // One file that cannot be used must not hold up the others.
            try { if (app) await _host.InstallApkAsync(f); else await _host.PushAsync(f); }
            catch (HalkaException e) { problems.Add($"{Path.GetFileName(f)}: {e.Message}"); continue; }
            Say($"{L[app ? "installed" : "copied"]}: {Path.GetFileName(f)}");
        }
        if (problems.Count > 0) throw new HalkaException(string.Join('\n', problems));
    });

    void Hold(string text) { Say(text); _noticeTimer?.Cancel(); }

    [RelayCommand] Task Screenshot() => Try(async () => Say($"{L["saved"]}: {await _host.ScreenshotAsync()}"));

    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private Choice? _network;
    [ObservableProperty] private double _signal = 4;
    [ObservableProperty] private double _battery = 100;
    [ObservableProperty] private string _location = "23.8103, 90.4125";

    Task Send(params string[] commands) => Try(async () => { await _host.ConsoleAsync(default, commands); Say(L["sent"]); });

    [RelayCommand] Task SendSms() => Try(async () => { await _host.ConsoleAsync(default, ConsoleCommands.Sms(Number, Message)); Message = ""; Say(L["sent"]); });
    [RelayCommand] Task Call() => Try(async () => await Send(ConsoleCommands.Call(Number)));
    [RelayCommand] Task HangUp() => Try(async () => await Send(ConsoleCommands.HangUp(Number)));
    [RelayCommand] Task ApplyRadio() => Try(async () =>
        await Send([.. ConsoleCommands.Network(Network?.Value ?? "full"), ConsoleCommands.Signal((int)Signal), .. ConsoleCommands.Battery((int)Battery)]));
    public IReadOnlyList<Choice> DnsChoices { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DnsIsOwn))] private Choice? _dns;
    [ObservableProperty] private string _dnsText = "";
    [ObservableProperty] private string _dnsStatus = "";
    public bool DnsIsOwn => Dns?.Value == "";

    void ReadDns() => ShowDns(Config.Dns ?? DnsControl.Off);
    void ShowDns(string now)
    {
        Dns = DnsChoices.FirstOrDefault(c => c.Value == now) ?? DnsChoices[^1];
        DnsText = DnsIsOwn ? now : "";
        DnsStatus = L["dnsNote"];
    }

    /// <summary>It may have been changed from the terminal or inside Android since the panel was open last.</summary>
    async Task RefreshDnsAsync()
    {
        if (ApplyDnsCommand.IsRunning) return;
        var before = (Dns, DnsText);
        var now = await Task.Run(() => new DnsControl(_host).GetAsync());
        // Android may take a moment to answer. Somebody who has chosen meanwhile keeps their choice.
        if (ApplyDnsCommand.IsRunning || before != (Dns, DnsText)) return;
        ShowDns(now);
    }

    // What was said about the last choice is not true for another one.
    partial void OnDnsChanged(Choice? value) { if (!ApplyDnsCommand.IsRunning) DnsStatus = L["dnsNote"]; }
    partial void OnDnsTextChanged(string value) { if (!ApplyDnsCommand.IsRunning) DnsStatus = L["dnsNote"]; }
    partial void OnPhaseChanged(Phase value) { if (!ApplyDnsCommand.IsRunning) DnsStatus = L["dnsNote"]; }

    /// <summary>While Android starts or stops it cannot take a change, and what is saved would be in doubt.</summary>
    public bool CanSetDns => Phase is Phase.Off or Phase.Running or Phase.Setup;

    [RelayCommand] Task ApplyDns() => Try(async () =>
    {
        var wish = DnsIsOwn ? DnsText : Dns?.Value ?? DnsControl.Off;
        DnsStatus = L["dnsTrying"];
        try
        {
            var now = await Task.Run(() => new DnsControl(_host).SetAsync(wish));
            Config = HalkaConfig.Load(_host.Paths);
            ReadDns();
            DnsStatus = L[now ? "dnsOn" : "dnsLater"];
        }
        catch (Exception e) when (e is HalkaException or IOException or UnauthorizedAccessException) { DnsStatus = e.Message; } // said right below the button, so not once more over the phone
    });

    [ObservableProperty] private string _proxyText = "";
    [ObservableProperty] private string _proxyStatus = "";
    [ObservableProperty] private bool _proxyZone = true;
    [ObservableProperty] private bool _proxyRtc = true;

    (string?, bool, bool) _shownProxy;

    void ReadProxy()
    {
        (ProxyText, ProxyZone, ProxyRtc) = (Config.Proxy ?? "", Config.ProxyTimeZone, Config.ProxyWebRtc);
        _shownProxy = (Config.Proxy, Config.ProxyTimeZone, Config.ProxyWebRtc);
        ProxyStatus = Config.Proxy is null ? L["noProxy"] : L["proxySaved"];
    }

    /// <summary>It may have been changed from the terminal since the panel was open last.</summary>
    Task RefreshProxy()
    {
        var now = HalkaConfig.Load(_host.Paths);
        if (ApplyProxyCommand.IsRunning || RemoveProxyCommand.IsRunning || (now.Proxy, now.ProxyTimeZone, now.ProxyWebRtc) == _shownProxy) return Task.CompletedTask;
        Config = now;
        ReadProxy();
        return Task.CompletedTask;
    }

    public bool CanRemoveProxy => CanSetDns && Config.Proxy is not null;

    [RelayCommand]
    async Task ApplyProxy()
    {
        if (ProxyText.Trim() is { Length: > 0 } p) await SetProxy(p);
        else ProxyStatus = L["proxyEmpty"];
    }
    [RelayCommand] Task RemoveProxy() => SetProxy(null);
    Task SetProxy(string? proxy) => Try(async () =>
    {
        ProxyStatus = L[proxy is null ? "proxyEnding" : "proxyTrying"];
        try
        {
            var exit = await Task.Run(() => new ProxyControl(_host).SetAsync(proxy, ProxyZone, ProxyRtc));
            Config = HalkaConfig.Load(_host.Paths);
            ReadProxy();
            if (exit is not null) ProxyStatus = $"{exit.Ip}\n{exit.Place}\n{exit.TimeZone}";
        }
        // Said right below the button, so not once more over the phone.
        catch (Exception e) when (e is HalkaException or IOException or UnauthorizedAccessException or HttpRequestException)
        {
            Config = HalkaConfig.Load(_host.Paths);
            // Without this nobody would know why Android has no internet from now on.
            ProxyStatus = proxy is not null && Config.Proxy == proxy ? $"{e.Message}\n{L["proxyStays"]}" : e.Message;
        }
    });

    [RelayCommand] Task ApplyLocation() => Try(async () =>
    {
        var p = Location.Split(',', StringSplitOptions.TrimEntries);
        if (p.Length != 2 || !double.TryParse(p[0], CultureInfo.InvariantCulture, out var lat) || !double.TryParse(p[1], CultureInfo.InvariantCulture, out var lon))
            throw new HalkaException(L["locationHelp"]);
        await Send(ConsoleCommands.Gps(lat, lon));
    });

    // ---- live input ----
    readonly Channel<(InputEvent? Event, Func<Task<string?>>? Paste)> _input = Channel.CreateUnbounded<(InputEvent?, Func<Task<string?>>?)>();
    public ScreenClient? Client { get; set; }

    /// <summary>An input made by the person in this window: sent, recorded and mirrored.</summary>
    public void Input(InputEvent e)
    {
        if (!IsRunning) return;
        _recorder?.Add(e);
        Enqueue(e);
        _fleet.Mirror(this, e);
    }

    public void Enqueue(InputEvent e) => _input.Writer.TryWrite((e, null));

    /// <summary>Waits its turn like a key, so that what is typed after a paste also arrives after it.</summary>
    public void Paste(Func<Task<string?>> read) { if (IsRunning) _input.Writer.TryWrite((null, read)); }

    async Task PasteAsync(ScreenClient c, string text)
    {
        await c.SetClipboardAsync(text);
        // An Android that does not answer must not hold up the mouse for long.
        await PressKey("paste").WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>Sends one event at a time, because touches that overtake each other would turn a swipe into taps.</summary>
    async Task SendInputAsync()
    {
        await foreach (var (e, paste) in _input.Reader.ReadAllAsync())
        {
            if (Client is not { } c) continue;
            // A lost tap is harmless; the stream loop and the watchdog deal with a dead connection. This loop must never end.
            try
            {
                if (paste is not null) { if (await paste() is { Length: > 0 } text) await PasteAsync(c, text); }
                else if (e!.NeedsPaste())
                {
                    // Pasting is slower than typing: letters that came meanwhile go together.
                    var letters = e.Text;
                    while (_input.Reader.TryPeek(out var next) && next.Event?.Text is { } more && _input.Reader.TryRead(out _)) letters += more;
                    await PasteAsync(c, letters!);
                }
                else await e.SendAsync(c, ScreenSize.Width, ScreenSize.Height);
            }
            catch (Exception) { }
        }
    }

    // ---- devices ----
    public ObservableCollection<DeviceRow> Devices { get; } = [];
    public bool Sync { get => _fleet.Sync; set => _fleet.Sync = value; }

    void RefreshDevices()
    {
        Devices.Clear();
        foreach (var d in _fleet.Devices.List())
        {
            var p = _fleet.Home.For(d);
            string kind;
            try { kind = AndroidImage.TitleOf(HalkaConfig.Load(p).Image!); } catch (HalkaException) { kind = "-"; }
            Devices.Add(new(d, kind, new EmulatorHost(p).Current() is not null, d == HalkaPaths.DefaultDevice));
        }
        OnPropertyChanged(nameof(AnyRunning));
        OnPropertyChanged(nameof(AnyStopped));
    }

    public bool AnyRunning => Devices.Any(d => d.Running);
    public bool AnyStopped => Devices.Any(d => d.Stopped);

    [RelayCommand] void OpenDevice(DeviceRow d) => _fleet.Open(d.Name, start: true);

    [RelayCommand]
    Task CloneDevice(DeviceRow d) => Try(async () =>
    {
        Hold($"{L["cloning"]}: {d.Name}");
        var name = await Task.Run(() => _fleet.Devices.Clone(d.Name));
        Say($"{L["clone"]}: {name}");
        _fleet.NotifyChanged();
    });

    [RelayCommand]
    Task DeleteDevice(DeviceRow d) => Try(async () =>
    {
        // The first click asks, the second one deletes.
        if (!d.Confirming) { foreach (var other in Devices) other.Confirming = other == d; return; }
        _fleet.Find(d.Name)?.CloseRequested?.Invoke();
        await Task.Run(() => _fleet.Devices.Delete(d.Name));
        _fleet.NotifyChanged();
    });

    public Action? CloseRequested { get; set; }

    bool CanCreate => ChosenImage is not null;

    /// <summary>Adds a device and opens it; its window offers the download when that Android version is not here yet.</summary>
    [RelayCommand(CanExecute = nameof(CanCreate))]
    Task NewDevice() => Try(() =>
    {
        var name = _fleet.Devices.Create(image: ChosenImage!.Id);
        _fleet.NotifyChanged();
        _fleet.Open(name, start: true);
        return Task.CompletedTask;
    });

    [RelayCommand]
    Task StartAll() => Try(async () =>
    {
        foreach (var d in Devices.Where(d => d.Stopped).Select(d => d.Name).ToList())
        {
            // The memory check speaks up in the window that could not start; opening more would only repeat it.
            var free = PcMemory.Free();
            if (free is not null && free < PcMemory.NeededNow(Paths, HalkaConfig.Load(Paths.For(d)))) { Say($"{d}: {L["noRoom"]}", true); return; }
            _fleet.Open(d, start: true);
            await Task.Delay(4000);
        }
    });

    [RelayCommand]
    Task StopAll() => Try(async () =>
    {
        await Task.WhenAll(Devices.Where(d => d.Running).Select(d =>
            _fleet.Find(d.Name) is { IsLive: true } vm ? vm.ShutDownAsync() : new EmulatorHost(_fleet.Home.For(d.Name)).StopAsync()));
        _fleet.NotifyChanged();
    });

    // ---- tools ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RecordLabel))] private bool _isRecordingScreen;
    public string RecordLabel => L[IsRecordingScreen ? "stopRecord" : "record"];

    [RelayCommand(AllowConcurrentExecutions = true)]
    Task RecordScreen() => Try(async () =>
    {
        // An interrupt lets Android finish the video file properly.
        if (IsRecordingScreen) { await _host.ShellAsync("pkill -INT screenrecord || true"); return; }
        IsRecordingScreen = true;
        try
        {
            Hold(L["recording"]);
            Say($"{L["saved"]}: {await _host.RecordAsync(180)}");
        }
        finally { IsRecordingScreen = false; }
    });

    [RelayCommand] Task Rotate() => Try(() => _host.ShellAsync(DeviceCommands.Rotate(Rotation % 2 == 0 ? "landscape" : "portrait")));
    // Volume is pressed several times in a row, so one press does not wait for the last.
    [RelayCommand(AllowConcurrentExecutions = true)]
    Task PressKey(string key) => Try(async () =>
    {
        // One after the other: up and down must not overtake each other.
        await _keyTurn.WaitAsync();
        try { await _host.ShellAsync(DeviceCommands.Key(key)); }
        finally { _keyTurn.Release(); }
    });
    readonly SemaphoreSlim _keyTurn = new(1);

    [RelayCommand]
    Task Fingerprint() => Try(async () =>
    {
        await _host.ConsoleAsync(default, ConsoleCommands.Finger(1, true));
        await Task.Delay(300);
        await _host.ConsoleAsync(default, ConsoleCommands.Finger(1, false));
    });

    // macros
    MacroRecorder? _recorder;
    CancellationTokenSource? _macroRun;
    public ObservableCollection<string> MacroNames { get; } = [];
    public bool HasMacros => MacroNames.Count > 0;
    [ObservableProperty] private string? _macro;
    [ObservableProperty] private decimal? _macroTimes = 1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MacroRecordLabel))] private bool _isRecordingMacro;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MacroPlayLabel))] private bool _isPlayingMacro;
    public string MacroRecordLabel => L[IsRecordingMacro ? "macroSave" : "macroRecord"];
    public string MacroPlayLabel => L[IsPlayingMacro ? "macroStop" : "macroPlay"];

    void RefreshMacros()
    {
        var keep = Macro;
        // Said even when the choice stays the same: the list on screen forgets it when it is filled anew.
        Macro = null;
        MacroNames.Clear();
        foreach (var m in _fleet.Macros.List()) MacroNames.Add(m);
        Macro = keep is not null && MacroNames.Contains(keep) ? keep : MacroNames.FirstOrDefault();
        OnPropertyChanged(nameof(HasMacros));
    }

    [RelayCommand]
    Task RecordMacro() => Try(() =>
    {
        if (!IsRecordingMacro) { _recorder = new(); IsRecordingMacro = true; return Task.CompletedTask; }
        var events = _recorder!.Finish();
        _recorder = null;
        IsRecordingMacro = false;
        if (events.Count == 0) { Say(L["macroEmpty"]); return Task.CompletedTask; }
        var name = "macro " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        _fleet.Macros.Save(name, events);
        _fleet.NotifyChanged();
        Macro = name;
        Say($"{L["saved"]}: {name}");
        return Task.CompletedTask;
    });

    [RelayCommand(AllowConcurrentExecutions = true)]
    Task PlayMacro() => Try(async () =>
    {
        if (IsPlayingMacro) { _macroRun?.Cancel(); return; }
        if (Macro is null) return;
        var events = _fleet.Macros.Load(Macro);
        _macroRun = new();
        IsPlayingMacro = true;
        try
        {
            await Macros.PlayAsync(events, (int)(MacroTimes ?? 1), e => { Enqueue(e); _fleet.Mirror(this, e); return Task.CompletedTask; }, _macroRun.Token);
        }
        finally
        {
            IsPlayingMacro = false;
            // Stopping half-way must not leave a finger on the screen.
            if (events.LastOrDefault(e => e.Key is null && e.Text is null) is { } t) { var up = t with { Down = false }; Enqueue(up); _fleet.Mirror(this, up); }
        }
    });

    [RelayCommand] Task DeleteMacro() => Try(() => { if (Macro is not null) { _fleet.Macros.Delete(Macro); _fleet.NotifyChanged(); } return Task.CompletedTask; });

    // keyboard keys
    KeyMap Keys => new(_host.Paths);
    Dictionary<string, double[]> _keys = [];
    public ObservableCollection<KeyRow> KeyRows { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AddKeyLabel))] private int _keyStep;
    double _newX, _newY;
    public string AddKeyLabel => L[KeyStep switch { 1 => "pickSpot", 2 => "pressKey", _ => "addKey" }];

    void RefreshKeys()
    {
        try { _keys = Keys.Load(); } catch (HalkaException e) { Say(e.Message, true); }
        KeyRows.Clear();
        foreach (var (k, v) in _keys.OrderBy(k => k.Key)) KeyRows.Add(new(k, string.Create(CultureInfo.InvariantCulture, $"{v[0] * 100:0}% , {v[1] * 100:0}%")));
    }

    [RelayCommand] void AddKey() => KeyStep = KeyStep == 0 ? 1 : 0;
    [RelayCommand] Task RemoveKey(KeyRow row) => Try(() => { Keys.Remove(row.Key); RefreshKeys(); return Task.CompletedTask; });

    /// <summary>True when the click was used to choose a spot and must not reach Android.</summary>
    public bool PickSpot(double x, double y)
    {
        if (KeyStep != 1) return false;
        (_newX, _newY) = (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
        KeyStep = 2;
        return true;
    }

    readonly Dictionary<string, int> _held = [];

    /// <summary>True when the key belongs to the key map.</summary>
    public bool MappedKey(string key, bool down)
    {
        if (KeyStep == 2 && down)
        {
            _ = Try(() => { Keys.Set(key, _newX, _newY); return Task.CompletedTask; });
            KeyStep = 0;
            RefreshKeys();
            return true;
        }
        if (!_keys.TryGetValue(key, out var spot)) return false;
        if (down)
        {
            // Holding a key repeats it; the finger is already down.
            if (_held.ContainsKey(key)) return true;
            // Finger 0 is the mouse.
            var finger = Enumerable.Range(1, 9).FirstOrDefault(f => !_held.ContainsValue(f));
            if (finger == 0) return true;
            _held[key] = finger;
            Input(new() { X = spot[0], Y = spot[1], Down = true, Finger = finger });
        }
        else if (_held.Remove(key, out var finger)) Input(new() { X = spot[0], Y = spot[1], Down = false, Finger = finger });
        return true;
    }

    public bool HoldsKeys => _held.Count > 0;
    /// <summary>The window lost the keyboard: it will never hear that these keys were let go, so lift their fingers now.</summary>
    public void ReleaseKeys() { foreach (var k in _held.Keys.ToList()) MappedKey(k, false); }

    // ---- settings ----
    public List<Choice> Networks { get; } = [];
    public List<Choice> Gpus { get; } = [];
    static string GbOf(int mb) => string.Create(CultureInfo.InvariantCulture, $"{mb / 1024.0:0.#} GB");
    static readonly Choice[] RamSizes = [.. new[] { 2560, 3072, 4096, 6144, 8192 }.Select(m => new Choice(m.ToString(), GbOf(m)))];
    static readonly Choice[] CoreCounts = [.. new[] { 1, 2, 4, 6, 8 }.Select(c => new Choice(c.ToString(), c.ToString()))];
    [ObservableProperty] private Choice[] _rams = RamSizes;
    [ObservableProperty] private Choice[] _coreChoices = CoreCounts;
    [ObservableProperty] private Choice? _ram;
    [ObservableProperty] private Choice? _cores;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWithoutGpu))] private Choice? _gpu;
    public bool IsWithoutGpu => Gpu?.Value == "swiftshader_indirect";
    bool _building;

    void BuildChoices()
    {
        _building = true;
        foreach (var n in ConsoleCommands.Networks.Keys.Append("off")) Networks.Add(new(n, L["net." + n]));
        Network = Networks[0];
        foreach (var g in HalkaConfig.GpuModes) Gpus.Add(new(g, L["gpu." + g]));
        ShowConfig();
    }

    void ShowConfig()
    {
        _building = true;
        // The terminal takes any size; one that is not in the list would leave the box empty.
        (Rams, CoreChoices) = (Including(RamSizes, Config.RamMb, GbOf), Including(CoreCounts, Config.Cores, c => c.ToString()));
        Gpu = Gpus.FirstOrDefault(g => g.Value == Config.Gpu);
        Ram = Rams.First(x => x.Value == Config.RamMb.ToString());
        Cores = CoreChoices.First(x => x.Value == Config.Cores.ToString());
        _building = false;
    }

    static Choice[] Including(Choice[] usual, int now, Func<int, string> label) => usual.Any(c => c.Value == now.ToString())
        ? usual : [.. usual.Append(new(now.ToString(), label(now))).OrderBy(c => int.Parse(c.Value))];

    void Set(string key, string? value)
    {
        if (_building || value is null) return;
        try
        {
            // Other settings and the proxy may have been changed from the terminal meanwhile; only this one is touched.
            Config = HalkaConfig.Change(_host.Paths, now => now.With(key, value));
        }
        catch (Exception e) when (e is HalkaException or IOException or UnauthorizedAccessException) { Say(e.Message, true); }
    }

    partial void OnRamChanged(Choice? value) => Set("ram", value?.Value);
    partial void OnCoresChanged(Choice? value) => Set("cores", value?.Value);
    partial void OnGpuChanged(Choice? value) => Set("gpu", value?.Value);
    public bool Watchdog { get => Config.Watchdog; set => Set("watchdog", value ? "on" : "off"); }
    public bool QuickBoot { get => Config.QuickBoot; set => Set("quickboot", value ? "on" : "off"); }
}
