// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace Halka.Core;

/// <summary>Where the internet sees a device that uses a proxy.</summary>
public sealed record ProxyExit(string Ip, string Place, string TimeZone);

/// <summary>Puts a device behind its proxy, and makes its clock and Chrome's WebRTC agree with it.</summary>
public sealed class ProxyControl(EmulatorHost host)
{
    // Asked through the proxy, so they only ever see the proxy's own address.
    static readonly string[] Lookups = ["https://ipwho.is/", "https://ipapi.co/json/", "https://ipinfo.io/json"];

    string PortFile => Path.Combine(host.Paths.RunDir, host.Paths.Device + ".relay");

    /// <summary>Saves the proxy, and puts it to work at once if the device is on. Null turns it off.</summary>
    public async Task<ProxyExit?> SetAsync(string? proxy, bool timeZone, bool webRtc, CancellationToken ct = default)
    {
        if (proxy is not null) ProxySpec.Parse(proxy);
        HalkaConfig.Change(host.Paths, c =>
        {
            // Android keeps the proxy through a stop, so one that is removed while the phone is off has to go at the next start.
            if (proxy is null && c.Proxy is not null && Directory.Exists(host.Paths.AvdDir)) File.WriteAllText(host.Paths.ProxyRemovedFile, "");
            return c with { Proxy = proxy, ProxyTimeZone = timeZone, ProxyWebRtc = webRtc };
        });
        if (host.Current() is null) return null;
        if (proxy is not null) return await ApplyAsync(ct);
        await ClearAsync(ct);
        return null;
    }

    async Task ClearAsync(CancellationToken ct)
    {
        await host.ShellAsync(DeviceCommands.Proxy("off"), ct);
        await host.ShellAsync(DeviceCommands.WebRtc(false), ct);
        await host.ShellAsync(DeviceCommands.TimeZone(LocalZone()), ct);
        File.Delete(host.Paths.ProxyRemovedFile);
    }

    /// <summary>A snapshot may bring back a proxy that was removed since. Its port on this PC is dead, so nothing would reach the internet.</summary>
    public async Task DropOldAsync(CancellationToken ct = default)
    {
        if (HalkaConfig.Load(host.Paths).Proxy is not null) return;
        var set = await host.ShellAsync("settings get global http_proxy", ct);
        if (!set.StartsWith("10.0.2.2:", StringComparison.Ordinal) || !int.TryParse(set[9..], out var port)) return;
        // A program of the user's own that listens there is left alone.
        if (await FindRelayAsync(ct) == port || IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().All(l => l.Port != port)) await ClearAsync(ct);
    }

    public async Task<ProxyExit?> ApplyAsync(CancellationToken ct = default)
    {
        var c = HalkaConfig.Load(host.Paths);
        if (c.Proxy is null)
        {
            if (File.Exists(host.Paths.ProxyRemovedFile)) await ClearAsync(ct);
            return null;
        }
        var port = await EnsureRelayAsync(ct);
        // First of all, so that nothing is sent from the PC's own address if a later step fails.
        await host.ShellAsync(DeviceCommands.Proxy($"10.0.2.2:{port}"), ct);
        await host.ShellAsync(DeviceCommands.WebRtc(c.ProxyWebRtc), ct);
        if (await WasRemovedAsync(ct)) return null;
        var exit = await LookUpAsync(port, ct);
        if (c.ProxyTimeZone) await host.ShellAsync(DeviceCommands.TimeZone(exit.TimeZone), ct);
        return await WasRemovedAsync(ct) ? null : exit;
    }

    /// <summary>Removed in the window or the terminal while it was being set up here: Android would keep it, and find nothing on the internet.</summary>
    async Task<bool> WasRemovedAsync(CancellationToken ct)
    {
        if (HalkaConfig.Load(host.Paths).Proxy is not null) return false;
        await ClearAsync(ct);
        return true;
    }

    /// <summary>Starts the proxy's process again if it is gone, and points Android to it. Costs next to nothing while all is well.</summary>
    public async Task KeepAsync(CancellationToken ct)
    {
        if (HalkaConfig.Load(host.Paths).Proxy is null || !File.Exists(PortFile) || await FindRelayAsync(ct) is not null) return;
        var port = await EnsureRelayAsync(ct);
        await host.ShellAsync(DeviceCommands.Proxy($"10.0.2.2:{port}"), ct);
        await WasRemovedAsync(ct);
    }

