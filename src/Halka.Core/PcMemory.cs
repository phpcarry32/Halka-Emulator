// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Runtime.InteropServices;

namespace Halka.Core;

public static partial class PcMemory
{
    [StructLayout(LayoutKind.Sequential)]
    struct Status { public uint Length, Load; public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended; }

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Query(ref Status s);

    /// <summary>Memory in bytes that is free to use right now, or null when the system does not say.</summary>
    public static long? Free()
    {
        if (OperatingSystem.IsWindows())
        {
            var s = new Status { Length = (uint)Marshal.SizeOf<Status>() };
            return Query(ref s) ? (long)s.Available : null;
        }
        if (OperatingSystem.IsMacOS())
            try { return FromVmStat(Shell.RunAsync("/usr/bin/vm_stat", [], TimeSpan.FromSeconds(5)).GetAwaiter().GetResult().Text); }
            catch (HalkaException) { return null; }
        return FromProc("MemAvailable:");
    }

    static long? FromProc(string name)
    {
        if (!File.Exists("/proc/meminfo")) return null;
        var line = File.ReadLines("/proc/meminfo").FirstOrDefault(l => l.StartsWith(name, StringComparison.Ordinal));
        return line is null ? null : long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) * 1024;
    }

    /// <summary>All the memory of the PC in bytes, or null when the system does not say.</summary>
    public static long? Total()
    {
        if (OperatingSystem.IsWindows())
        {
            var s = new Status { Length = (uint)Marshal.SizeOf<Status>() };
            return Query(ref s) ? (long)s.Total : null;
        }
        if (!OperatingSystem.IsMacOS()) return FromProc("MemTotal:");
        return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes is > 0 and var all ? all : null;
    }

    /// <summary>macOS counts memory in pages, and gives back the ones that are only kept in case they are needed again.</summary>
    public static long? FromVmStat(string text)
    {
        long Number(string after) => text.Split('\n').FirstOrDefault(l => l.Contains(after)) is { } l
            && long.TryParse(new string([.. l[(l.IndexOf(after, StringComparison.Ordinal) + after.Length)..].Where(char.IsAsciiDigit)]), out var n) ? n : 0;
        var page = Number("page size of ");
        return page == 0 ? null : page * (Number("Pages free:") + Number("Pages inactive:") + Number("Pages speculative:"));
    }

    /// <summary>
    /// What must be free before a start. Android fills its memory slowly, so a lone device may begin with less:
    /// Windows makes room by moving idle programs aside. Further devices need all of it, or the whole PC starts to crawl.
    /// </summary>
    public static long Needed(HalkaConfig c, bool alone) =>
        (c.RamMb + (alone ? -512L : 512L) + (AndroidImage.TypeOf(c.Image ?? AndroidImage.Original) == "light" ? 0 : 512)) << 20;

    /// <summary>
    /// What a running device will still take. Google Play devices grow to about 4.5 GB in their first minutes, so right
    /// after a start the free memory looks larger than it is. Two of them left an 8 GB machine with 0.2 GB.
    /// </summary>
    public static long StillToCome(HalkaConfig c, long used) =>
        AndroidImage.TypeOf(c.Image ?? AndroidImage.Original) == "light" ? 0 : Math.Max(0, ((c.RamMb + 2048L) << 20) - used);

    /// <summary>What must be free to start this device now, with everything that is already running.</summary>
    public static long NeededNow(HalkaPaths paths, HalkaConfig c)
    {
        var running = new DeviceManager(paths).Running();
        return Needed(c, running.Count == 0)
            + running.Sum(d => StillToCome(HalkaConfig.Load(paths.For(d)), new EmulatorHost(paths.For(d)).MemoryBytes()));
    }

    public static void Require(HalkaPaths paths, HalkaConfig c)
    {
        var need = NeededNow(paths, c);
        if (Free() is { } free && free < need)
            throw new HalkaException($"Only {free / 1073741824.0:0.0} GB of memory is free and this device needs about {need / 1073741824.0:0.0} GB. "
                + "Close some programs or stop another device.");
    }
}
