// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Buffers.Binary;
using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Google.Protobuf;
using Halka.App;
using Halka.Core;
using Halka.Core.Grpc;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Environment = System.Environment;
using KeyType = Halka.Core.Grpc.KeyboardEvent.Types.KeyEventType;

namespace Halka.Tests;

/// <summary>Takes the place of the engine and remembers what it was sent, in order.</summary>
sealed class FakeEngine : IAsyncDisposable
{
    public int Port => new Uri(_app.Urls.First()).Port;
    readonly WebApplication _app;
    readonly ConcurrentQueue<object> _got = new();
    public object[] Got => [.. _got];
    public Touch[] Touches => [.. Got.OfType<Touch>()];
    /// <summary>What was typed and pressed, readable: "+29" is a key held down, "-29" one let go.</summary>
    public string[] Keys => [.. Got.Select(g => g switch
    {
        KeyboardEvent { Text.Length: > 0 } k => "'" + k.Text + "'",
        KeyboardEvent { Key.Length: > 0 } k => k.Key,
        KeyboardEvent k => (k.EventType switch { KeyType.Keydown => "+", KeyType.Keyup => "-", _ => "" }) + k.KeyCode,
        ClipData c => "clipboard " + c.Text,
        _ => null,
    }).OfType<string>()];
    public ConcurrentQueue<(int Wait, string Text)> Copied { get; } = new();

    FakeEngine()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0, l => l.Protocols = HttpProtocols.Http2));
        _app = b.Build();
        _app.Run(AnswerAsync);
    }

    public static async Task<FakeEngine> StartAsync() { var e = new FakeEngine(); await e._app.StartAsync(); return e; }

    async Task AnswerAsync(HttpContext http)
    {
        using var body = new MemoryStream();
        await http.Request.Body.CopyToAsync(body);
        var message = body.ToArray().AsSpan(5);
        http.Response.ContentType = "application/grpc";
        switch (http.Request.Path.Value!.Split('/')[^1])
        {
            case "sendTouch": foreach (var t in TouchEvent.Parser.ParseFrom(message).Touches) _got.Enqueue(t); break;
            case "sendKey": _got.Enqueue(KeyboardEvent.Parser.ParseFrom(message)); break;
            case "setClipboard": _got.Enqueue(ClipData.Parser.ParseFrom(message)); break;
            case "streamClipboard":
                foreach (var (wait, text) in Copied) { await Task.Delay(wait); await WriteAsync(new ClipData { Text = text }); }
                http.Response.AppendTrailer("grpc-status", "0");
                return;
        }
        await WriteAsync(new Google.Protobuf.WellKnownTypes.Empty());
        http.Response.AppendTrailer("grpc-status", "0");

        async Task WriteAsync(IMessage m)
        {
            var bytes = new byte[5 + m.CalculateSize()];
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(1), bytes.Length - 5);
            m.WriteTo(bytes.AsSpan(5));
            await http.Response.Body.WriteAsync(bytes);
            await http.Response.Body.FlushAsync();
        }
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

/// <summary>A PC's mouse and keyboard on the real window, and what the engine is sent.</summary>
public class PhoneInputTests
{
    static async Task OnPhone(Action<MainViewModel, MainWindow, FakeEngine> act)
    {
        await using var engine = await FakeEngine.StartAsync();
        using var client = new ScreenClient(engine.Port, null);
        await UiTests.Render("", (vm, w) =>
        {
            vm.Phase = Phase.Running;
            vm.Client = client;
            w.Show(new Frame(72, 160, new byte[72 * 160 * 4]));
        }, (vm, w) => act(vm, w, engine));
    }

    static Avalonia.Controls.Image Screen(MainWindow w) => w.FindControl<Avalonia.Controls.Image>("Screen")!;
    static Point At(MainWindow w, double x, double y) => Screen(w).TranslatePoint(new(Screen(w).Bounds.Width * x, Screen(w).Bounds.Height * y), w)!.Value;

