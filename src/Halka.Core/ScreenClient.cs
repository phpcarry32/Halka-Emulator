// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Grpc.Core;
using Grpc.Net.Client;
using Halka.Core.Grpc;
using Environment = System.Environment;

namespace Halka.Core;

public sealed record Frame(int Width, int Height, ReadOnlyMemory<byte> Rgba);

/// <summary>Live screen and input over the emulator's local gRPC endpoint.</summary>
public sealed class ScreenClient : IDisposable
{
    readonly GrpcChannel _channel;
    readonly EmulatorController.EmulatorControllerClient _client;
    readonly Metadata _auth = [];

    public ScreenClient(int port, string? token)
    {
        _channel = GrpcChannel.ForAddress($"http://127.0.0.1:{port}", new GrpcChannelOptions
        {
            MaxReceiveMessageSize = 64 << 20,
            // A picture is megabytes; the usual window of 64 KB makes the engine stop and wait many times for each one.
            HttpHandler = new SocketsHttpHandler { InitialHttp2StreamWindowSize = 8 << 20, EnableMultipleHttp2Connections = true },
        });
        _client = new(_channel);
        if (!string.IsNullOrEmpty(token)) _auth.Add("authorization", "Bearer " + token);
    }

    /// <summary>For tests: behaves as on a PC where the engine never reports a new picture after the first.</summary>
    public bool Deaf { get; init; }

    readonly SemaphoreSlim _poke = new(0, 1);
    long _lastInput = -100_000;

    /// <summary>Something was touched or typed, so the picture is about to change.</summary>
    void Poke()
    {
        Volatile.Write(ref _lastInput, Environment.TickCount64);
        try { _poke.Release(); } catch (Exception e) when (e is SemaphoreFullException or ObjectDisposedException) { }
    }

    /// <summary>
    /// The live screen. The engine is supposed to report every new picture, but with some graphics drivers those reports
    /// stop, and the window would show an old picture while Android works on. So Halka also looks for itself: seldom
    /// while the reports come, and often once they are known to be missing.
    /// </summary>
    public async IAsyncEnumerable<Frame> FramesAsync(int width, int height, [EnumeratorCancellation] CancellationToken ct)
    {
        var frames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reports = new Reports();
        var listening = ListenAsync(width, height, reports, frames.Writer, both.Token);
        var looking = LookAsync(width, height, reports, frames.Writer, both.Token);
        try { await foreach (var f in frames.Reader.ReadAllAsync(ct)) yield return f; }
        finally
        {
            both.Cancel();
            await Task.WhenAll(listening, looking);
        }
    }

    sealed class Reports { public long Count, At = -100_000; public Frame? Last; }

    async Task ListenAsync(int width, int height, Reports reports, ChannelWriter<Frame> to, CancellationToken ct)
    {
        try
        {
            await foreach (var f in ReportedAsync(width, height, ct))
            {
                // On some PCs a report comes, but the shared memory still holds the old picture. That is no report at all.
                if (Same(f, reports.Last) || Deaf && reports.Last is not null) continue;
                reports.Last = f;
                Interlocked.Increment(ref reports.Count);
                Volatile.Write(ref reports.At, Environment.TickCount64);
                to.TryWrite(f);
            }
            to.TryComplete();
        }
        // Whoever reads the frames learns that the connection is gone, and connects again.
        catch (Exception e) { to.TryComplete(e); }
    }

