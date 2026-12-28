// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.Core;

/// <summary>Everything Halka writes lives under one per-user folder, never in the project or install folder.</summary>
public sealed class HalkaPaths
{
    public const string DefaultDevice = "halka";
    public string Home { get; }
    /// <summary>Which virtual phone these paths belong to. The engine and downloads are shared by all of them.</summary>
    public string Device { get; }

    public HalkaPaths(string? home = null, string device = DefaultDevice)
    {
        Device = device;
        home ??= Environment.GetEnvironmentVariable("HALKA_HOME");
        Home = Path.GetFullPath(string.IsNullOrWhiteSpace(home)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".halka")
            : home);
    }

    public HalkaPaths For(string device) => new(Home, device);

    static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    public string Sdk => Path.Combine(Home, "sdk");
    public string Avds => Path.Combine(Home, "avd");
    public string Downloads => Path.Combine(Home, "downloads");
    public string ConfigFile => Path.Combine(Home, "devices", Device + ".json");
    public string InstalledFile => Path.Combine(Home, "installed.json");
    public string LicenseFile => Path.Combine(Home, "license-accepted.txt");
    public string RunDir => Path.Combine(Home, "run");
    public string RunFile => Path.Combine(RunDir, Device + ".json");
    /// <summary>There while the phone is being stopped, so that a watching window does not take its silence for a fault.</summary>
    public string StoppingFile => Path.Combine(RunDir, Device + ".stopping");
    public string LogFile => Path.Combine(Home, "logs", Device + ".log");
    public string EmulatorExe => Path.Combine(Sdk, "emulator", Exe("emulator"));
    public string AdbExe => Path.Combine(Sdk, "platform-tools", Exe("adb"));
    public string ImageFolder(string image) => Path.Combine(Sdk, "system-images", AndroidImage.FolderOf(image));
    public string AvdDir => Path.Combine(Avds, Device + ".avd");
    /// <summary>Present while the device is off and every file inside Android has reached the disk.</summary>
    public string WrittenFile => Path.Combine(AvdDir, "halka-written");

    /// <summary>There from a start until the quick-start snapshot is saved again. See <see cref="EmulatorHost.MustStartFresh"/>.</summary>
    public string OpenFile => Path.Combine(AvdDir, "halka-open");
    /// <summary>The settings of the last start, which are also those of the quick-start snapshot.</summary>
    public string StartedWithFile => Path.Combine(AvdDir, "halka-started-with");
    /// <summary>There while a DNS server is tried: its name and what was set before. See <see cref="DnsControl"/>.</summary>
    public string DnsTrialFile => Path.Combine(AvdDir, "halka-dns-trial");

    /// <summary>There while Android may still hold a proxy that was removed in Halka. It lies beside the data, so a clone has it too.</summary>
    public string ProxyRemovedFile => Path.Combine(AvdDir, "halka-proxy-removed");
    public string AvdIni => Path.Combine(Avds, Device + ".ini");

    public bool HasImage(string? image) =>
        IsInstalled && image is not null && File.Exists(Path.Combine(ImageFolder(image), "system.img"));

    /// <summary>The engine itself, whatever Android versions there are.</summary>
    public bool IsInstalled => File.Exists(EmulatorExe) && File.Exists(AdbExe);

    /// <summary>User-visible folder for screenshots and recordings.</summary>
    public static string Pictures
    {
        get
        {
            var p = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(p)) p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(p, "Halka");
        }
    }
}

/// <summary>An expected failure with a message meant for the user.</summary>
public class HalkaException(string message) : Exception(message);

/// <summary>Somebody stopped the phone while it was starting. That was wanted, so the window shows no error.</summary>
public sealed class StoppedException() : HalkaException("The phone was stopped while it was starting.");