    static void Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
        Assert.True(done());
    }

    static void Rest(int ms) { for (var t = Environment.TickCount64 + ms; Environment.TickCount64 < t;) { Thread.Sleep(5); Dispatcher.UIThread.RunJobs(); } }

    static void Press(MainWindow w, PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, held);
        w.KeyReleaseQwerty(key, held);
    }

    static void Click(MainWindow w, Point p) { w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left); }

    static void Click(MainWindow w, string name) =>
        Click(w, w.GetVisualDescendants().OfType<Button>().Where(b => Avalonia.Automation.AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible)
            .Select(b => b.TranslatePoint(new(b.Bounds.Width / 2, b.Bounds.Height / 2), w)!.Value).First());

    /// <summary>How far the finger went while it was down, over all swipes, in heights of the phone.</summary>
    static (double X, double Y) Way(Touch[] touches)
    {
        double x = 0, y = 0;
        for (var i = 1; i < touches.Length; i++)
            if (touches[i - 1].Pressure > 0) { x += touches[i].X - touches[i - 1].X; y += touches[i].Y - touches[i - 1].Y; }
        return (x / 1600, y / 1600);
    }

    static void NoTaps(Touch[] touches)
    {
        Assert.Equal(0, touches[^1].Pressure);
        for (var from = 0; from < touches.Length;)
        {
            var to = Array.FindIndex(touches, from, t => t.Pressure == 0);
            Assert.Contains(touches[from..to], t => Math.Abs(t.X - touches[from].X) + Math.Abs(t.Y - touches[from].Y) >= 30);
            Assert.All(touches[from..(to + 1)], t => Assert.InRange(t.Y, 1600 * 0.05, 1600 * 0.95));
            from = to + 1;
        }
    }

    [Fact]
    public Task Fast_wheel_loses_nothing() => OnPhone((_, w, engine) =>
    {
        for (var i = 0; i < 12; i++) { w.MouseWheel(At(w, 0.5, 0.5), new(0, -1)); Rest(5); }
        Until(() => engine.Touches is [.., { Pressure: 0 }] && Way(engine.Touches).Y < -1.4);
        Rest(150);
        Assert.Equal(-12 * 0.12, Way(engine.Touches).Y, 0.03);
        NoTaps(engine.Touches);
    });

    [Theory]
    [InlineData(0, 0.97, 0, 1, RawInputModifiers.None, 0, 0.12)] // at the very bottom, where Android's own gesture begins
    [InlineData(0, 0.5, 0, -1, RawInputModifiers.Shift, -0.12, 0)]
    [InlineData(0, 0.5, 1, 0, RawInputModifiers.None, 0.12, 0)]
    [InlineData(1, 0.5, 0, 1, RawInputModifiers.None, -0.12, 0)]
    [InlineData(1, 0.5, 1, 0, RawInputModifiers.None, 0, 0.12)]
    [InlineData(2, 0.5, 0, 1, RawInputModifiers.None, 0, -0.12)]
    [InlineData(3, 0.5, 0, 1, RawInputModifiers.None, 0.12, 0)]
    public Task One_notch_goes_the_way_the_person_sees(int rotation, double at, double dx, double dy, RawInputModifiers held, double x, double y) => OnPhone((vm, w, engine) =>
    {
        vm.Rotation = rotation;
        Dispatcher.UIThread.RunJobs();
        w.MouseWheel(At(w, 0.5, at), new(dx, dy), held);
        Until(() => engine.Touches is [.., { Pressure: 0 }]);
        Assert.Equal((x, y), (Math.Round(Way(engine.Touches).X, 2), Math.Round(Way(engine.Touches).Y, 2)));
        NoTaps(engine.Touches);
    });

    [Fact]
    public Task A_very_narrow_phone_scrolls_sideways_too() => OnPhone((vm, w, engine) =>
    {
        vm.Config = vm.Config with { Width = 320, Height = 1920 };
        w.Show(new Frame(20, 160, new byte[20 * 160 * 4]));
        Dispatcher.UIThread.RunJobs();
        w.MouseWheel(At(w, 0.5, 0.5), new(-1, 0));
        Until(() => engine.Touches is [.., { Pressure: 0 }]);
    });

    [Fact]
    public Task Tiny_touchpad_steps_scroll_and_never_tap() => OnPhone((_, w, engine) =>
    {
        w.MouseWheel(At(w, 0.5, 0.5), new(0, -0.05));
        w.MouseWheel(At(w, 0.5, 0.5), new(0, 0));
        Rest(150);
        Assert.Empty(engine.Touches);
        for (var i = 0; i < 40; i++) { w.MouseWheel(At(w, 0.5, 0.5), new(0, -0.05)); Rest(8); }
        Until(() => engine.Touches is [.., { Pressure: 0 }]);
        Assert.InRange(Way(engine.Touches).Y, -0.26, -0.2);
        NoTaps(engine.Touches);
    });

    [Fact]
    public Task A_click_ends_the_scroll_and_a_drag_may_leave_the_screen() => OnPhone((_, w, engine) =>
    {
        for (var i = 0; i < 8; i++) w.MouseWheel(At(w, 0.5, 0.5), new(0, -1));
        Rest(30);
        w.MouseDown(At(w, 0.25, 0.25), MouseButton.Left);
        Rest(20);
        w.MouseMove(new(-50, At(w, 0, 0.5).Y));
        Rest(20);
        w.MouseMove(At(w, 0.5, 0.5));
        Rest(20);
        w.MouseUp(At(w, 0.5, 0.5), MouseButton.Left);
        int Press() => Array.FindIndex(engine.Touches, t => Math.Abs(t.X - 180) < 2 && Math.Abs(t.Y - 400) < 2);
        // On a slow computer it takes a while until everything has arrived.
        Until(() => Press() is > 0 and var i && engine.Touches.Length >= i + 4);
        Rest(100);
        var press = Press();
        Assert.Equal(0, engine.Touches[press - 1].Pressure);
        Assert.Equal([1024, 1024, 1024, 0], engine.Touches[press..].Select(t => t.Pressure));
        Assert.Equal(0, engine.Touches[press + 1].X);
    });

    [Fact]
    public Task Side_and_right_buttons() => OnPhone((_, w, engine) =>
    {
        foreach (var b in new[] { MouseButton.Right, MouseButton.XButton1, MouseButton.XButton2 }) { w.MouseDown(At(w, 0.5, 0.5), b); w.MouseUp(At(w, 0.5, 0.5), b); }
        Rest(100);
        Assert.Equal(["GoBack", "GoBack"], engine.Keys);
        Assert.Empty(engine.Touches);
    });

    [Fact]
    public Task Typing_reaches_Android_without_a_click_first_and_in_order() => OnPhone((_, w, engine) =>
    {
        Assert.True(Screen(w).IsFocused);
        Press(w, PhysicalKey.H, RawInputModifiers.Shift);
        w.KeyTextInput("H");
        w.KeyTextInput(" ");
        for (var i = 0; i < 3; i++) w.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.Shift);
        Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Press(w, PhysicalKey.Tab, RawInputModifiers.Shift);
        w.KeyTextInput("@");
        Press(w, PhysicalKey.Escape);
        Press(w, PhysicalKey.Enter);
        w.KeyTextInput("প");
        w.KeyTextInput("é");
        w.KeyTextInput("z");
        Press(w, PhysicalKey.Enter);
        Until(() => engine.Keys.Count(k => k == "Enter") == 2);
        Assert.Equal(["'H'", "' '", "Backspace", "Backspace", "Backspace", "+29", "30", "-29", "+42", "15", "-42", "'@'", "GoBack", "Enter", "clipboard পéz", "Enter"], engine.Keys);
    });

    [Fact]
    public Task Page_keys_move_most_of_a_page() => OnPhone((_, w, engine) =>
    {
        Press(w, PhysicalKey.PageDown);
        Until(() => engine.Touches is [.., { Pressure: 0 }] && Way(engine.Touches).Y < -0.6);
        Assert.Equal(-0.7, Way(engine.Touches).Y, 0.03);
        NoTaps(engine.Touches);
    });

    [Fact]
    public Task The_keyboard_returns_to_the_phone_but_never_from_a_text_box() => OnPhone((vm, w, engine) =>
    {
        Click(w, vm.L["back"]);
        w.KeyTextInput(" ");
        Click(w, vm.L["sim"]);
        Assert.True(vm.PanelOpen);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Screen(w).IsFocused);
        var box = w.FindControl<TextBox>("ProxyBox")!;
        box.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Click(w, box.TranslatePoint(new(20, 10), w)!.Value);
        Assert.True(box.IsFocused);
        w.KeyTextInput("abc");
        Press(w, PhysicalKey.Backspace);
        Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(box.IsFocused);
        Assert.Equal("ab", vm.ProxyText);
        vm.TogglePanelCommand.Execute("sim");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Screen(w).IsFocused);
        w.KeyTextInput("x");
        Until(() => engine.Keys.Contains("'x'"));
        Assert.Equal(["GoBack", "' '", "'x'"], engine.Keys);
    });

    [Fact]
    public Task A_mapped_key_is_let_go_when_a_text_box_takes_the_keyboard() => OnPhone((vm, w, engine) =>
    {
        vm.KeyStep = 1;
        Click(w, At(w, 0.25, 0.75));
        Press(w, PhysicalKey.W);
        w.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.None);
        Assert.True(vm.HoldsKeys);
        vm.TogglePanelCommand.Execute("sim");
        Dispatcher.UIThread.RunJobs();
        w.FindControl<TextBox>("ProxyBox")!.Focus();
        Assert.False(vm.HoldsKeys);
        Until(() => engine.Touches.Length == 2);
        Assert.Equal([1024, 0], engine.Touches.Select(t => t.Pressure));
    });

    [Theory]
    [InlineData(Key.C, KeyModifiers.Control, "Ctrl+C")]
    [InlineData(Key.Z, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+Z")]
    [InlineData(Key.D1, KeyModifiers.Control, "Ctrl+1")]
    [InlineData(Key.Back, KeyModifiers.Control, "Ctrl+Backspace")]
    [InlineData(Key.Left, KeyModifiers.Shift, "Shift+ArrowLeft")]
    [InlineData(Key.Escape, KeyModifiers.Shift, "GoBack")]
    [InlineData(Key.Q, KeyModifiers.Control | KeyModifiers.Alt, null)] // AltGr+Q is @ on a German keyboard
    [InlineData(Key.C, KeyModifiers.Shift, null)]
    public void Keys_held_together(Key key, KeyModifiers held, string? sent) => Assert.Equal(sent, MainWindow.KeyFor(key, held));

    [Fact]
    public async Task Only_what_is_newly_copied_in_Android_reaches_the_PC()
    {
        await using var engine = await FakeEngine.StartAsync();
        using var client = new ScreenClient(engine.Port, null);
        await client.SetClipboardAsync("pasted by Halka");
        foreach (var c in new[] { (0, "from yesterday"), (50, "pasted by Halka"), (50, "copied now") }) engine.Copied.Enqueue(c);
        var seen = new List<string>();
        await foreach (var text in client.ClipboardAsync(CancellationToken.None)) seen.Add(text);
        Assert.Equal(["copied now"], seen);
    }
}
