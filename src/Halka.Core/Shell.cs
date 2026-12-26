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
        using var p = Process.Start(psi) ?? throw new HalkaException($"Could not start {exe}");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var ms = new MemoryStream();
            var err = p.StandardError.ReadToEndAsync(cts.Token);
            await p.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token);
            await p.WaitForExitAsync(cts.Token);
            return new(p.ExitCode, ms.ToArray(), (await err).Trim());
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            throw new HalkaException($"{Path.GetFileNameWithoutExtension(exe)} did not answer within {timeout.TotalSeconds:0} seconds.");
        }
    }
}
