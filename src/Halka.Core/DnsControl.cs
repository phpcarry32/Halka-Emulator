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
        var before = HalkaConfig.Load(host.Paths);
        if (dns != Off && !Works(before.Image)) throw new HalkaException("This needs Android 9 or newer.");
        var on = host.Current() is not null;
        if (on)
        {
            var old = await host.ShellAsync("settings get global private_dns_mode; settings get global private_dns_specifier", ct);
            await host.ShellAsync(DeviceCommands.Dns(dns), ct);
            if (dns != Off && !await AnswersAsync(ct))
            {
                await host.ShellAsync(DeviceCommands.Dns(Earlier(old)), ct);
                throw new HalkaException($"{dns} did not answer, so the DNS was not changed. Check the name and the phone's internet.");
            }
        }
        // Read again: another setting may have changed while the server was tried.
        (HalkaConfig.Load(host.Paths) with { Dns = dns }).Save(host.Paths);
        return on;
    }

    /// <summary>After a start: what was chosen while the phone was off. A phone that was never given a DNS keeps what is set inside Android.</summary>
    public async Task ApplyAsync(CancellationToken ct = default)
    {
        var c = HalkaConfig.Load(host.Paths);
        if (c.Dns is { } dns && Works(c.Image)) await host.ShellAsync(DeviceCommands.Dns(Parse(dns)), ct);
    }

    /// <summary>Private DNS came with Android 9, which is API 28.</summary>
    public static bool Works(string? image) =>
        image is null || !AndroidImage.IsValid(image) || !int.TryParse(AndroidImage.ApiOf(image).Split('.', '-')[0], out var api) || api >= 28;

    /// <summary>The setting as it was, from the two lines that Android printed.</summary>
    public static string Earlier(string printed)
    {
        var lines = printed.Split('\n', StringSplitOptions.TrimEntries);
        return lines is ["hostname", var name, ..] && HostName().IsMatch(name) ? name : Off;
    }

    async Task<bool> AnswersAsync(CancellationToken ct)
    {
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(1000, ct);
            // Android tests a private DNS with names of this kind itself. Each is new, so an answer kept from before does not count.
            var name = Guid.NewGuid().ToString("N")[..12] + "-dnsotls-ds.metric.gstatic.com";
            try { if ((await host.ShellAsync($"timeout 6 ping -c 1 -W 1 {name} 2>/dev/null; true", ct)).Contains("PING")) return true; }
            catch (HalkaException) { }
        }
        return false;
    }
}
