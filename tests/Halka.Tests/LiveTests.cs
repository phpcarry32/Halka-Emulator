// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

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
            if (Directory.Exists(o)) await File.WriteAllBytesAsync(Path.Combine(o, "live.rgba"), f.Rgba.ToArray(), cts.Token);
            break;
        }
        var at = (Environment.GetEnvironmentVariable("HALKA_TAP") ?? "360,20").Split(',').Select(int.Parse).ToArray();
        await c.TouchAsync(at[0], at[1], true, ct: cts.Token);
        await Task.Delay(150);
        await c.TouchAsync(at[0], at[1], false, ct: cts.Token);
    }

    [Fact]
    public async Task Keys_held_together_reach_Android()
    {
        if (!On) return;
        var paths = new HalkaPaths();
        var host = new EmulatorHost(paths);
        var run = host.Current();
        Assert.NotNull(run);
        using var c = new ScreenClient(run.GrpcPort, Discovery.Token(paths, run.GrpcPort));
        var seen = host.ShellAsync("timeout 15 getevent -l; true", timeout: TimeSpan.FromSeconds(60));
        while (!seen.IsCompleted) { await Task.Delay(1500); await c.KeyAsync("Ctrl+A"); }
        var text = await seen;
        var (ctrl, letter) = (text.IndexOf("KEY_LEFTCTRL", StringComparison.Ordinal), text.IndexOf("KEY_A ", StringComparison.Ordinal));
        Assert.True(ctrl >= 0 && letter > ctrl, text.Length > 1500 ? text[..1500] : text);
    }

    /// <summary>On some PCs the engine stops reporting new pictures. The window must still follow what Android shows.</summary>
    [Fact]
    public async Task Picture_moves_even_when_the_engine_does_not_report_it()
    {
        if (!On) return;
        var paths = new HalkaPaths();
        var run = new EmulatorHost(paths).Current();
        Assert.NotNull(run);
        using var c = new ScreenClient(run.GrpcPort, Discovery.Token(paths, run.GrpcPort)) { Deaf = true };
        var size = HalkaConfig.Load(paths);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var seen = 0;
        var press = Task.Run(async () =>
        {
            for (var i = 0; ; i++) { await Task.Delay(3000, cts.Token); await c.KeyAsync(i % 2 == 0 ? "AppSwitch" : "GoHome", cts.Token); }
        });
        await foreach (var f in c.FramesAsync(size.Width / 2, size.Height / 2, cts.Token)) if (++seen >= 8) break;
        cts.Cancel();
        Assert.True(seen >= 8);
    }
}
