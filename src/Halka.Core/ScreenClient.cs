using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using Grpc.Core;
using Grpc.Net.Client;
using Halka.Core.Grpc;
using Environment = System.Environment;

namespace Halka.Core;

public sealed record Frame(int Width, int Height, byte[] Rgba);

/// <summary>Live screen and input over the emulator's local gRPC endpoint.</summary>
public sealed class ScreenClient : IDisposable
{
    readonly GrpcChannel _channel;
    readonly EmulatorController.EmulatorControllerClient _client;
    readonly Metadata _auth = [];

    public ScreenClient(int port, string? token)
    {
        _channel = GrpcChannel.ForAddress($"http://127.0.0.1:{port}", new GrpcChannelOptions { MaxReceiveMessageSize = 64 << 20 });
        _client = new(_channel);
        if (!string.IsNullOrEmpty(token)) _auth.Add("authorization", "Bearer " + token);
    }

    /// <summary>Folders where the engine drops a pid_*.ini file describing each running device.</summary>
    static IEnumerable<string> DiscoveryDirs()
    {
        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "avd", "running");
        else
        {
            if (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } x) yield return Path.Combine(x, "avd", "running");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(home, ".android", "avd", "running");
            yield return Path.Combine(home, "Library", "Caches", "TemporaryItems", "avd", "running");
        }
    }

    public static Dictionary<string, string> ParseIni(string text) => text
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(l => l.Split('=', 2)).Where(a => a.Length == 2)
        .GroupBy(a => a[0]).ToDictionary(g => g.Key, g => g.Last()[1]);

    /// <summary>The token from the discovery file, else the console token the engine is told to reuse.</summary>
    public static string? FindToken(int grpcPort)
    {
        foreach (var dir in DiscoveryDirs().Where(Directory.Exists))
            foreach (var f in new DirectoryInfo(dir).GetFiles("pid_*.ini").OrderByDescending(f => f.LastWriteTimeUtc))
                try
                {
                    var ini = ParseIni(File.ReadAllText(f.FullName));
                    if (ini.GetValueOrDefault("grpc.port") == grpcPort.ToString()) return ini.GetValueOrDefault("grpc.token");
                }
                catch (IOException) { }
        return File.Exists(ConsoleClient.TokenFile) ? File.ReadAllText(ConsoleClient.TokenFile).Trim() : null;
    }

    /// <summary>Streams frames through shared memory, so pixels are never copied over the network stack.</summary>
    public async IAsyncEnumerable<Frame> FramesAsync(int width, int height, [EnumeratorCancellation] CancellationToken ct)
    {
        var size = (long)width * height * 4;
        var file = Path.Combine(Path.GetTempPath(), $"halka-{Environment.ProcessId}-{Guid.NewGuid():N}.frame");
        try
        {
            using var map = MemoryMappedFile.CreateFromFile(
                new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete),
                null, size, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            using var view = map.CreateViewAccessor(0, size, MemoryMappedFileAccess.Read);
            var format = new ImageFormat
            {
                Format = ImageFormat.Types.ImgFormat.Rgba8888, Width = (uint)width, Height = (uint)height,
                Transport = new ImageTransport { Channel = ImageTransport.Types.TransportChannel.Mmap, Handle = new Uri(file).AbsoluteUri },
            };
            using var call = _client.streamScreenshot(format, _auth, cancellationToken: ct);
            await foreach (var img in call.ResponseStream.ReadAllAsync(ct))
            {
                int w = (int)img.Format.Width, h = (int)img.Format.Height;
                var bytes = (long)w * h * 4;
                // An empty frame is what the engine sends while the display is off.
                if (bytes == 0 || bytes > size) continue;
                var rgba = new byte[bytes];
                if (img.Image_.Length >= bytes) img.Image_.Span[..(int)bytes].CopyTo(rgba);
                else view.ReadArray(0, rgba, 0, rgba.Length);
                yield return new Frame(w, h, rgba);
            }
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    public async Task TouchAsync(int x, int y, bool down, CancellationToken ct = default) =>
        await _client.sendTouchAsync(new TouchEvent { Touches = { new Touch { X = x, Y = y, Pressure = down ? 1024 : 0 } } },
            _auth, DateTime.UtcNow.AddSeconds(3), ct);

    /// <param name="key">A DOM-style key name such as "GoBack", "GoHome", "AppSwitch" or "Enter".</param>
    public async Task KeyAsync(string key, CancellationToken ct = default) =>
        await _client.sendKeyAsync(new KeyboardEvent { EventType = KeyboardEvent.Types.KeyEventType.Keypress, Key = key },
            _auth, DateTime.UtcNow.AddSeconds(3), ct);

    public async Task TextAsync(string text, CancellationToken ct = default) =>
        await _client.sendKeyAsync(new KeyboardEvent { Text = text }, _auth, DateTime.UtcNow.AddSeconds(3), ct);

    public void Dispose() => _channel.Dispose();
}
