// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Halka.Core;

public sealed record HalkaConfig
{
    /// <summary>Which official Android image the phone uses, see <see cref="AndroidImage"/>. Fixed once the phone has data.</summary>
    public string? Image { get; init; }

    public int RamMb { get; init; } = MinRamMb;
    public int Cores { get; init; } = 2;
    public int Width { get; init; } = 720;
    public int Height { get; init; } = 1280;
    public int Density { get; init; } = 320;
    public string Gpu { get; init; } = "host";
    public bool Watchdog { get; init; } = true;
    public bool QuickBoot { get; init; } = true;
    /// <summary>As typed, see <see cref="ProxySpec"/>. May hold a password, so it is not among <see cref="Keys"/>, and on Windows it is stored encrypted.</summary>
    [JsonConverter(typeof(SecretText))]
    public string? Proxy { get; init; }
    public bool ProxyTimeZone { get; init; } = true;
    public bool ProxyWebRtc { get; init; } = true;
    /// <summary>The DNS server's name or "off", see <see cref="DnsControl"/>. Null while nobody has chosen one in Halka.</summary>
    public string? Dns { get; init; }
    /// <summary>The engine raises anything lower to this, so smaller values would be a false promise.</summary>
    public const int MinRamMb = 2560;

    public static readonly string[] GpuModes = ["host", NoVulkan, "auto", "swiftshader_indirect"];
    /// <summary>The PC's GPU, but without Vulkan. Chrome draws with Vulkan, and with some graphics drivers it then stays black.</summary>
    public const string NoVulkan = "host-no-vulkan";
    /// <summary>The word that the engine knows.</summary>
    [JsonIgnore] public string EngineGpu => Gpu == NoVulkan ? "host" : Gpu;

    /// <summary>Defaults sized to the PC.</summary>
    public static HalkaConfig DefaultsFor(int logicalCores, long totalMemory = 0)
    {
        return new HalkaConfig
        {
            Image = AndroidImage.Recommended,
            // The tall shape of today's phones, at a size that stays light to draw.
            Width = 720, Height = 1600, Density = 280,
            // Android with Google Play is quicker with more memory, and a PC with 24 GB or more does not miss it.
            RamMb = totalMemory >= 23L << 30 ? 4096 : MinRamMb,
            Cores = logicalCores >= 8 ? 4 : 2,
        };
    }

    public static HalkaConfig DefaultsForThisPc() =>
        DefaultsFor(Environment.ProcessorCount, PcMemory.Total() ?? 0);

    public static HalkaConfig Load(HalkaPaths paths)
    {
        if (!File.Exists(paths.ConfigFile)) return DefaultsForThisPc();
        try
        {
            // A file from an older version lacks the newer settings. Left alone they would be read as "no" or nothing, not as the default.
            var all = JsonSerializer.SerializeToNode(new HalkaConfig(), HalkaJson.Default.HalkaConfig)!.AsObject();
            foreach (var (k, v) in JsonNode.Parse(AtomicFile.Read(paths.ConfigFile)) as JsonObject ?? []) all[k] = v?.DeepClone();
            var c = all.Deserialize(HalkaJson.Default.HalkaConfig)!;
            if (!GpuModes.Contains(c.Gpu)) c = c with { Gpu = "host" };
            var d = DefaultsForThisPc();
            return c with { Image = AndroidImage.IsValid(c.Image) ? c.Image : AndroidImage.Original, RamMb = Math.Max(c.RamMb, MinRamMb), Cores = c.Cores == 0 ? d.Cores : c.Cores };
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw new HalkaException($"Settings file is damaged: {paths.ConfigFile} ({e.Message}). Fix or delete it.");
        }
    }

    public void Save(HalkaPaths paths) => AtomicFile.Write(paths.ConfigFile,
        JsonSerializer.Serialize(this, HalkaJson.Default.HalkaConfig));

    /// <summary>Changes the settings as they are on the disk now. The window and the terminal take turns, or one would undo what the other just saved.</summary>
    public static HalkaConfig Change(HalkaPaths paths, Func<HalkaConfig, HalkaConfig> change)
    {
        Directory.CreateDirectory(paths.RunDir);
        using var turn = WaitForTurn(Path.Combine(paths.RunDir, paths.Device + ".config.lock"));
        var now = Load(paths);
        var next = change(now);
        if (next != now || !File.Exists(paths.ConfigFile)) next.Save(paths);
        return next;
    }

    static FileStream WaitForTurn(string file)
    {
        for (var i = 0; ; i++)
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (i < 250) { Thread.Sleep(20); }
    }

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
        "ram" => this with { RamMb = Int(key, value, MinRamMb, 16384) },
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
        // A name of its own: the window and the terminal may write the same file at the same moment.
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, text);
            Patiently(() => { File.Move(tmp, path, overwrite: true); return true; });
        }
        catch { File.Delete(tmp); throw; }
    }

    /// <summary>Lets others replace or remove the file meanwhile.</summary>
    public static string Read(string path) => Patiently(() =>
    {
        using var f = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return f.ReadToEnd();
    });

    public static void Delete(string path) => Patiently(() => { if (File.Exists(path)) File.Delete(path); return true; });

    /// <summary>Windows refuses for a moment while the window, the terminal or a virus scanner has the same file open.</summary>
    static T Patiently<T>(Func<T> work)
    {
        for (var i = 0; ; i++)
            try { return work(); }
            catch (Exception e) when (OperatingSystem.IsWindows() && i < 25 && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(20); }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HalkaConfig))]
[JsonSerializable(typeof(RunInfo))]
[JsonSerializable(typeof(List<InputEvent>))]
[JsonSerializable(typeof(Dictionary<string, double[]>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class HalkaJson : JsonSerializerContext;
