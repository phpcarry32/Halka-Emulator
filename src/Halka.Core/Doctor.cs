// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.Core;

public sealed record Check(string Name, bool Ok, string Detail, string? Fix = null);

public static class Doctor
{
    public static async Task<List<Check>> RunAsync(HalkaPaths paths, HalkaConfig config, CancellationToken ct = default)
    {
        var list = new List<Check>
        {
            new("64-bit processor", Environment.Is64BitOperatingSystem, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString()),
        };
        var mem = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1e9;
        list.Add(new("Memory", mem * 1000 > config.RamMb * 1.5, $"{mem:0.#} GB in the computer, {config.RamMb} MB for Android",
            "Lower it with: halka config ram 2560"));
        var root = Directory.Exists(paths.Home) ? paths.Home : Path.GetPathRoot(paths.Home)!;
        var free = new DriveInfo(root).AvailableFreeSpace / 1e9;
        list.Add(new("Disk space", free > (paths.IsInstalled ? 3 : 15), $"{free:0.#} GB free", "Free some space on this drive."));
        list.Add(new("Android engine", paths.IsInstalled, paths.IsInstalled ? "installed" : "not installed", "Run: halka setup"));
        list.Add(new("Android version", paths.HasImage(config.Image), AndroidImage.TitleOf(config.Image ?? "") + (paths.HasImage(config.Image) ? "" : ", not installed"), $"Run: halka {(paths.Device == HalkaPaths.DefaultDevice ? "" : $"-d {paths.Device} ")}setup"));
        if (paths.IsInstalled)
        {
            try
            {
                var r = await Shell.RunAsync(paths.EmulatorExe, ["-accel-check"], TimeSpan.FromSeconds(20), ct: ct);
                list.Add(new("Hardware acceleration", r.Code == 0, FirstUsefulLine(r.Text + "\n" + r.Error),
                    OperatingSystem.IsWindows()
                        ? "In an administrator terminal run: dism /online /enable-feature /featurename:HypervisorPlatform /all  then restart the PC."
                        : OperatingSystem.IsMacOS() ? "This Mac needs macOS's own virtualization, which every Mac since 2012 has. Virtual machines often do not." : "Enable KVM for this user."));
            }
            catch (HalkaException e) { list.Add(new("Hardware acceleration", false, e.Message)); }
        }
        return list;
    }

    internal static string FirstUsefulLine(string s) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault(l => l is not ("accel:" or "accel") && !int.TryParse(l, out _)) ?? "no answer";
}
