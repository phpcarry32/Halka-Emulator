// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Halka.Core;

/// <summary>
/// Stands between Android and the person's proxy. Android itself understands neither passwords nor SOCKS, so it talks to
/// this relay on the PC, and the relay talks to the proxy. Site names travel to the proxy too; nothing is looked up here.
/// When the proxy fails the connection fails: it never falls back to the PC's own address.
/// </summary>
public sealed class ProxyRelay(string device, Func<ProxySpec?> proxy)
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public async Task RunAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => ServeAsync(client, ct), CancellationToken.None);
        }
    }

    async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        client.NoDelay = true;
        var near = client.GetStream();
        try
        {
            using var hurry = CancellationTokenSource.CreateLinkedTokenSource(ct);
            hurry.CancelAfter(Patience);
            var (head, rest) = await ReadHeadAsync(near, hurry.Token);
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length != 3) return;
            if (first[1] == $"http://{Name}/") { await SayAsync(near, "200 OK", device, ct); return; }

            TcpClient? far = null;
            try
            {
                if (proxy() is not { } p) throw new HalkaException("The proxy was turned off.");
                byte[] opening;
                if (first[0] == "CONNECT")
                {
                    far = await TunnelAsync(p, first[1], hurry.Token);
                    await near.WriteAsync("HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(), ct);
                    opening = rest;
                }
                else
                {
                    if (!Uri.TryCreate(first[1], UriKind.Absolute, out var url) || url.Scheme != "http") { await SayAsync(near, "400 Bad Request", "", ct); return; }
                    // One request for each connection keeps the login and the target right.
                    var headers = lines.Skip(1).Where(l => l.Length > 0 && !l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)).Append("Connection: close");
                    if (p.Socks) { far = await TunnelAsync(p, $"{url.Host}:{url.Port}", hurry.Token); first[1] = url.PathAndQuery; }
                    else { far = await DialAsync(p, hurry.Token); if (Login(p) is { } l) headers = headers.Append(l); }
                    opening = [.. Encoding.Latin1.GetBytes($"{string.Join(' ', first)}\r\n{string.Join("\r\n", headers)}\r\n\r\n"), .. rest];
                }
                var stream = far.GetStream();
                if (opening.Length > 0) await stream.WriteAsync(opening, ct);
                await Task.WhenAll(PumpAsync(near, stream, far, ct), PumpAsync(stream, near, client, ct));
            }
            catch (HalkaException e) { await SayAsync(near, "502 Bad Gateway", e.Message, ct); }
            finally { far?.Dispose(); }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or HalkaException) { }
    }

    /// <summary>The address under which a relay tells which device it serves.</summary>
    public const string Name = "halka.relay";

    static async Task PumpAsync(NetworkStream from, NetworkStream to, TcpClient target, CancellationToken ct)
    {
        try { await from.CopyToAsync(to, ct); target.Client.Shutdown(SocketShutdown.Send); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { target.Close(); }
    }

    static async Task SayAsync(NetworkStream to, string status, string text, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(text);
        await to.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), .. body], ct);
    }

    static async Task<(string Head, byte[] More)> ReadHeadAsync(NetworkStream from, CancellationToken ct)
    {
        var all = new byte[65536];
        var n = 0;
        while (n < all.Length)
        {
            var got = await from.ReadAsync(all.AsMemory(n), ct);
            if (got == 0) throw new IOException("closed");
            n += got;
            if (all.AsSpan(0, n).IndexOf("\r\n\r\n"u8) is >= 0 and var end) return (Encoding.Latin1.GetString(all, 0, end), all[(end + 4)..n]);
        }
        throw new IOException("too long");
    }

    static string? Login(ProxySpec p) => p.User is null ? null
        : "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{p.User}:{p.Password}"));

    static async Task<TcpClient> DialAsync(ProxySpec p, CancellationToken ct)
    {
        var c = new TcpClient { NoDelay = true };
        // Inside Android 10.0.2.2 means this PC, and people write it that way for a proxy that runs here.
        try { await c.ConnectAsync(p.Host == "10.0.2.2" ? "127.0.0.1" : p.Host, p.Port, ct); return c; }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            c.Dispose();
            throw new HalkaException($"The proxy {p.Host}:{p.Port} cannot be reached.");
        }
    }

    static async Task<TcpClient> TunnelAsync(ProxySpec p, string target, CancellationToken ct)
    {
        var c = await DialAsync(p, ct);
        try
        {
            var s = c.GetStream();
            if (p.Socks) await SocksAsync(s, p, target, ct);
            else
            {
                await s.WriteAsync(Encoding.Latin1.GetBytes($"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n{(Login(p) is { } l ? l + "\r\n" : "")}\r\n"), ct);
                var (head, _) = await ReadHeadAsync(s, ct);
                var status = head.Split("\r\n")[0].Split(' ', 3);
                if (status.Length < 2 || status[1] != "200")
                    throw new HalkaException(status.ElementAtOrDefault(1) == "407" ? "The proxy refused the user name or password." : $"The proxy answered: {string.Join(' ', status.Skip(1))}");
            }
            return c;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { c.Dispose(); throw new HalkaException("The proxy closed the connection or did not answer. Is it the right type (http or socks5)?"); }
        catch { c.Dispose(); throw; }
    }

    static async Task SocksAsync(NetworkStream s, ProxySpec p, string target, CancellationToken ct)
    {
        async Task<byte[]> Take(int n) { var b = new byte[n]; await s.ReadExactlyAsync(b, ct); return b; }

        await s.WriteAsync((byte[])(p.User is null ? [5, 1, 0] : [5, 2, 0, 2]), ct);
        var hello = await Take(2);
        if (hello[0] != 5) throw new HalkaException("This is not a socks5 proxy. Try http:// instead.");
        if (hello[1] == 2 && p.User is not null)
        {
            byte[] u = Encoding.UTF8.GetBytes(p.User), w = Encoding.UTF8.GetBytes(p.Password ?? "");
            if (u.Length > 255 || w.Length > 255) throw new HalkaException("The user name or password is too long for socks5.");
            await s.WriteAsync((byte[])[1, (byte)u.Length, .. u, (byte)w.Length, .. w], ct);
            if ((await Take(2))[1] != 0) throw new HalkaException("The proxy refused the user name or password.");
        }
        else if (hello[1] != 0) throw new HalkaException("The proxy wants a user name and password.");

        var colon = target.LastIndexOf(':');
        var host = target[..colon].Trim('[', ']');
        var port = int.Parse(target[(colon + 1)..]);
        byte[] address = IPAddress.TryParse(host, out var ip) ? [(byte)(ip.AddressFamily == AddressFamily.InterNetwork ? 1 : 4), .. ip.GetAddressBytes()]
            : [3, (byte)host.Length, .. Encoding.ASCII.GetBytes(host)];
        await s.WriteAsync((byte[])[5, 1, 0, .. address, (byte)(port >> 8), (byte)port], ct);
        var reply = await Take(4);
        if (reply[1] != 0) throw new HalkaException($"The proxy could not open {host} (socks5 code {reply[1]}).");
        await Take((reply[3] switch { 1 => 4, 4 => 16, _ => (await Take(1))[0] }) + 2);
    }
}
