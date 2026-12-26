using System.Text;

namespace Halka.Core;

public static class Avd
{
    public const string Name = "halka";

    public static string BuildConfig(HalkaConfig c)
    {
        var kv = new (string, string)[]
        {
            ("AvdId", Name),
            ("PlayStore.enabled", "false"),
            ("abi.type", "x86_64"),
            ("avd.ini.displayname", "Halka"),
            ("avd.ini.encoding", "UTF-8"),
            ("disk.dataPartition.size", "6G"),
            ("fastboot.forceColdBoot", c.QuickBoot ? "no" : "yes"),
            ("fastboot.forceFastBoot", c.QuickBoot ? "yes" : "no"),
            ("hw.accelerometer", "yes"),
            ("hw.audioInput", "yes"),
            ("hw.battery", "yes"),
            ("hw.camera.back", "none"),
            ("hw.camera.front", "none"),
            ("hw.cpu.arch", "x86_64"),
            ("hw.cpu.ncore", c.Cores.ToString()),
            ("hw.gps", "yes"),
            ("hw.gpu.enabled", "yes"),
            ("hw.gpu.mode", c.Gpu),
            ("hw.gsmModem", "yes"),
            ("hw.keyboard", "yes"),
            ("hw.lcd.density", c.Density.ToString()),
            ("hw.lcd.height", c.Height.ToString()),
            ("hw.lcd.width", c.Width.ToString()),
            ("hw.mainKeys", "no"),
            ("hw.ramSize", c.RamMb.ToString()),
            ("hw.sdCard", "no"),
            ("image.sysdir.1", "system-images/android-34/default/x86_64/"),
            ("showDeviceFrame", "no"),
            ("tag.id", "default"),
            ("vm.heapSize", "256"),
        };
        var sb = new StringBuilder();
        foreach (var (k, v) in kv) sb.Append(k).Append('=').Append(v).Append('\n');
        return sb.ToString();
    }

    /// <summary>Writes the virtual device definition. User data inside the device is left alone.</summary>
    public static void Write(HalkaPaths p, HalkaConfig c)
    {
        Directory.CreateDirectory(p.AvdDir);
        // The emulator rejects an SDK root that has no "platforms" folder.
        Directory.CreateDirectory(Path.Combine(p.Sdk, "platforms"));
        AtomicFile.Write(p.AvdIni,
            $"avd.ini.encoding=UTF-8\npath={p.AvdDir}\npath.rel=avd/{Name}.avd\ntarget=android-34\n");
        AtomicFile.Write(Path.Combine(p.AvdDir, "config.ini"), BuildConfig(c));
    }
}
