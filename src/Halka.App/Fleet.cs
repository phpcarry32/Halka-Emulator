using Halka.Core;

namespace Halka.App;

/// <summary>All open phone windows of this program.</summary>
public sealed class Fleet(HalkaPaths home)
{
    readonly Dictionary<string, (MainWindow Window, MainViewModel Vm)> _open = [];

    public HalkaPaths Home => home;
    public DeviceManager Devices { get; } = new(home);
    public Macros Macros { get; } = new(home);

    /// <summary>Raised when phones are added, removed, started or stopped.</summary>
    public event Action? Changed;
    public void NotifyChanged() => Changed?.Invoke();

    bool _sync;
    public bool Sync { get => _sync; set { _sync = value; NotifyChanged(); } }

    public MainWindow Open(string device, bool start = false)
    {
        if (!_open.TryGetValue(device, out var o))
        {
            var vm = new MainViewModel(this, home.For(device));
            var w = new MainWindow { DataContext = vm };
            _open[device] = o = (w, vm);
            w.Closed += (_, _) => { _open.Remove(device); vm.Dispose(); NotifyChanged(); };
            if (start) w.Show();
            _ = vm.InitAsync(start);
        }
        else
        {
            o.Window.Activate();
            if (start) _ = o.Vm.StartAsync();
        }
        return o.Window;
    }

    public MainViewModel? Find(string device) => _open.TryGetValue(device, out var o) ? o.Vm : null;

    /// <summary>Repeats an input on every other open phone.</summary>
    public void Mirror(MainViewModel from, InputEvent e)
    {
        if (!Sync) return;
        foreach (var (_, vm) in _open.Values)
            if (vm != from && vm.IsRunning) vm.Enqueue(e);
    }
}
