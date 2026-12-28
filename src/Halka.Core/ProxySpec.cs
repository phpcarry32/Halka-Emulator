// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

namespace Halka.Core;

/// <summary>A proxy as people and sellers write it: host:port, host:port:user:password, or scheme://user:password@host:port.</summary>
public sealed record ProxySpec(bool Socks, string Host, int Port, string? User, string? Password)
{
    public const string Forms = "Write the proxy as host:port, host:port:user:password, http://user:password@host:port or socks5://user:password@host:port.";

    /// <summary>For showing on screen: never holds the password.</summary>
    public string Shown => $"{(Socks ? "socks5" : "http")}://{(User is null ? "" : User + ":***@")}{Host}:{Port}";

    public static ProxySpec Parse(string text)
    {
        var s = text.Trim();
        if (s.StartsWith(SecretText.Mark, StringComparison.Ordinal)) throw new HalkaException("The saved proxy belongs to another Windows account or PC. Set the proxy again.");
        var socks = false;
        var at = s.IndexOf("://", StringComparison.Ordinal);
        if (at >= 0)
        {
            socks = s[..at].ToLowerInvariant() switch
            {
                "http" => false,
                "socks5" or "socks5h" => true,
                _ => throw new HalkaException("Only http and socks5 proxies are supported. " + Forms),
            };
            s = s[(at + 3)..].TrimEnd('/');
        }
        string? user = null, password = null;
        // The password may itself contain "@", so the last one counts.
        if (s.LastIndexOf('@') is > 0 and var a)
        {
            var login = s[..a].Split(':', 2);
            (user, password, s) = (Uri.UnescapeDataString(login[0]), login.Length > 1 ? Uri.UnescapeDataString(login[1]) : "", s[(a + 1)..]);
        }
        var parts = s.Split(':', user is null ? 4 : 2);
        if (parts.Length == 4) (user, password) = (parts[2], parts[3]);
        if (parts.Length is not (2 or 4) || Uri.CheckHostName(parts[0]) is UriHostNameType.Unknown or UriHostNameType.Basic
            || !int.TryParse(parts[1], out var port) || port is < 1 or > 65535 || $"{user}{password}".Any(char.IsControl))
            throw new HalkaException(Forms);
        return new(socks, parts[0], port, user, password);
    }
}
