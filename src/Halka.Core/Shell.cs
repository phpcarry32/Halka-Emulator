// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Diagnostics;
using System.Text;

namespace Halka.Core;

public sealed record ShellResult(int Code, byte[] Bytes, string Error)
{
    public string Text => Encoding.UTF8.GetString(Bytes).Trim();
}

public static class Shell
{
    public static async Task<ShellResult> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout,
        IReadOnlyDictionary<string, string>? env = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null) foreach (var (k, v) in env) psi.Environment[k] = v;
        var p = Process.Start(psi) ?? throw new HalkaException($"Could not start {exe}");
        var output = new MemoryStream();
        var error = new StringBuilder();
        var reads = Task.WhenAll(Drain(p.StandardOutput.BaseStream, output), Drain(p.StandardError.BaseStream, error));
        var exit = p.WaitForExitAsync(CancellationToken.None);
        try
        {
            // Reading a pipe cannot be cancelled on Windows, and a helper that adb leaves behind may hold it open for ever.
            // So the clock decides here, never the pipe.
            var limit = Task.Delay(timeout, ct);
            if (await Task.WhenAny(exit, limit) == limit)
            {
                try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                ct.ThrowIfCancellationRequested();
                throw new HalkaException($"{(Path.GetFileNameWithoutExtension(exe) is "adb" ? "Android" : Path.GetFileNameWithoutExtension(exe))} did not answer within {timeout.TotalSeconds:0} seconds.");
            }
            await Task.WhenAny(reads, Task.Delay(TimeSpan.FromSeconds(3), ct));
            lock (output) lock (error) return new(p.ExitCode, output.ToArray(), error.ToString().Trim());
        }
        finally { _ = Task.WhenAll(reads, exit).ContinueWith(_ => p.Dispose(), TaskScheduler.Default); }
    }

    static Task Drain(Stream from, object to) => Task.Run(async () =>
    {
        var buffer = new byte[81920];
        var text = Encoding.UTF8.GetDecoder();
        try
        {
            while (await from.ReadAsync(buffer) is > 0 and var n)
                lock (to)
                {
                    if (to is MemoryStream m) { m.Write(buffer, 0, n); continue; }
                    var chars = new char[Encoding.UTF8.GetMaxCharCount(n)];
                    ((StringBuilder)to).Append(chars, 0, text.GetChars(buffer, 0, n, chars, 0));
                }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    });
}
