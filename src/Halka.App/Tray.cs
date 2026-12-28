// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Halka.App;

/// <summary>The small icon next to the clock. A click brings Halka to the front; its menu does the everyday things.</summary>
public sealed class Tray
{
    readonly Fleet _fleet;
    readonly AppUpdater _updater;
    readonly Strings _l = new();
    TrayIcon? _icon;
    public NativeMenu Menu { get; } = new();

    public Tray(Fleet fleet, AppUpdater updater)
    {
        (_fleet, _updater) = (fleet, updater);
        fleet.Changed += Fill;
        updater.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(AppUpdater.IsReady)) Dispatcher.UIThread.Post(Fill); };
        Fill();
    }

    public void Show(Avalonia.Application app)
    {
        using var picture = AssetLoader.Open(new("avares://HalkaEmulator/Assets/halka.ico"));
        _icon = new() { Icon = new(picture), Menu = Menu, IsVisible = true };
        _icon.Clicked += (_, _) => _fleet.ShowAll();
        TrayIcon.SetIcons(app, [_icon]);
        Fill();
    }

    void Fill()
    {
        var phones = _fleet.Phones.ToList();
        Menu.Items.Clear();
        if (_fleet.IsHidden) Add(_l["trayShow"], _fleet.ShowAll); else Add(_l["trayHide"], _fleet.HideAll);
        Menu.Items.Add(new NativeMenuItemSeparator());
        foreach (var p in phones.Where(p => !p.IsSetup))
        {
            var name = phones.Count > 1 ? $"{p.Label} ({p.Headline})" : p.Headline;
            // While it is stopping there is nothing to choose, only to wait for.
            Add($"{_l[p.IsLive ? "stop" : "start"]} {name}", () => p.TogglePowerCommand.Execute(null), p.IsLive || p.IsOff);
        }
        if (Menu.Items[^1] is not NativeMenuItemSeparator) Menu.Items.Add(new NativeMenuItemSeparator());
        if (_updater.IsReady) Add(_l["updateApply"], () => _updater.ApplyCommand.Execute(null));
        Add(_l["trayQuit"], _fleet.CloseAll);
        if (_icon is not null)
            _icon.ToolTipText = phones.Count(p => p.IsLive) switch { 0 => "Halka", 1 => $"Halka, {phones.First(p => p.IsLive).Headline} is on", var n => $"Halka, {n} phones are on" };
    }

    void Add(string text, Action act, bool enabled = true)
    {
        var item = new NativeMenuItem(text) { IsEnabled = enabled };
        item.Click += (_, _) => act();
        Menu.Items.Add(item);
    }
}

/// <summary>Opening Halka again shows the one that is already running, which may be hidden next to the clock.</summary>
public static class OnlyOne
{
    static EventWaitHandle? _call;

    /// <returns>False when another Halka with the same phones was running and has been called to the front.</returns>
    public static bool Claim(string home)
    {
        if (!OperatingSystem.IsWindows()) return true;
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(home).ToLowerInvariant())))[..16];
        _call = new(false, EventResetMode.AutoReset, @"Local\Halka-" + id, out var first);
        if (!first) _call.Set();
        return first;
    }

    public static void WhenCalled(Action show)
    {
        if (_call is not null) ThreadPool.RegisterWaitForSingleObject(_call, (_, _) => Dispatcher.UIThread.Post(show), null, Timeout.Infinite, executeOnlyOnce: false);
    }
}
