using System.Text.Json;
using System.Text.Json.Serialization;

namespace Halka.Core;

public sealed record HalkaConfig
{
    public int RamMb { get; init; }
    public int Cores { get; init; }
    public int Width { get; init; } = 720;
    public int Height { get; init; } = 1280;
    public int Density { get; init; } = 320;
    public string Gpu { get; init; } = "host";
    public bool Watchdog { get; init; } = true;
    public bool QuickBoot { get; init; } = true;
    /// <summary>SHA-256 of the Android SDK license text the user accepted, or null.</summary>
    public string? AcceptedLicense { get; init; }

    public static readonly string[] GpuModes = ["host", "auto", "swiftshader_indirect"];

    /// <summary>Defaults sized to the PC: small machines get a smaller guest.</summary>
    public static HalkaConfig DefaultsFor(long totalRamBytes, int logicalCores)
    {
        var gb = totalRamBytes / (1024.0 * 1024 * 1024);
        return new HalkaConfig
        {
            RamMb = gb < 7.5 ? 1536 : 2048,
            Cores = logicalCores >= 8 ? 4 : 2,
        };
    }

    public static HalkaConfig DefaultsForThisPc() =>
        DefaultsFor(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, Environment.ProcessorCount);

    public static HalkaConfig Load(HalkaPaths paths)
    {
        if (!File.Exists(paths.ConfigFile)) return DefaultsForThisPc();
        try
        {
            var c = JsonSerializer.Deserialize(File.ReadAllText(paths.ConfigFile), HalkaJson.Default.HalkaConfig)
                    ?? DefaultsForThisPc();
            var d = DefaultsForThisPc();
            return c with { RamMb = c.RamMb == 0 ? d.RamMb : c.RamMb, Cores = c.Cores == 0 ? d.Cores : c.Cores };
        }
        catch (JsonException e)
        {
            throw new HalkaException($"Settings file is damaged: {paths.ConfigFile} ({e.Message}). Fix or delete it.");
        }
    }

    public void Save(HalkaPaths paths) => AtomicFile.Write(paths.ConfigFile,
        JsonSerializer.Serialize(this, HalkaJson.Default.HalkaConfig));

    public static readonly string[] Keys =
        ["ram", "cores", "width", "height", "density", "gpu", "watchdog", "quickboot"];

    public string Get(string key) => key.ToLowerInvariant() switch
    {
        "ram" => RamMb.ToString(),
        "cores" => Cores.ToString(),
        "width" => Width.ToString(),
        "height" => Height.ToString(),
        "density" => Density.ToString(),
        "gpu" => Gpu,
        "watchdog" => Watchdog ? "on" : "off",
        "quickboot" => QuickBoot ? "on" : "off",
        _ => throw UnknownKey(key),
    };

    public HalkaConfig With(string key, string value) => key.ToLowerInvariant() switch
    {
        "ram" => this with { RamMb = Int(key, value, 1024, 16384) },
        "cores" => this with { Cores = Int(key, value, 1, 16) },
        "width" => this with { Width = Int(key, value, 320, 3840) },
        "height" => this with { Height = Int(key, value, 320, 3840) },
        "density" => this with { Density = Int(key, value, 120, 640) },
        "gpu" => this with { Gpu = OneOf(key, value, GpuModes) },
        "watchdog" => this with { Watchdog = OneOf(key, value, "on", "off") == "on" },
        "quickboot" => this with { QuickBoot = OneOf(key, value, "on", "off") == "on" },
        _ => throw UnknownKey(key),
    };

    static HalkaException UnknownKey(string key) =>
        new($"Unknown setting '{key}'. Choose from: {string.Join(", ", Keys)}");

    static int Int(string key, string v, int min, int max) =>
        int.TryParse(v, out var n) && n >= min && n <= max
            ? n : throw new HalkaException($"{key} must be a whole number from {min} to {max}.");

    static string OneOf(string key, string v, params string[] allowed) =>
        allowed.Contains(v) ? v : throw new HalkaException($"{key} must be one of: {string.Join(", ", allowed)}");
}

public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HalkaConfig))]
[JsonSerializable(typeof(RunInfo))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class HalkaJson : JsonSerializerContext;