    async Task LookAsync(int width, int height, Reports reports, ChannelWriter<Frame> to, CancellationToken ct)
    {
        try
        {
            // Never through shared memory: this is the way out when exactly that does not work.
            var format = SharedPicture.Plain(width, height);
            var missed = 0;
            var since = 0L;
            var changed = -100_000L;
            Frame? before = null;
            while (true)
            {
                await _poke.WaitAsync(LookAgainAfter(missed >= 2, Environment.TickCount64 - Math.Max(changed, Volatile.Read(ref _lastInput))), ct);
                if (missed < 2 && Environment.TickCount64 - Volatile.Read(ref reports.At) < 300) continue;
                var count = Interlocked.Read(ref reports.Count);
                if (missed >= 2 && count - since > 60) missed = 0; // the reports are back
                Frame? now;
                try
                {
                    now = SharedPicture.Inside(await _client.getScreenshotAsync(format, _auth, DateTime.UtcNow.AddSeconds(5), ct));
                }
                catch (RpcException) when (!ct.IsCancellationRequested) { await Task.Delay(1000, ct); continue; }
                if (now is null) continue;
                var same = Same(now, before ?? reports.Last);
                var first = before is null;
                before = now;
                if (same || Interlocked.Read(ref reports.Count) != count) continue;
                changed = Environment.TickCount64;
                if (!first && ++missed == 2) since = count;
                to.TryWrite(now);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or RpcException or ObjectDisposedException or IOException) { }
    }

    /// <param name="alone">The engine's reports are missing, so this is the only way to see anything.</param>
    /// <param name="quiet">Milliseconds since the last touch or change.</param>
    public static TimeSpan LookAgainAfter(bool alone, long quiet) => TimeSpan.FromMilliseconds(
        alone ? quiet < 3000 ? 25 : 200 : quiet < 3000 ? 350 : 1000);

    static bool Same(Frame a, Frame? b) => b is not null && a.Width == b.Width && a.Height == b.Height && a.Rgba.Span.SequenceEqual(b.Rgba.Span);

    /// <summary>A real picture is opaque, even a black one. Only memory that was never written is transparent.</summary>
    public static bool NeverWritten(ReadOnlySpan<byte> rgba) => rgba.IndexOfAnyExcept((byte)0) < 0;

    /// <summary>Tries every way to get pictures while Android moves, and says how many came and how many were new.</summary>
    public async Task<string> TestAsync(int width, int height, CancellationToken ct)
    {
        var lines = new List<string>();
        foreach (var shared in new[] { true, false })
            foreach (var reported in new[] { true, false })
            {
                using var memory = new SharedPicture(width, height);
                using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
                end.CancelAfter(TimeSpan.FromSeconds(8));
                var press = PressAsync(end.Token);
                int came = 0, fresh = 0;
                string error = "";
                Frame? last = null;
                void Count(Image img)
                {
                    came++;
                    if (memory.Read(img) is not { } f || NeverWritten(f.Rgba.Span) || Same(f, last)) return;
                    fresh++;
                    last = f;
                }
                try
                {
                    if (reported)
                    {
                        using var call = _client.streamScreenshot(memory.Format(shared), _auth, cancellationToken: end.Token);
                        await foreach (var img in call.ResponseStream.ReadAllAsync(end.Token)) Count(img);
                    }
                    else while (true) { Count(await _client.getScreenshotAsync(memory.Format(shared), _auth, DateTime.UtcNow.AddSeconds(5), end.Token)); await Task.Delay(15, end.Token); }
                }
                catch (Exception e) when (e is RpcException or OperationCanceledException) { if (!end.IsCancellationRequested) error = "  " + e.Message; }
                end.Cancel();
                await press;
                ct.ThrowIfCancellationRequested();
                lines.Add($"{(reported ? "reported" : "asked for")}, {(shared ? "shared memory" : "in the message")}: {came} pictures in 8 s, {fresh} new{error}");
            }
        return string.Join('\n', lines);

        async Task PressAsync(CancellationToken stop)
        {
            try { for (var i = 0; ; i++) { await KeyAsync(i % 2 == 0 ? "AppSwitch" : "GoHome", stop); await Task.Delay(1500, stop); } }
            catch (Exception e) when (e is RpcException or OperationCanceledException) { }
        }
    }

    async IAsyncEnumerable<Frame> ReportedAsync(int width, int height, [EnumeratorCancellation] CancellationToken ct)
    {
        using var memory = new SharedPicture(width, height);
        // On Windows the engine's shared memory keeps showing the first picture (measured: 1 new of 73, against 61 of 86
        // inside the messages), so there, and wherever else it does not work, the pictures travel in the messages.
        for (var shared = !OperatingSystem.IsWindows(); ; shared = false)
        {
            var empty = 0;
            using var call = _client.streamScreenshot(memory.Format(shared), _auth, cancellationToken: ct);
            await foreach (var img in call.ResponseStream.ReadAllAsync(ct))
            {
                if (memory.Read(img) is not { } f) continue;
                if (shared && NeverWritten(f.Rgba.Span)) { if (++empty >= 3) break; continue; }
                empty = 0;
                yield return f;
            }
            if (empty < 3) yield break;
        }
    }

    /// <summary>Memory that the engine writes pictures into, so that pixels are never copied over the network stack.</summary>
    sealed class SharedPicture : IDisposable
    {
        readonly int _width, _height;
        readonly long _size;
        readonly string _file = Path.Combine(Path.GetTempPath(), $"halka-{Environment.ProcessId}-{Guid.NewGuid():N}.frame");
        readonly MemoryMappedFile _map;
        readonly MemoryMappedViewAccessor _view;

        public SharedPicture(int width, int height)
        {
            (_width, _height, _size) = (width, height, (long)width * height * 4);
            _map = MemoryMappedFile.CreateFromFile(
                new FileStream(_file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete),
                null, _size, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            _view = _map.CreateViewAccessor(0, _size, MemoryMappedFileAccess.Read);
        }

        public static ImageFormat Plain(int width, int height) =>
            new() { Format = ImageFormat.Types.ImgFormat.Rgba8888, Width = (uint)width, Height = (uint)height };

        /// <summary>The picture that travels in the message itself.</summary>
        public static Frame? Inside(Image img)
        {
            int w = (int)img.Format.Width, h = (int)img.Format.Height;
            return w * h > 0 && img.Image_.Length >= w * h * 4 ? new Frame(w, h, img.Image_.Memory[..(w * h * 4)]) : null;
        }

        public ImageFormat Format(bool shared)
        {
            var f = Plain(_width, _height);
            if (shared) f.Transport = new ImageTransport { Channel = ImageTransport.Types.TransportChannel.Mmap, Handle = new Uri(_file).AbsoluteUri };
            return f;
        }

        /// <summary>Null for the empty picture that the engine sends while the display is off.</summary>
        public Frame? Read(Image img)
        {
            int w = (int)img.Format.Width, h = (int)img.Format.Height;
            var bytes = (long)w * h * 4;
            if (bytes == 0 || bytes > _size) return null;
            // A picture in the message is used where it lies; copying it again would only heat the PC.
            if (img.Image_.Length >= bytes) return new Frame(w, h, img.Image_.Memory[..(int)bytes]);
            var rgba = new byte[bytes];
            _view.ReadArray(0, rgba, 0, rgba.Length);
            return new Frame(w, h, rgba);
        }

        public void Dispose()
        {
            _view.Dispose();
            _map.Dispose();
            try { File.Delete(_file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task TouchAsync(int x, int y, bool down, int finger = 0, CancellationToken ct = default)
    {
        Poke();
        await _client.sendTouchAsync(new TouchEvent { Touches = { new Touch { X = x, Y = y, Identifier = finger, Pressure = down ? 1024 : 0 } } },
            _auth, DateTime.UtcNow.AddSeconds(3), ct);
    }

    // Linux key codes, which the engine passes on as they are.
    static readonly Dictionary<string, int> Codes = new()
    {
        ["Ctrl"] = 29, ["Shift"] = 42, ["Enter"] = 28, ["Backspace"] = 14, ["Tab"] = 15, ["Delete"] = 111,
        ["ArrowLeft"] = 105, ["ArrowRight"] = 106, ["ArrowUp"] = 103, ["ArrowDown"] = 108,
        ["1"] = 2, ["2"] = 3, ["3"] = 4, ["4"] = 5, ["5"] = 6, ["6"] = 7, ["7"] = 8, ["8"] = 9, ["9"] = 10, ["0"] = 11,
        ["Q"] = 16, ["W"] = 17, ["E"] = 18, ["R"] = 19, ["T"] = 20, ["Y"] = 21, ["U"] = 22, ["I"] = 23, ["O"] = 24, ["P"] = 25,
        ["A"] = 30, ["S"] = 31, ["D"] = 32, ["F"] = 33, ["G"] = 34, ["H"] = 35, ["J"] = 36, ["K"] = 37, ["L"] = 38,
        ["Z"] = 44, ["X"] = 45, ["C"] = 46, ["V"] = 47, ["B"] = 48, ["N"] = 49, ["M"] = 50,
    };

    /// <summary>Holds all keys but the last, presses the last, and lets go again whatever happens.</summary>
    async Task TogetherAsync(int[] codes, CancellationToken ct)
    {
        try
        {
            foreach (var c in codes[..^1]) await Send(c, KeyboardEvent.Types.KeyEventType.Keydown, ct);
            await Send(codes[^1], KeyboardEvent.Types.KeyEventType.Keypress, ct);
        }
        finally { foreach (var c in codes[..^1].Reverse()) await Send(c, KeyboardEvent.Types.KeyEventType.Keyup, default); }

        async Task Send(int code, KeyboardEvent.Types.KeyEventType type, CancellationToken stop) => await _client.sendKeyAsync(
            new KeyboardEvent { CodeType = KeyboardEvent.Types.KeyCodeType.Evdev, KeyCode = code, EventType = type }, _auth, DateTime.UtcNow.AddSeconds(3), stop);
    }

    /// <param name="key">A DOM-style key name such as "GoBack", "GoHome", "AppSwitch" or "Enter", or keys held together such as "Ctrl+A".</param>
    public async Task KeyAsync(string key, CancellationToken ct = default)
    {
        Poke();
        if (key.Split('+') is { Length: > 1 } keys && keys.All(Codes.ContainsKey)) { await TogetherAsync([.. keys.Select(k => Codes[k])], ct); return; }
        await _client.sendKeyAsync(new KeyboardEvent { EventType = KeyboardEvent.Types.KeyEventType.Keypress, Key = key },
            _auth, DateTime.UtcNow.AddSeconds(3), ct);
    }

    public async Task TextAsync(string text, CancellationToken ct = default)
    {
        Poke();
        await _client.sendKeyAsync(new KeyboardEvent { Text = text }, _auth, DateTime.UtcNow.AddSeconds(3), ct);
    }

    (string Text, long At)[] _sent = [];

    public async Task SetClipboardAsync(string text, CancellationToken ct = default)
    {
        _sent = [.. _sent.TakeLast(9), (text, Environment.TickCount64)];
        await _client.setClipboardAsync(new ClipData { Text = text }, _auth, DateTime.UtcNow.AddSeconds(3), ct);
    }

    /// <summary>
    /// What is copied inside Android from now on. The engine also reports what was there before, right at the start,
    /// and what Halka itself put there; both would replace what the person has on the PC's clipboard.
    /// </summary>
    public async IAsyncEnumerable<string> ClipboardAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var (start, first) = (Environment.TickCount64, true);
        using var call = _client.streamClipboard(new Google.Protobuf.WellKnownTypes.Empty(), _auth, cancellationToken: ct);
        await foreach (var c in call.ResponseStream.ReadAllAsync(ct))
        {
            var now = Environment.TickCount64;
            var old = first && now - start < 2000;
            first = false;
            if (!old && !_sent.Any(s => s.Text == c.Text && now - s.At < 5000)) yield return c.Text;
        }
    }

    public void Dispose() => _channel.Dispose();
}
