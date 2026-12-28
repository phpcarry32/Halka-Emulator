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
    const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences";

    /// <summary>The programs of the engine that draw, below its folder.</summary>
    public static IEnumerable<string> Programs(string emulatorExe)
    {
        var qemu = Path.Combine(Path.GetDirectoryName(emulatorExe)!, "qemu");
        return Directory.Exists(qemu)
            ? [emulatorExe, .. Directory.EnumerateFiles(qemu, "qemu-system-*.exe", SearchOption.AllDirectories)]
            : [emulatorExe];
    }

    /// <summary>A choice that the person made in Windows stays. Failing only means that Windows goes on choosing by itself.</summary>
    public static void PreferFast(string emulatorExe)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            foreach (var exe in Programs(emulatorExe))
                if (key.GetValue(exe) is null) key.SetValue(exe, "GpuPreference=2;");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }
}
