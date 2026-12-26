// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Runtime.InteropServices;
using Halka.Core;

namespace Halka.App;

/// <summary>
/// Windows remembers the picture of a program by its path, so after an update the taskbar and the shortcuts can keep
/// showing the old logo. This tells Windows, once for each new version, to look again.
/// </summary>
public static class IconRefresh
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern void SHChangeNotify(int what, uint flags, string? item1, string? item2);
    const int UpdateItem = 0x2000, IconsChanged = 0x08000000;
    const uint Path = 0x0005, NoItem = 0x0000, Flush = 0x1000;

    /// <returns>True when this version runs here for the first time.</returns>
    public static bool IsNew(HalkaPaths home, string version)
    {
        var file = System.IO.Path.Combine(home.Home, "app-version.txt");
        try
        {
            if (File.Exists(file) && File.ReadAllText(file).Trim() == version) return false;
            AtomicFile.Write(file, version);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static void Run()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.ProcessPath is { } exe) SHChangeNotify(UpdateItem, Path, exe, null);
        SHChangeNotify(IconsChanged, NoItem | Flush, null, null);
    }
}
