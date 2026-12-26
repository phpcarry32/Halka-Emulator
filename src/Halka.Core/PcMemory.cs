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

    /// <summary>Refuses a start that would push the PC into swapping, which is what makes everything freeze.</summary>
    public static void Require(HalkaConfig c)
    {
        // Measured: the engine itself needs about 1 GB on top, and more with Google Play.
        var need = (c.RamMb + (AndroidImage.TypeOf(c.Image ?? AndroidImage.Original) == "light" ? 1024L : 1536L)) << 20;
        if (Free() is { } free && free < need)
            throw new HalkaException($"Only {free / 1073741824.0:0.0} GB of memory is free and this device needs about {need / 1073741824.0:0.0} GB. "
                + "Close some programs or stop another device.");
    }
}
