// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Net.Sockets;
using System.Text;

namespace Halka.Core;

/// <summary>Speaks the emulator's local control console (telnet-style, localhost only).</summary>
public sealed class ConsoleClient : IDisposable
{
    readonly TcpClient _tcp;
    readonly StreamReader _reader;
    readonly Stream _stream;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    ConsoleClient(TcpClient tcp)
    {
        _tcp = tcp;
        _stream = tcp.GetStream();
        _reader = new StreamReader(_stream, new UTF8Encoding(false));
    }

    public static string TokenFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".emulator_console_auth_token");

    public static async Task<ConsoleClient> ConnectAsync(int port, string? token = null, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync("127.0.0.1", port, cts.Token);
            var c = new ConsoleClient(tcp);
            var banner = await c.ReadReplyAsync(cts.Token);
            if (banner.Contains("Authentication required", StringComparison.OrdinalIgnoreCase))
            {
                token ??= File.Exists(TokenFile) ? (await File.ReadAllTextAsync(TokenFile, cts.Token)).Trim() : "";
                await c.SendAsync("auth " + token, ct);
            }
            return c;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException)
        {
            tcp.Dispose();
            ct.ThrowIfCancellationRequested();
            throw new HalkaException("The emulator is not answering. Is it running? Try: halka status");
        }
        catch { tcp.Dispose(); throw; }
    }

    public async Task<string> SendAsync(string command, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        if (command.AsSpan().IndexOfAny('\r', '\n') >= 0) throw new HalkaException("Line breaks are not allowed here.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? Timeout);
        try
        {
            await _stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\r\n"), cts.Token);
            return await ReadReplyAsync(cts.Token);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new HalkaException("The emulator stopped answering.");
        }
    }

    async Task<string> ReadReplyAsync(CancellationToken ct)
    {
        var sb = new StringBuilder();
        while (await _reader.ReadLineAsync(ct) is { } line)
        {
            if (line == "OK" || line.StartsWith("OK:", StringComparison.Ordinal)) return sb.ToString().TrimEnd();
            if (line.StartsWith("KO", StringComparison.Ordinal))
                throw new HalkaException("Emulator refused: " + line[2..].TrimStart(':', ' '));
            sb.Append(line).Append('\n');
        }
        throw new IOException("closed");
    }

    public void Dispose() { _reader.Dispose(); _tcp.Dispose(); }
}
