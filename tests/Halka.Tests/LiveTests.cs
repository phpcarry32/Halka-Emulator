using Halka.Core;

namespace Halka.Tests;

/// <summary>Runs only when HALKA_LIVE is set, against the device already running in HALKA_HOME.</summary>
public class LiveTests
{
    static readonly bool On = Environment.GetEnvironmentVariable("HALKA_LIVE") is { Length: > 0 };

    [Fact]
    public async Task Streams_a_frame_and_accepts_input()
    {
        if (!On) return;
        var paths = new HalkaPaths();
        var run = new EmulatorHost(paths).Current();
        Assert.NotNull(run);
        using var c = new ScreenClient(run.GrpcPort, Discovery.Token(paths, run.GrpcPort));
        var size = HalkaConfig.Load(paths);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await foreach (var f in c.FramesAsync(size.Width, size.Height, cts.Token))
        {
            Assert.Equal((size.Width, size.Height), (f.Width, f.Height));
            var o = Environment.GetEnvironmentVariable("HALKA_LIVE")!;
            if (Directory.Exists(o)) await File.WriteAllBytesAsync(Path.Combine(o, "live.rgba"), f.Rgba, cts.Token);
            break;
        }
        var at = (Environment.GetEnvironmentVariable("HALKA_TAP") ?? "360,20").Split(',').Select(int.Parse).ToArray();
        await c.TouchAsync(at[0], at[1], true, ct: cts.Token);
        await Task.Delay(150);
        await c.TouchAsync(at[0], at[1], false, ct: cts.Token);
    }
}
