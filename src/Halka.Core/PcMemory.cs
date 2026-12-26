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
        if (!File.Exists("/proc/meminfo")) return null;
        var line = File.ReadLines("/proc/meminfo").FirstOrDefault(l => l.StartsWith("MemAvailable:", StringComparison.Ordinal));
        return line is null ? null : long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) * 1024;
    }

    /// <summary>
    /// What must be free before a start. Android fills its memory slowly, so a lone device may begin with less:
    /// Windows makes room by moving idle programs aside. Further devices need all of it, or the whole PC starts to crawl.
    /// </summary>
    public static long Needed(HalkaConfig c, bool alone) =>
        (c.RamMb + (alone ? -512L : 512L) + (AndroidImage.TypeOf(c.Image ?? AndroidImage.Original) == "light" ? 0 : 512)) << 20;

    public static void Require(HalkaConfig c, bool alone)
    {
        var need = Needed(c, alone);
        if (Free() is { } free && free < need)
            throw new HalkaException($"Only {free / 1073741824.0:0.0} GB of memory is free and this device needs about {need / 1073741824.0:0.0} GB. "
                + "Close some programs or stop another device.");
    }
}
