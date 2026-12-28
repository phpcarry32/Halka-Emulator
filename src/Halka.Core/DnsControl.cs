// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Net;
using System.Text.RegularExpressions;

namespace Halka.Core;

/// <summary>A well-known DNS service. The short name is for the terminal.</summary>
public sealed record DnsChoice(string Name, string Title, string Host, params string[] Addresses);

/// <summary>Chooses who looks up web addresses for a phone, with Android's own "Private DNS". The questions travel encrypted.</summary>
public sealed partial class DnsControl(EmulatorHost host)
{
    public const string Off = "off";

    public static readonly DnsChoice[] Known =
    [
        new("adguard", "AdGuard (blocks ads)", "dns.adguard-dns.com", "94.140.14.14", "94.140.15.15"),
        new("adguard-family", "AdGuard Family (also adult sites)", "family.adguard-dns.com", "94.140.14.15", "94.140.15.16"),
        new("cloudflare", "Cloudflare", "one.one.one.one", "1.1.1.1", "1.0.0.1"),
        new("google", "Google", "dns.google", "8.8.8.8", "8.8.4.4"),
        new("quad9", "Quad9 (blocks harmful sites)", "dns.quad9.net", "9.9.9.9", "149.112.112.112"),
    ];

    [GeneratedRegex(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]([a-z0-9-]{0,61}[a-z0-9])?$")] private static partial Regex HostName();

    /// <summary>Turns a short name, a known address or a server name into the server name that Android wants, or "off".</summary>
    public static string Parse(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t.StartsWith("tls://", StringComparison.Ordinal)) t = t[6..].TrimEnd('/');
        if (t is Off or "automatic" or "auto") return Off;
        if (Known.FirstOrDefault(k => k.Name == t || k.Addresses.Contains(t)) is { } known) return known.Host;
        if (IPAddress.TryParse(t, out _))
            throw new HalkaException("Android takes the name of a DNS server, not its number. Give a name such as dns.adguard-dns.com.");
        return HostName().IsMatch(t) ? t : throw new HalkaException("Give the name of a DNS server such as dns.adguard-dns.com, without https:// and without a path.");
    }

    public static string TitleOf(string? dns) => dns is null or Off ? "Automatic" : Known.FirstOrDefault(k => k.Host == dns) is { } k ? $"{k.Title}, {k.Host}" : dns;

    /// <summary>Changes the DNS of this phone. When it is on, the new server is tried first, and one that does not answer is not kept.</summary>
    /// <returns>True when it works already, false when it waits for the next start.</returns>
    public async Task<bool> SetAsync(string text, CancellationToken ct = default)
    {
        var dns = Parse(text);
        if (dns != Off && !Works(HalkaConfig.Load(host.Paths).Image)) throw new HalkaException("This needs Android 9 or newer.");
        using var turn = await WaitForTurnAsync(ct);
        if (host.Current() is null) { Save(dns); return false; }
        var old = await BeforeTrialAsync(ct);
        // Should Halka itself be ended in the middle, the next change or start finds this and puts it right.
        AtomicFile.Write(host.Paths.DnsTrialFile, $"{dns}\n{old}");
        try
        {
            await AskAsync(DeviceCommands.Dns(dns), ct);
            // Twice, because on a slow computer the first answer may still come from the server before.
            if (dns != Off && !(await AnswersAsync(6, ct) && await AnswersAsync(2, ct)))
                throw new HalkaException($"{dns} did not answer, so the DNS was not changed. Check the name and the phone's internet.");
        }
        catch
        {
            // Also after Ctrl+C: a phone with a dead server would find nothing on the internet any more.
            // When the phone itself is gone, its next start puts this right.
            try { await AskAsync(BackTo(old), CancellationToken.None); File.Delete(host.Paths.DnsTrialFile); }
            catch (HalkaException) { }
            throw;
        }
        Save(dns);
        File.Delete(host.Paths.DnsTrialFile);
        return true;
    }

    /// <summary>What Android has now or, if a trial never came to its end and its server is still set, what it had before that.</summary>
    async Task<string> BeforeTrialAsync(CancellationToken ct)
    {
        var now = await AskAsync(Now, ct);
        return File.Exists(host.Paths.DnsTrialFile) && File.ReadAllText(host.Paths.DnsTrialFile).Split('\n', 2) is [var tried, var before]
            && tried != Off && Earlier(now) == tried ? before : now;
    }

