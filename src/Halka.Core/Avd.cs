// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Text;

namespace Halka.Core;

public static class Avd
{
    public static string BuildConfig(string name, HalkaConfig c)
    {
        var image = c.Image ?? AndroidImage.Original;
        var kv = new (string, string)[]
        {
            ("AvdId", name),
            ("PlayStore.enabled", AndroidImage.TypeOf(image) == "play" ? "yes" : "no"),
            ("abi.type", AndroidImage.AbiOf(image)),
            ("avd.ini.displayname", name),
            ("avd.ini.encoding", "UTF-8"),
            ("disk.dataPartition.size", "6G"),
            ("fastboot.forceColdBoot", c.QuickBoot ? "no" : "yes"),
            ("fastboot.forceFastBoot", c.QuickBoot ? "yes" : "no"),
            ("hw.accelerometer", "yes"),
            ("hw.audioInput", "yes"),
            ("hw.battery", "yes"),
            ("hw.camera.back", "none"),
            ("hw.camera.front", "none"),
            ("hw.cpu.arch", AndroidImage.AbiOf(image) == "arm64-v8a" ? "arm64" : "x86_64"),
            ("hw.cpu.ncore", c.Cores.ToString()),
            ("hw.gps", "yes"),
            ("hw.gpu.enabled", "yes"),
            ("hw.gpu.mode", c.EngineGpu),
            ("hw.gsmModem", "yes"),
            ("hw.keyboard", "yes"),
            ("hw.lcd.density", c.Density.ToString()),
            ("hw.lcd.height", c.Height.ToString()),
            ("hw.lcd.width", c.Width.ToString()),
            ("hw.mainKeys", "no"),
            ("hw.ramSize", c.RamMb.ToString()),
            ("hw.sdCard", "no"),
            ("image.sysdir.1", $"system-images/{image.Replace(';', '/')}/"),
            ("showDeviceFrame", "no"),
            ("tag.id", AndroidImage.TagOf(image)),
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
            $"avd.ini.encoding=UTF-8\npath={p.AvdDir}\npath.rel=avd/{p.Device}.avd\ntarget={AndroidImage.PlatformOf(c.Image ?? AndroidImage.Original)}\n");
        AtomicFile.Write(Path.Combine(p.AvdDir, "config.ini"), BuildConfig(p.Device, c));
    }
}
