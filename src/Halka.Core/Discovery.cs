// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.Core;

/// <summary>What the engine publishes about each running device in a pid_*.ini file.</summary>
public sealed record Discovery(int Pid, string? GrpcToken)
{
    static IEnumerable<string> Dirs(HalkaPaths paths)
    {
        // ANDROID_EMULATOR_HOME, which Halka sets, moves the folder here.
        yield return Path.Combine(paths.Home, "avd", "running");
        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "avd", "running");
        else if (OperatingSystem.IsMacOS())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "TemporaryItems", "avd", "running");
        else if (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } x)
            yield return Path.Combine(x, "avd", "running");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".android", "avd", "running");
    }

    public static Dictionary<string, string> ParseIni(string text) => text
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(l => l.Split('=', 2)).Where(a => a.Length == 2)
        .GroupBy(a => a[0]).ToDictionary(g => g.Key, g => g.Last()[1]);

    public static Discovery? Find(HalkaPaths paths, int grpcPort)
    {
        foreach (var dir in Dirs(paths).Where(Directory.Exists))
            foreach (var f in new DirectoryInfo(dir).GetFiles("pid_*.ini").OrderByDescending(f => f.LastWriteTimeUtc))
                try
                {
                    var ini = ParseIni(File.ReadAllText(f.FullName));
                    if (ini.GetValueOrDefault("grpc.port") == grpcPort.ToString()
                        && int.TryParse(Path.GetFileNameWithoutExtension(f.Name)["pid_".Length..], out var pid))
                        return new(pid, ini.GetValueOrDefault("grpc.token"));
                }
                catch (IOException) { }
        return null;
    }

    /// <summary>The device's own token, else the console token that the engine is told to reuse.</summary>
    public static string? Token(HalkaPaths paths, int grpcPort) => Find(paths, grpcPort)?.GrpcToken
        ?? (File.Exists(ConsoleClient.TokenFile) ? File.ReadAllText(ConsoleClient.TokenFile).Trim() : null);
}
