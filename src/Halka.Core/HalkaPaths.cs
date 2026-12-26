namespace Halka.Core;

/// <summary>Everything Halka writes lives under one per-user folder, never in the project or install folder.</summary>
public sealed class HalkaPaths
{
    public string Home { get; }

    public HalkaPaths(string? home = null)
    {
        home ??= Environment.GetEnvironmentVariable("HALKA_HOME");
        Home = Path.GetFullPath(string.IsNullOrWhiteSpace(home)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".halka")
            : home);
    }

    static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    public string Sdk => Path.Combine(Home, "sdk");
    public string Avds => Path.Combine(Home, "avd");
    public string Downloads => Path.Combine(Home, "downloads");
    public string ConfigFile => Path.Combine(Home, "config.json");
    public string InstalledFile => Path.Combine(Home, "installed.json");
    public string RunFile => Path.Combine(Home, "run.json");
    public string LogFile => Path.Combine(Home, "emulator.log");
    public string EmulatorExe => Path.Combine(Sdk, "emulator", Exe("emulator"));
    public string AdbExe => Path.Combine(Sdk, "platform-tools", Exe("adb"));
    public string SystemImage => Path.Combine(Sdk, "system-images", "android-34", "default", "x86_64");
    public string AvdDir => Path.Combine(Avds, Avd.Name + ".avd");
    public string AvdIni => Path.Combine(Avds, Avd.Name + ".ini");

    public bool IsInstalled =>
        File.Exists(EmulatorExe) && File.Exists(AdbExe) && File.Exists(Path.Combine(SystemImage, "system.img"));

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
public sealed class HalkaException(string message) : Exception(message);
