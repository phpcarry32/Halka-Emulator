// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.App;

/// <summary>Makes "halka" work in the Terminal of a Mac, as the installer does on Windows. Needs no administrator.</summary>
public static class MacTerminal
{
    const string Mark = "# Halka Emulator";

    /// <summary>The same file with exactly one line for Halka, which follows when the program was moved.</summary>
    public static string Added(string profile, string folder)
    {
        var line = $"export PATH=\"$PATH:{folder.TrimEnd('/')}\" {Mark}";
        var rest = profile.Split('\n').Where(l => !l.EndsWith(Mark, StringComparison.Ordinal)).ToList();
        while (rest.Count > 0 && rest[^1].Length == 0) rest.RemoveAt(rest.Count - 1);
        return string.Join('\n', [.. rest, line, ""]);
    }

    public static void Add()
    {
        // Opened straight from a download, macOS runs a copy in a place that is gone tomorrow.
        if (AppContext.BaseDirectory.Contains("/AppTranslocation/")) return;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".zprofile");
        try
        {
            var now = File.Exists(file) ? File.ReadAllText(file) : "";
            var next = Added(now, AppContext.BaseDirectory);
            // Written in place, because this file is often a link to somewhere else.
            if (next != now) File.WriteAllText(file, next);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
