// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using Microsoft.Win32;

namespace Halka.Core;

/// <summary>
/// Laptops often have two graphics cards, and Windows may give the engine the weaker one to save power.
/// This asks Windows for the faster one, the same choice as Settings, System, Display, Graphics, "High performance".
/// </summary>
public static class GraphicsCard
{
    const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences", Fast = "GpuPreference=2;";

    /// <summary>The programs of the engine that draw, with and without a window. Windows knows them by their full path.</summary>
    public static IEnumerable<string> Programs(string emulatorExe)
    {
        var qemu = Path.Combine(Path.GetDirectoryName(emulatorExe)!, "qemu");
        return Directory.Exists(qemu)
            ? [emulatorExe, .. Directory.EnumerateFiles(qemu, "qemu-system-x86_64*.exe", SearchOption.AllDirectories)]
            : [emulatorExe];
    }

    /// <summary>A choice that the person made in Windows stays. Failing only means that Windows goes on choosing by itself.</summary>
    public static void PreferFast(string emulatorExe)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            foreach (var exe in Programs(emulatorExe))
                if (key?.GetValue(exe) is not null) continue;
                else if (Machine.IsStoreCopy) { if (!SetOutside(exe)) return; }
                else Registry.SetValue(@"HKEY_CURRENT_USER\" + Key, exe, Fast);
        }
        catch (Exception e) when (IsRefused(e)) { }
    }

    /// <summary>What the copy from the Store writes itself is seen by nobody else, so a program outside its package does it.</summary>
    /// <returns>False when it hangs. Then the start of Android must not wait for it once more.</returns>
    static bool SetOutside(string exe)
    {
        using var p = Detached.Start(Path.Combine(Environment.SystemDirectory, "reg.exe"),
            ["add", @"HKCU\" + Key, "/v", exe, "/t", "REG_SZ", "/d", Fast, "/f"], new Dictionary<string, string>(), null);
        return p.WaitForExit(3000);
    }

    /// <summary>Takes the entries back when Halka is removed. One that the person has changed stays.</summary>
    public static void Forget(string emulatorExe)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            foreach (var exe in Programs(emulatorExe))
                if (key?.GetValue(exe) is Fast) key.DeleteValue(exe, false);
        }
        catch (Exception e) when (IsRefused(e)) { }
    }

    static bool IsRefused(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException
        or System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException;
}
