// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Text.RegularExpressions;

namespace Halka.Core;

/// <summary>Creates, clones and removes virtual phones. The number of phones is limited only by disk space.</summary>
public sealed partial class DeviceManager(HalkaPaths paths)
{
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,30}[a-z0-9])?$")] private static partial Regex ValidName();

    public static string CheckName(string name)
    {
        name = name.Trim().ToLowerInvariant();
        return ValidName().IsMatch(name) ? name
            : throw new HalkaException("A device name may use a-z, 0-9 and dashes, up to 32 characters, for example: work-phone");
    }

    /// <summary>All phones, the original first. It is listed even before its first start.</summary>
    public List<string> List()
    {
        var folder = Path.GetDirectoryName(paths.ConfigFile)!;
        var names = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!) : [];
        return [HalkaPaths.DefaultDevice, .. names.Where(n => n != HalkaPaths.DefaultDevice && ValidName().IsMatch(n)).OrderBy(SortKey, StringComparer.Ordinal)];
    }

    // Puts phone-2 before phone-10.
    static string SortKey(string n) => Digits().Replace(n, m => m.Value.PadLeft(12, '0'));
    [GeneratedRegex("[0-9]+")] private static partial Regex Digits();

    public List<string> Running() => [.. List().Where(d => new EmulatorHost(paths.For(d)).Current() is not null)];

    /// <summary>Changes the Android version of a phone that has not been used yet.</summary>
    public void SetImage(string name, string image)
    {
        var p = Need(name);
        var c = HalkaConfig.Load(p);
        if (c.Image == image) return;
        // An existing data folder belongs to the version that made it; another one could destroy it.
        if (Directory.Exists(p.AvdDir))
            throw new HalkaException($"'{p.Device}' already holds {AndroidImage.TitleOf(c.Image!)} with your data. Make a new device for another version, or empty this one: halka reset {p.Device}");
        HalkaConfig.Change(p, now => now with { Image = image });
    }

    public bool Exists(string name) => name == HalkaPaths.DefaultDevice || File.Exists(paths.For(name).ConfigFile);

    public HalkaPaths Need(string name)
    {
        name = CheckName(name);
        return Exists(name) ? paths.For(name) : throw new HalkaException($"There is no device called '{name}'. See: halka devices");
    }

    public string NextName(string from)
    {
        var stem = TrailingNumber().Replace(from, "");
        if (stem.Length > 24) stem = stem[..24].TrimEnd('-');
        for (var i = 2; ; i++) if (!Exists($"{stem}-{i}")) return $"{stem}-{i}";
    }
    [GeneratedRegex("-[0-9]+$")] private static partial Regex TrailingNumber();

    [GeneratedRegex("^(all|con|prn|aux|nul|com[0-9]|lpt[0-9])$")] private static partial Regex Reserved();

    HalkaPaths Fresh(string? name, string from)
    {
        name = CheckName(name ?? NextName(from));
        // "-d all" means every device, and Windows keeps the others for itself.
        if (Reserved().IsMatch(name)) throw new HalkaException($"A device cannot be called '{name}'. Choose another name.");
        var p = paths.For(name);
        if (Exists(name) || Directory.Exists(p.AvdDir)) throw new HalkaException($"A device called '{name}' already exists.");
        return p;
    }

    /// <summary>Adds a brand-new, empty phone.</summary>
    public string Create(string? name = null, string? image = null)
    {
        image ??= AndroidImage.Recommended;
        var p = Fresh(name, HalkaPaths.DefaultDevice);
        (HalkaConfig.DefaultsForThisPc() with { Image = image }).Save(p);
        return p.Device;
    }

    static bool SkipWhenCloning(string file) =>
        file.EndsWith(".lock", StringComparison.Ordinal) || file is "hardware-qemu.ini" or "emu-launch-params.txt" or "read-snapshot.txt";

    /// <summary>Copies a phone with its apps, files and settings.</summary>
    public string Clone(string from, string? name = null, CancellationToken ct = default)
    {
        var src = Need(from);
        if (new EmulatorHost(src).Current() is not null)
            throw new HalkaException($"Stop '{src.Device}' first, so that its data can be copied safely.");
        if (Directory.Exists(Path.Combine(src.AvdDir, "snapshots", "default_boot")) && !File.Exists(src.WrittenFile))
            throw new HalkaException($"The newest files of '{src.Device}' are not on the disk yet. Start it once, stop it, then clone it.");
        var dst = Fresh(name, src.Device);
        // Read before anything is copied: damaged settings must not leave half a device behind.
        var config = HalkaConfig.Load(src);
        if (Directory.Exists(src.AvdDir))
        {
            var staging = dst.AvdDir + ".new";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            // Quick-start snapshots hold paths of the original device, so a clone makes its own after its first start.
            var files = Files(src.AvdDir, "").ToList();
            var size = files.Sum(f => new FileInfo(Path.Combine(src.AvdDir, f)).Length);
            Directory.CreateDirectory(staging);
            if (new DriveInfo(staging).AvailableFreeSpace < size + (1L << 30))
            {
                Directory.Delete(staging, true);
                throw new HalkaException($"Not enough disk space: this clone needs about {size / 1e9 + 1:0.#} GB.");
            }
            try
            {
                foreach (var f in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var target = Path.Combine(staging, f);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(Path.Combine(src.AvdDir, f), target);
                }
                Directory.Move(staging, dst.AvdDir);
            }
            catch { if (Directory.Exists(staging)) Directory.Delete(staging, true); throw; }
        }
        config.Save(dst);
        return dst.Device;
    }

    static IEnumerable<string> Files(string root, string rel)
    {
        var dir = Path.Combine(root, rel);
        foreach (var f in Directory.GetFiles(dir).Select(f => Path.GetFileName(f)!).Where(f => !SkipWhenCloning(f))) yield return Path.Combine(rel, f);
        foreach (var d in Directory.GetDirectories(dir).Select(d => Path.GetFileName(d)!).Where(d => d != "snapshots" && !d.EndsWith(".lock")))
            foreach (var f in Files(root, Path.Combine(rel, d))) yield return f;
    }

    void NeedStopped(HalkaPaths p)
    {
        if (new EmulatorHost(p).Current() is not null) throw new HalkaException($"Stop '{p.Device}' first.");
    }

    /// <summary>Erases apps and data but keeps the phone and its settings, like a factory reset.</summary>
    public void Reset(string name)
    {
        var p = Need(name);
        NeedStopped(p);
        if (Directory.Exists(p.AvdDir)) Directory.Delete(p.AvdDir, true);
    }

    public void Delete(string name)
    {
        var p = Need(name);
        if (p.Device == HalkaPaths.DefaultDevice) throw new HalkaException("The original device cannot be deleted. To empty it use: halka reset");
        NeedStopped(p);
        if (Directory.Exists(p.AvdDir)) Directory.Delete(p.AvdDir, true);
        foreach (var f in new[] { p.AvdIni, p.LogFile, p.RunFile, p.ConfigFile }.Where(File.Exists)) File.Delete(f);
    }
}
