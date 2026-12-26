// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Halka.Core;

namespace Halka.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var fleet = new Fleet(new HalkaPaths());
            // Every phone has its own window; the program ends with the last one.
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnLastWindowClose;
            desktop.MainWindow = fleet.Open(HalkaPaths.DefaultDevice);
            new Tray(fleet, AppUpdater.Shared).Show(this);
            OnlyOne.WhenCalled(fleet.ShowAll);
            // On a Mac: a click on the icon in the Dock, or opening Halka again.
            if (this.TryGetFeature<IActivatableLifetime>() is { } dock) dock.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) fleet.ShowAll(); };
            if (OperatingSystem.IsMacOS())
            {
                // Otherwise the menu at the top of the screen speaks of Avalonia. macOS adds Hide and Quit by itself.
                var look = new Avalonia.Controls.NativeMenuItem(new Strings()["trayShow"]);
                look.Click += (_, _) => fleet.ShowAll();
                Avalonia.Controls.NativeMenu.SetMenu(this, new() { look });
            }
            if (OperatingSystem.IsMacOS() && AppUpdater.IsInstalled) _ = Task.Run(MacTerminal.Add);
            _ = AppUpdater.Shared.RunAsync();
            _ = fleet.Usage.RunAsync();
            _ = Task.Run(() => { if (IconRefresh.IsNew(fleet.Home, AppUpdater.Number)) IconRefresh.Run(); });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
