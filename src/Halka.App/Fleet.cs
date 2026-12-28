// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Halka.Core;

namespace Halka.App;

/// <summary>All open phone windows of this program.</summary>
public sealed class Fleet(HalkaPaths home)
{
    readonly Dictionary<string, (MainWindow Window, MainViewModel Vm)> _open = [];

    public HalkaPaths Home => home;
    public DeviceManager Devices { get; } = new(home);
    public UsageQuestion Usage { get; } = new(home);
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
            // A little beside the last one: exactly on top of it, nobody would see that there are two.
            // Windows keeps a minimised window far outside of every screen; beside that one, the new phone could not be reached.
            if (_open.Values.LastOrDefault(x => x.Window.IsVisible && x.Window.WindowState != Avalonia.Controls.WindowState.Minimized).Window is { } last)
                (w.WindowStartupLocation, w.Position) = (Avalonia.Controls.WindowStartupLocation.Manual, last.Position + new Avalonia.PixelPoint(48, 36));
            _open[device] = o = (w, vm);
            w.Closed += (_, _) => { _open.Remove(device); vm.Dispose(); NotifyChanged(); };
            if (start) w.Show();
            _ = vm.InitAsync(start);
        }
        else
        {
            Front(o.Window);
            if (start) _ = o.Vm.StartAsync();
        }
        return o.Window;
    }

    public IEnumerable<MainViewModel> Phones => _open.Values.Select(o => o.Vm);
    public bool IsHidden { get; private set; }

    public void ShowAll()
    {
        IsHidden = false;
        foreach (var (w, _) in _open.Values.ToList()) Front(w);
        NotifyChanged();
    }

    /// <summary>Phones that are on stay on; the icon next to the clock brings the windows back.</summary>
    public void HideAll()
    {
        IsHidden = true;
        foreach (var (w, _) in _open.Values.ToList()) w.Hide();
        NotifyChanged();
    }

    /// <summary>Each window stops its phone properly before it goes; the program ends with the last one.</summary>
    public void CloseAll() { foreach (var (w, _) in _open.Values.ToList()) w.Close(); }

    static void Front(MainWindow w)
    {
        if (!w.IsVisible) w.Show();
        if (w.WindowState == Avalonia.Controls.WindowState.Minimized) w.WindowState = Avalonia.Controls.WindowState.Normal;
        w.Activate();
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
