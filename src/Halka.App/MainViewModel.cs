using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Halka.Core;

namespace Halka.App;

public enum Phase { Setup, Off, Booting, Running, Stopping }

public sealed record Choice(string Value, string Label) { public override string ToString() => Label; }

public partial class MainViewModel : ObservableObject
{
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly EmulatorHost _host;
    readonly SdkManager _sdk;
    CancellationTokenSource? _session;
    CancellationTokenSource? _setup;
    CancellationTokenSource? _noticeTimer;

    public MainViewModel(HalkaPaths paths)
    {
        _host = new(paths);
        _sdk = new(paths, Http);
        try { _config = HalkaConfig.Load(paths); }
        catch (HalkaException e) { _config = HalkaConfig.DefaultsForThisPc(); _notice = e.Message; _noticeIsError = true; }
        _phase = paths.IsInstalled ? Phase.Off : Phase.Setup;
        BuildChoices();
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Facts), nameof(RamGb), nameof(Watchdog), nameof(QuickBoot))]
    private HalkaConfig _config;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsOff), nameof(IsBusy), nameof(IsRunning), nameof(IsLive), nameof(StatusText), nameof(StatusBrush), nameof(ShowPlaceholder))]
    private Phase _phase;

    public bool IsSetup => Phase == Phase.Setup;
    public bool IsOff => Phase == Phase.Off;
    public bool IsBusy => Phase is Phase.Booting or Phase.Stopping;
    public bool IsRunning => Phase == Phase.Running;
    public bool IsLive => Phase is Phase.Booting or Phase.Running;
    public bool ShowPlaceholder => IsOff || IsBusy;

    public string StatusText => Phase switch
    {
        Phase.Booting => L["booting"], Phase.Running => L["running"], Phase.Stopping => L["stopping"],
        Phase.Setup => L["setupTitle"], _ => L["off"],
    };

    public IBrush StatusBrush => new SolidColorBrush(Color.Parse(Phase switch
    {
        Phase.Running => "#5FD6A4", Phase.Booting or Phase.Stopping => "#F2B632", _ => "#CFE0D8",
    }));

    public Strings L { get; } = new();

    // ---- memory "weight" ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WeightText), nameof(WeightPercent))] private long _memoryBytes;
    static readonly long PcMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    public long PcMemoryBytes { get; set; } = PcMemory;
    public string WeightText => string.Create(CultureInfo.InvariantCulture, $"{MemoryBytes / 1073741824.0:0.0} / {PcMemoryBytes / 1073741824.0:0} GB");
    public double WeightPercent => 100.0 * MemoryBytes / PcMemoryBytes;
    public string RamGb => string.Create(CultureInfo.InvariantCulture, $"{Config.RamMb / 1024.0:0.#} GB");
    public string Facts => $"Android 14  ·  {RamGb} RAM  ·  {Config.Cores} {L["coresUnit"]}";

    // ---- notices ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotice))] private string? _notice;
    [ObservableProperty] private bool _noticeIsError;
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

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

    async Task Try(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (HalkaException e) { Say(e.Message, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or HttpRequestException)
        { Say($"{L["failed"]}: {e.Message}", true); }
    }

    // ---- side panel ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PanelOpen), nameof(SimOpen), nameof(SettingsOpen), nameof(PanelTitle))] private string _panel = "";
    public bool PanelOpen => Panel != "";
    public bool SimOpen => Panel == "sim";
    public bool SettingsOpen => Panel == "settings";
    public string PanelTitle => PanelOpen ? L[Panel] : "";
    [RelayCommand] void TogglePanel(string name) => Panel = Panel == name ? "" : name;

    // ---- setup ----
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLicense), nameof(NeedsLicense))] private string? _licenseText;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(DownloadCommand))] private bool _accepted;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotDownloading)), NotifyCanExecuteChangedFor(nameof(DownloadCommand))] private bool _isDownloading;
    [ObservableProperty] private double _setupPercent;
    [ObservableProperty] private string _setupLine = "";
    public bool HasLicense => LicenseText is not null;
    public bool NeedsLicense => LicenseText is null;
    public bool NotDownloading => !IsDownloading;
    bool CanDownload => Accepted && !IsDownloading;

    [RelayCommand] Task LoadLicense() => Try(async () => LicenseText = await _sdk.FetchLicenseAsync());

    [RelayCommand(CanExecute = nameof(CanDownload))]
    Task Download() => Try(async () =>
    {
        IsDownloading = true;
        _setup = new();
        try
        {
            SaveConfig(Config with { AcceptedLicense = SdkCatalog.LicenseHash(LicenseText!) });
            var packages = _sdk.Missing(await _sdk.SetupPackagesAsync(_setup.Token));
            await _sdk.InstallAsync(packages, Config, new Progress<SetupProgress>(ShowProgress), _setup.Token);
            Phase = Phase.Off;
        }
        finally { IsDownloading = false; }
    });

    [RelayCommand] void PauseDownload() => _setup?.Cancel();

    public void ShowProgress(SetupProgress p)
    {
        SetupPercent = p.Total > 0 ? 100.0 * p.Done / p.Total : 0;
        var size = p.Stage == SetupStage.Downloading ? $"  {p.Done / 1e6:0} / {p.Total / 1e6:0} MB" : "";
        SetupLine = $"{L[p.Part.ToString()]}: {L["stage" + p.Stage]}{size}";
    }

    // ---- power ----
    public event Action<RunInfo, CancellationToken>? Connected;
    public event Action? Disconnected;

    public Task InitAsync() => Try(async () =>
    {
        // Reattach when the device was left running or was started from the terminal.
        if (Phase == Phase.Off && _host.Current() is { } r) await AttachAsync(r);
    });

    [RelayCommand]
    Task TogglePower() => Try(async () =>
    {
        if (Phase == Phase.Off) await AttachAsync(_host.Start(Config, embedded: true));
        else if (IsLive) await ShutDownAsync();
    });

    public async Task ShutDownAsync()
    {
        if (!IsLive) return;
        Phase = Phase.Stopping;
        EndSession();
        try { await _host.StopAsync(); }
        finally { Phase = Phase.Off; }
    }

    void EndSession() { _session?.Cancel(); _session = null; MemoryBytes = 0; Disconnected?.Invoke(); }

    async Task AttachAsync(RunInfo r)
    {
        Phase = Phase.Booting;
        var session = _session = new();
        var ct = session.Token;
        Connected?.Invoke(r, ct);
        _ = PollMemoryAsync(ct);
        try
        {
            await _host.WaitBootAsync(r, WatchdogPolicy.BootLimit, ct);
            Phase = Phase.Running;
        }
        catch (HalkaException) when (!ct.IsCancellationRequested)
        {
            EndSession();
            _host.Kill(r);
            Phase = Phase.Off;
            throw;
        }
        if (Config.Watchdog) _ = Try(() => _host.WatchAsync(Config, true, a => Dispatcher.UIThread.Post(() => OnWatchdog(a, session)), ct));
    }

    void OnWatchdog(WatchdogAction a, CancellationTokenSource session)
    {
        if (_session != session) return;
        if (a == WatchdogAction.GiveUp)
        {
            EndSession();
            if (_host.Current() is { } r) _host.Kill(r);
            Phase = Phase.Off;
            Say(L["gaveup"], true);
            return;
        }
        Say(L["restarted"]);
        if (_host.Current() is not { } again) return;
        Phase = Phase.Booting;
        Disconnected?.Invoke();
        Connected?.Invoke(again, session.Token);
        _ = Try(async () => { await _host.WaitBootAsync(again, WatchdogPolicy.BootLimit, session.Token); Phase = Phase.Running; });
    }

    async Task PollMemoryAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var m = await Task.Run(_host.MemoryBytes, CancellationToken.None);
            if (ct.IsCancellationRequested) return;
            MemoryBytes = m;
            // If the device vanished and nothing is watching it, show that it is off.
            if (IsRunning && !Config.Watchdog && _host.Current() is null) { EndSession(); Phase = Phase.Off; return; }
            try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { return; }
        }
    }

    // ---- device actions ----
    public Task InstallAsync(IReadOnlyList<string> files) => Try(async () =>
    {
        foreach (var f in files)
        {
            Say($"{L["installing"]}: {Path.GetFileName(f)}");
            _noticeTimer?.Cancel();
            await _host.InstallApkAsync(f);
            Say($"{L["installed"]}: {Path.GetFileName(f)}");
        }
    });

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
    [RelayCommand] Task ApplyLocation() => Try(async () =>
    {
        var p = Location.Split(',', StringSplitOptions.TrimEntries);
        if (p.Length != 2 || !double.TryParse(p[0], CultureInfo.InvariantCulture, out var lat) || !double.TryParse(p[1], CultureInfo.InvariantCulture, out var lon))
            throw new HalkaException("23.8103, 90.4125");
        await Send(ConsoleCommands.Gps(lat, lon));
    });

    // ---- settings ----
    public List<Choice> Networks { get; } = [];
    public List<Choice> Gpus { get; } = [];
    public Choice[] Rams { get; } = [.. new[] { 1024, 1536, 2048, 3072, 4096, 6144, 8192 }.Select(m => new Choice(m.ToString(), string.Create(CultureInfo.InvariantCulture, $"{m / 1024.0:0.#} GB")))];
    public Choice[] CoreChoices { get; } = [.. new[] { 1, 2, 4, 6, 8 }.Select(c => new Choice(c.ToString(), c.ToString()))];
    [ObservableProperty] private Choice? _ram;
    [ObservableProperty] private Choice? _cores;
    [ObservableProperty] private Choice? _gpu;
    bool _building;

    void BuildChoices()
    {
        _building = true;
        foreach (var n in ConsoleCommands.Networks.Keys.Append("off")) Networks.Add(new(n, L["net." + n]));
        Network = Networks[0];
        foreach (var g in HalkaConfig.GpuModes) Gpus.Add(new(g, L["gpu." + g]));
        Gpu = Gpus.FirstOrDefault(g => g.Value == Config.Gpu);
        Ram = Rams.FirstOrDefault(x => x.Value == Config.RamMb.ToString());
        Cores = CoreChoices.FirstOrDefault(x => x.Value == Config.Cores.ToString());
        _building = false;
    }

    void SaveConfig(HalkaConfig c)
    {
        if (c == Config) return;
        c.Save(_host.Paths);
        Config = c;
    }

    void Set(string key, string? value)
    {
        if (_building || value is null) return;
        try { SaveConfig(Config.With(key, value)); }
        catch (Exception e) when (e is HalkaException or IOException or UnauthorizedAccessException) { Say(e.Message, true); }
    }

    partial void OnRamChanged(Choice? value) => Set("ram", value?.Value);
    partial void OnCoresChanged(Choice? value) => Set("cores", value?.Value);
    partial void OnGpuChanged(Choice? value) => Set("gpu", value?.Value);
    public bool Watchdog { get => Config.Watchdog; set => Set("watchdog", value ? "on" : "off"); }
    public bool QuickBoot { get => Config.QuickBoot; set => Set("quickboot", value ? "on" : "off"); }
}
