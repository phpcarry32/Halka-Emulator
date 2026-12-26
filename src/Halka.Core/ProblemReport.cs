// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Text.RegularExpressions;

namespace Halka.Core;

/// <summary>
/// Fills in a bug report on GitHub. Halka only opens the page; the person reads it, adds to it and sends it.
/// Reports are public, so names, addresses and logins are taken out first.
/// </summary>
public static partial class ProblemReport
{
    public const string Page = "https://github.com/phpcarry32/Halka-Emulator/issues/new";

    [GeneratedRegex("""((?:[A-Za-z]:)?[\\/](?:Users|home)[\\/])[^\\/\r\n"'<>|]+""", RegexOptions.IgnoreCase)] private static partial Regex Profile();
    [GeneratedRegex(@"[^\s@:/'""<>]+@[^\s@:/'""<>]+\.[A-Za-z]{2,}")] private static partial Regex Mail();
    [GeneratedRegex(@"\b(?!127\.|10\.0\.2\.)\d{1,3}(?:\.\d{1,3}){3}\b")] private static partial Regex Address();
    [GeneratedRegex(@"(?<!\w)\+?\d{7,}(?!\w)")] private static partial Regex Number();

    public static string Clean(string text, string? proxy)
    {
        if (proxy is not null)
        {
            text = text.Replace(proxy, "(proxy)");
            try
            {
                var p = ProxySpec.Parse(proxy);
                foreach (var secret in new[] { p.Password, p.User, p.Host }.Where(x => !string.IsNullOrEmpty(x)))
                    text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(secret!)}(?!\w)", "(proxy)", RegexOptions.IgnoreCase);
            }
            catch (HalkaException) { }
        }
        text = Profile().Replace(text, "$1(name)");
        text = Mail().Replace(text, "(email)");
        text = Address().Replace(text, "(address)");
        return Number().Replace(text, "(number)");
    }

    /// <summary>Measured as it stands in the link, where a letter that is not English takes nine signs.</summary>
    static string Short(string s, int most)
    {
        if (Uri.EscapeDataString(s).Length <= most) return s;
        while (Uri.EscapeDataString(s).Length > most) s = s[..(s.Length * 9 / 10)];
        return s.TrimEnd() + " ...";
    }

    public static string Link(string version, HalkaConfig c, string? problem)
    {
        // A link that is too long is refused by GitHub.
        problem = string.IsNullOrWhiteSpace(problem) ? null : Short(Clean(problem.Trim(), c.Proxy), 3500);
        var body = $"""
            **What happened, and what did you do just before?**


            {(problem is null ? "" : $"**Halka said**\n\n```\n{problem.Replace("```", "'''")}\n```\n\n")}**This PC**

            - Halka {version}, {(OperatingSystem.IsWindows() ? "Windows" : Environment.OSVersion.Platform)} {Environment.OSVersion.Version}
            - {AndroidImage.TitleOf(c.Image ?? AndroidImage.Original)}, {c.RamMb} MB memory, {c.Cores} cores, graphics: {c.Gpu}, proxy: {(c.Proxy is null ? "no" : "yes")}
            - PC: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0} GB memory, {Environment.ProcessorCount} threads

            Everyone can read this report. Please leave out passwords, phone numbers and email addresses, also in screenshots.
            """.Replace("\r\n", "\n");
        var title = problem is null ? "" : Short(problem.Split('\n')[0].Trim(), 300);
        return $"{Page}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
    }
}