    /// <summary>Asks in short questions first: adb may lose a command on its way, and would then wait for its end for ever.</summary>
    async Task<string> AskAsync(string line, CancellationToken ct)
    {
        foreach (var seconds in (int[])[8, 20])
            try { return await host.ShellAsync(line, ct, TimeSpan.FromSeconds(seconds)); }
            catch (HalkaException) when (host.Current() is not null) { }
        return await host.ShellAsync(line, ct, TimeSpan.FromSeconds(40));
    }

    /// <summary>What the phone uses: asked from Android when it is on, because it can be changed there too.</summary>
    public async Task<string> GetAsync(CancellationToken ct = default) =>
        host.Current() is not null && await host.IsUpAsync(ct) ? Earlier(await AskAsync(Now, ct)) : HalkaConfig.Load(host.Paths).Dns ?? Off;

    /// <summary>After a start: what was chosen while the phone was off. A phone that was never given a DNS keeps what is set inside Android.</summary>
    /// <returns>True when a server was set, so that <see cref="TestAsync"/> has something to test.</returns>
    public async Task<bool> ApplyAsync(CancellationToken ct = default)
    {
        // Most phones have nothing to do here, and must not wait for anybody.
        if (HalkaConfig.Load(host.Paths).Dns is null && !File.Exists(host.Paths.DnsTrialFile)) return false;
        using var turn = await WaitForTurnAsync(ct);
        var c = HalkaConfig.Load(host.Paths);
        if (!Works(c.Image)) return false;
        if (c.Dns is { } dns) await AskAsync(DeviceCommands.Dns(dns), ct);
        else if (File.Exists(host.Paths.DnsTrialFile)) await AskAsync(BackTo(await BeforeTrialAsync(ct)), ct);
        File.Delete(host.Paths.DnsTrialFile);
        return c.Dns is not null && Parse(c.Dns) != Off;
    }

    /// <summary>Says so when the server does not answer. It stays set, because the computer may only be offline for the moment.</summary>
    public async Task TestAsync(CancellationToken ct = default)
    {
        if (!await AnswersAsync(4, ct))
            throw new HalkaException($"The DNS server {HalkaConfig.Load(host.Paths).Dns} does not answer, so web addresses are not found. Check the internet, or choose another DNS in SIM and network.");
    }

    // Read again each time: another setting may have changed while a server was tried.
    void Save(string dns) => (HalkaConfig.Load(host.Paths) with { Dns = dns }).Save(host.Paths);

    /// <summary>The window, the terminal and a start must not change it at the same moment.</summary>
    async Task<FileStream> WaitForTurnAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(host.Paths.RunDir);
        for (var i = 0; ; i++)
            try { return new FileStream(Path.Combine(host.Paths.RunDir, host.Paths.Device + ".dns.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (i < 600) { await Task.Delay(100, ct); }
            catch (IOException) { throw new HalkaException("The DNS of this phone is being changed already. Try again in a moment."); }
    }

    /// <summary>Private DNS came with Android 9, which is API 28.</summary>
    public static bool Works(string? image) =>
        image is null || !AndroidImage.IsValid(image) || !int.TryParse(AndroidImage.ApiOf(image).Split('.', '-')[0], out var api) || api >= 28;

    internal TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(1);

    const string Now = "settings get global private_dns_mode; settings get global private_dns_specifier";

    /// <summary>The server in the two lines that Android printed, or "off".</summary>
    public static string Earlier(string printed)
    {
        var lines = printed.Split('\n', StringSplitOptions.TrimEntries);
        return lines is ["hostname", var name, ..] && HostName().IsMatch(name.ToLowerInvariant()) ? name.ToLowerInvariant() : Off;
    }

    /// <summary>The command that brings it all back, also when somebody turned Private DNS off inside Android.</summary>
    public static string BackTo(string printed) =>
        printed.Split('\n', StringSplitOptions.TrimEntries)[0] == "off" ? "settings put global private_dns_mode off" : DeviceCommands.Dns(Earlier(printed));

    async Task<bool> AnswersAsync(int tries, CancellationToken ct)
    {
        for (var i = 0; i < tries; i++)
        {
            await Task.Delay(Pause, ct);
            // Without a phone nothing can be said about the server.
            if (host.Current() is null) throw new HalkaException("The phone was turned off meanwhile, so the DNS server could not be tried.");
            // Android tests a private DNS with names of this kind itself. Each is new, so an answer kept from before does not count.
            var name = Guid.NewGuid().ToString("N")[..12] + "-dnsotls-ds.metric.gstatic.com";
            try { if ((await host.ShellAsync($"timeout 5 ping -c 1 -W 1 {name} 2>/dev/null; true", ct, TimeSpan.FromSeconds(8))).Contains("PING")) return true; }
            catch (HalkaException) { }
        }
        return false;
    }
}