    public static string LocalZone()
    {
        var id = TimeZoneInfo.Local.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) ? iana : id.Contains('/') ? id : "Etc/UTC";
    }

    static async Task<ProxyExit> LookUpAsync(int port, CancellationToken ct)
    {
        using var http = new HttpClient(new HttpClientHandler { Proxy = new WebProxy("127.0.0.1", port) }) { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("curl/8");
        var problem = "";
        foreach (var url in Environment.GetEnvironmentVariable("HALKA_IP_LOOKUP") is { Length: > 0 } own ? [own] : Lookups)
            try
            {
                using var res = await http.GetAsync(url, ct);
                if (res.StatusCode == HttpStatusCode.ProxyAuthenticationRequired) throw new HalkaException("The proxy refused the user name or password.");
                var text = await res.Content.ReadAsStringAsync(ct);
                if (res.IsSuccessStatusCode && Read(text) is { } exit) return exit;
                problem = text.Length is > 0 and < 200 && !text.Contains('<') ? text : $"code {(int)res.StatusCode}";
            }
            catch (HttpRequestException e)
            {
                problem = e.Message;
                // The relay has told why the tunnel failed; asking other sites would only repeat it.
                if (await WhyAsync(port, ct) is { } why) throw new HalkaException(why);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { problem = "no answer in time"; }
        throw new HalkaException($"The proxy is set, but its place could not be found out ({problem}).");
    }

    /// <summary>Asks the relay to open a tunnel by hand, because HttpClient hides the text of a refusal.</summary>
    static async Task<string?> WhyAsync(int port, CancellationToken ct)
    {
        try
        {
            using var c = new TcpClient();
            await c.ConnectAsync("127.0.0.1", port, ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(35));
            var s = c.GetStream();
            await s.WriteAsync("CONNECT ipwho.is:443 HTTP/1.1\r\n\r\n"u8.ToArray(), limit.Token);
            var buffer = new byte[2048];
            var n = await s.ReadAtLeastAsync(buffer, buffer.Length, false, limit.Token);
            var answer = System.Text.Encoding.UTF8.GetString(buffer, 0, n);
            return answer.StartsWith("HTTP/1.1 502", StringComparison.Ordinal) ? answer[(answer.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..] : null;
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); return null; }
    }

    public static ProxyExit? Read(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            string? Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var zone = r.TryGetProperty("timezone", out var z) && z.ValueKind == JsonValueKind.Object ? Text(z, "id") : Text(r, "timezone");
            // The answer comes from outside and ends up in Android's shell, so only a real zone name is taken.
            if (zone is null || !DeviceCommands.IsZone(zone) || Text(r, "ip") is not { } ip || !IPAddress.TryParse(ip, out _)) return null;
            var place = string.Join(", ", new[] { Text(r, "city"), Text(r, "country_name") ?? Text(r, "country") }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return new(ip, place, zone);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    // ---- the relay's own process ----
    async Task<int> EnsureRelayAsync(CancellationToken ct)
    {
        if (await FindRelayAsync(ct) is { } running) return running;
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "halka.exe" : "halka");
        if (!File.Exists(exe)) throw new HalkaException($"A part of Halka is missing: {exe}. Install it again.");
        File.Delete(PortFile);
        using var p = Detached.Start(exe, ["-d", host.Paths.Device, "proxy-relay"], new Dictionary<string, string> { ["HALKA_HOME"] = host.Paths.Home }, null);
        for (var i = 0; i < 100; i++)
        {
            await Task.Delay(100, ct);
            if (await FindRelayAsync(ct) is { } port) return port;
        }
        throw new HalkaException("The proxy connection could not be started.");
    }

    async Task<int?> FindRelayAsync(CancellationToken ct)
    {
        if (!File.Exists(PortFile)) return null;
        try
        {
            if (!int.TryParse(await File.ReadAllTextAsync(PortFile, ct), out var port)) return null;
            using var http = new HttpClient(new HttpClientHandler { Proxy = new WebProxy("127.0.0.1", port) }) { Timeout = TimeSpan.FromSeconds(3) };
            return await http.GetStringAsync($"http://{ProxyRelay.Name}/", ct) == host.Paths.Device ? port : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); return null; }
    }

    /// <summary>Runs until the device has been off for a minute.</summary>
    public async Task ServeAsync(CancellationToken ct)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Only this PC can reach it.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        ProxySpec? Now() { try { return HalkaConfig.Load(host.Paths).Proxy is { } p ? ProxySpec.Parse(p) : null; } catch (Exception e) when (e is HalkaException or IOException) { return null; } }
        var run = new ProxyRelay(host.Paths.Device, Now).RunAsync(listener, end.Token);
        AtomicFile.Write(PortFile, ((IPEndPoint)listener.LocalEndpoint).Port.ToString());
        for (var idle = 0; idle < 12; idle = host.Current() is null ? idle + 1 : 0) await Task.Delay(5000, ct);
        File.Delete(PortFile);
        await end.CancelAsync();
        await run;
    }
}
