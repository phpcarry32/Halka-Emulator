// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Avalonia;
using Velopack;

namespace Halka.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Must run first: the installer calls the app with special arguments during install and update.
        // A downloaded update is put in place here, but not while another Halka is in use.
        var velopack = VelopackApp.Build().SetAutoApplyOnStartup(AppUpdater.IsAlone);
        if (OperatingSystem.IsWindows())
            velopack.OnAfterInstallFastCallback(_ => UserPath.Add(AppContext.BaseDirectory))
                .OnAfterUpdateFastCallback(_ => UserPath.Add(AppContext.BaseDirectory))
                .OnBeforeUninstallFastCallback(_ => { UserPath.Remove(AppContext.BaseDirectory); Halka.Core.GraphicsCard.Forget(new Halka.Core.HalkaPaths().EmulatorExe); });
        velopack.Run();
        if (args is ["--update"]) { Environment.ExitCode = AppUpdater.UpdateNow(); return; }
        if (!OnlyOne.Claim(new Halka.Core.HalkaPaths().Home)) return;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        AppUpdater.Shared.ApplyAtExit();
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}

/// <summary>Puts the install folder on the user's PATH so "halka" works in any terminal.</summary>
public static class UserPath
{
    static string Clean(string dir) => dir.TrimEnd('\\', '/');

    public static string Added(string path, string dir)
    {
        var parts = path.Split(';', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => Clean(p).Equals(Clean(dir), StringComparison.OrdinalIgnoreCase))
            ? path : string.Join(';', [.. parts, Clean(dir)]);
    }

    public static string Removed(string path, string dir) => string.Join(';',
        path.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Clean(p).Equals(Clean(dir), StringComparison.OrdinalIgnoreCase)));

    public static void Add(string dir) => Edit(p => Added(p, dir));
    public static void Remove(string dir) => Edit(p => Removed(p, dir));

    static void Edit(Func<string, string> change)
    {
        if (!OperatingSystem.IsWindows()) return;
        // Read unexpanded so entries such as %USERPROFILE%\bin survive the rewrite.
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey("Environment");
        var now = key.GetValue("Path", "", Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        var next = change(now);
        if (next == now) return;
        key.SetValue("Path", next, Microsoft.Win32.RegistryValueKind.ExpandString);
        // Setting any variable through this API tells running programs that the environment changed.
        Environment.SetEnvironmentVariable("HALKA_PATH_REFRESH", null, EnvironmentVariableTarget.User);
    }
}
