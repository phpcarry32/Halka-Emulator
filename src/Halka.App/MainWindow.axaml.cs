// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Grpc.Core;
using Halka.Core;

namespace Halka.App;

public partial class MainWindow : Window
{
    const double Edge = 5;
    const double PanelWidth = 304, RailWidth = 60, HandleHeight = 36;
    ScreenClient? _screen;
    WriteableBitmap? _bitmap;
    bool _touching, _closing, _swallowText;
    Point _lastPoint;
    long _lastMove;

    MainViewModel Vm => (MainViewModel)DataContext!;

    public MainWindow()
    {
        InitializeComponent();
        // Afterwards: during the layout itself the rows would keep their old height, and the last button would be cut off.
        SizeChanged += (_, e) => Dispatcher.UIThread.Post(() => Rail.Classes.Set("low", e.NewSize.Height < 600));
        Handle.PointerPressed += (s, e) =>
        {
            // The first of the two clicks may have been on minus or plus: at the screen's border the handle moves away from under the mouse.
            if (e.ClickCount != 2) OnDrag(s, e);
            else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Environment.TickCount64 - _sized > 600) ToggleFullScreen();
        };
        // There is no title bar: the handle and the rail always drag the window, and so does the screen area while Android is off.
        Rail.PointerPressed += OnDrag;
        Stage.PointerPressed += (s, e) => { if (!Vm.IsRunning) OnDrag(s, e); };
        AddHandler(PointerPressedEvent, OnEdgePressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) => Cursor = Handle.IsPointerOver && !Smaller.IsPointerOver && !Larger.IsPointerOver ? Move : CursorFor(EdgeAt(e.GetPosition(this))), RoutingStrategies.Tunnel);
        Screen.PointerPressed += (_, e) =>
        {
            if (!Vm.IsRunning) return;
            Screen.Focus();
            // As on other emulators, the right mouse button is Back. So is the "back" button at the side of a mouse.
            var pressed = e.GetCurrentPoint(Screen).Properties;
            if (pressed.IsRightButtonPressed || pressed.IsXButton1Pressed) { Vm.Input(new() { Key = "GoBack" }); return; }
            if (pressed.IsXButton2Pressed) return;
            var p = e.GetPosition(Screen);
            if (Vm.PickSpot(p.X / Screen.Bounds.Width, p.Y / Screen.Bounds.Height)) return;
            StopWheel();
            _touching = true;
            e.Pointer.Capture(Screen);
            Touch(p, true);
        };
        Screen.PointerCaptureLost += (_, _) => LiftMouse();
        Screen.PointerWheelChanged += OnWheel;
        Screen.PointerMoved += (_, e) =>
        {
            // Mice report up to 1000 times a second; the device only needs about 120.
            if (!_touching || Environment.TickCount64 - _lastMove < 8) return;
            _lastMove = Environment.TickCount64;
            Touch(e.GetPosition(Screen), true);
        };
        Screen.PointerReleased += (_, e) => { if (_touching) { _touching = false; Touch(e.GetPosition(Screen), false); } };
        Screen.KeyDown += (_, e) =>
        {
            if (e.Key == Key.V && (e.KeyModifiers == KeyModifiers.Control || OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta)) { e.Handled = true; Paste(); return; }
            if (Vm.MappedKey(e.Key.ToString(), true)) { _swallowText = true; e.Handled = true; return; }
            _swallowText = false;
            if (e.Key is Key.PageUp or Key.PageDown) { e.Handled = true; TurnPage(e.Key == Key.PageUp ? 1 : -1); return; }
            if (KeyFor(e.Key, e.KeyModifiers) is { } k) { e.Handled = true; Vm.Input(new() { Key = k }); }
        };
        // A key let go in a text box is never heard here.
        Screen.LostFocus += (_, _) => { if (DataContext is MainViewModel vm) vm.ReleaseKeys(); };
        // A rail button that was clicked must not keep the keyboard: the next space would press it again.
        AddHandler(PointerReleasedEvent, (_, _) => KeyboardToPhone(), RoutingStrategies.Bubble, handledEventsToo: true);
        Screen.KeyUp += (_, e) => e.Handled = Vm.MappedKey(e.Key.ToString(), false);
        Screen.TextInput += (_, e) => { if (!_swallowText && e.Text is { Length: > 0 } t && !char.IsControl(t[0])) Vm.Input(new() { Text = t }); };
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.F11) { e.Handled = true; ToggleFullScreen(); } }, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = Vm.IsRunning ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) => _ = Vm.TakeFilesAsync(Paths(e.DataTransfer.TryGetFiles())));
        DataContextChanged += (_, _) => Hook();
        Stage.SizeChanged += (_, _) => CheckStreamSize();
        Opened += (_, _) => FitScreen();
        // The phone in use gets the PC's full attention; one in the background makes room for the other programs.
        Activated += (_, _) => { GiveWay(); Dispatcher.UIThread.Post(KeyboardToPhone); };
        Deactivated += (_, _) => { GiveWay(); LiftMouse(); if (DataContext is MainViewModel vm) vm.ReleaseKeys(); };
        _settle.Tick += (_, _) => { if (!MouseIsDown()) { _settle.Stop(); Settle(); } };
        SizeChanged += (_, _) => { ShapeStage(); _settle.Stop(); _settle.Start(); };
    }

    void GiveWay() { if (DataContext is MainViewModel { IsRunning: true } vm) vm.InUse(IsActive); }

    void Hook()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.CloseRequested = Close;
        vm.Connected += (r, ct) => _ = StreamAsync(r, ct);
        vm.Connected += (_, _) => _sawPicture = false;
        vm.Disconnected += () => { _stream++; _screen?.Dispose(); _screen = null; vm.Client = null; Screen.Source = null; _bitmap = null; };
        vm.PropertyChanged += (_, e) =>
        {
            // The panel grows the window instead of squeezing the phone screen.
            if (e.PropertyName == nameof(MainViewModel.PanelOpen)) FitPanel(vm.PanelOpen);
            if (e.PropertyName == nameof(MainViewModel.PanelOpen) && !vm.PanelOpen || e.PropertyName == nameof(MainViewModel.IsRunning)) Dispatcher.UIThread.Post(KeyboardToPhone);
            if (e.PropertyName == nameof(MainViewModel.Rotation)) Turn(vm.Rotation);
            if (e.PropertyName == nameof(MainViewModel.IsRunning) && vm.IsRunning) { GiveWay(); FitScreen(); _ = WarnIfBlackAsync(); }
        };
    }

    /// <summary>The space the taskbar leaves free, with a small margin.</summary>
    Size Room() => Screens.ScreenFromWindow(this) is { } s ? new Size(s.WorkingArea.Width / s.Scaling, s.WorkingArea.Height / s.Scaling) * 0.94 : new Size(1366, 768);

    /// <summary>Small laptop screens are lower than the usual window.</summary>
    public static double HeightFor(double wanted, double room, double least) => Math.Max(least, Math.Min(wanted, room));

    /// <summary>Moves the window just enough that its close button and panel are never outside the screen.</summary>
    void KeepOnScreen(PixelPoint? at = null)
    {
        // A window that opens beside one at the border of the screen may be on no screen at all.
        if (WindowState != WindowState.Normal || (Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } s) return;
        Position = Inside(at ?? Position, PixelSize.FromSize(new Size(Width, Height), s.Scaling), s.WorkingArea);
    }

    public static PixelPoint Inside(PixelPoint at, PixelSize size, PixelRect area) => new(
        Math.Max(area.X, Math.Min(at.X, area.Right - size.Width)), Math.Max(area.Y, Math.Min(at.Y, area.Bottom - size.Height)));

    bool _panelShown;
    void FitPanel(bool open)
    {
        if (open == _panelShown) return;
        _panelShown = open;
        MinWidth = open ? 300 + PanelWidth : 300;
        // In full screen the panel takes its place from the phone; the window gets its size when it is back.
        if (WindowState != WindowState.Normal) { (_unfitted, _squeezed) = (true, null); ShapeStage(); return; }
        _settled = new(Width - RailWidth - (open ? 0 : PanelWidth), Height - HandleHeight);
        var most = (Room().Width / 0.94 - Extra) / Shape;
        var height = _settled.Width / Shape;
        // A wide phone makes room for the panel, and takes it back afterwards.
        if (open && height > most) { Take(most); _squeezed = (height, most); return; }
        if (!open && _squeezed is { } q && Math.Abs(height - q.Now) < 2) Take(q.Before);
        else { Width = Math.Max(MinWidth, Width + (open ? PanelWidth : -PanelWidth)); KeepOnScreen(); }
        _squeezed = null;
    }
    (double Before, double Now)? _squeezed;

    /// <summary>Shows the picture upright and reshapes the window to match. Touches follow by themselves, because
    /// pointer positions are read in the picture's own coordinates.</summary>
    void Turn(int quarter)
    {
        Turner.LayoutTransform = quarter == 0 ? null : new Avalonia.Media.RotateTransform(quarter * -90);
        var wide = quarter % 2 == 1;
        if (wide == _wide) return;
        _wide = wide;
        FitScreen();
        ShapeStage();
    }
    bool _wide, _unfitted;

    /// <summary>Gives the window the shape of the phone's screen, so that no bands are left around the picture.</summary>
    void FitScreen()
    {
        // Minimised while Android starts: take the right shape as soon as the window is back.
        _unfitted = WindowState != WindowState.Normal;
        if (_unfitted) return;
        var room = Room();
        // Turned back, the phone is as large as the person last made it.
        var height = Shape > 1 ? (_wideLength ?? Math.Min(1240, room.Width - Extra)) / Shape : _tallLength ?? 780 - HandleHeight;
        Take(Math.Min(height, Math.Min(room.Height - HandleHeight, (room.Width - Extra) / Shape)));
    }

    double? _tallLength, _wideLength;
    Size _settled;
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(250) };

    double Extra => RailWidth + (_panelShown ? PanelWidth : 0);

    /// <summary>Width divided by height of the phone's screen as it is held now.</summary>
    double Shape => DataContext is MainViewModel { ScreenSize: { Width: > 0, Height: > 0 } c }
        ? _wide ? (double)c.Height / c.Width : (double)c.Width / c.Height : 0.45;

    /// <summary>The largest piece of the space with the phone's own shape.</summary>
    public static Size Fit(Size space, double shape) => space.Width > space.Height * shape
        ? new(space.Height * shape, space.Height) : new(space.Width, space.Width / shape);

    /// <summary>
    /// However the window is pulled, the phone keeps its shape: what is left over is see-through, never a black band.
    /// </summary>
    void ShapeStage()
    {
        var full = WindowState == WindowState.FullScreen;
        HandleSpace.IsVisible = !full;
        var fit = Fit(new(Math.Max(1, Bounds.Width - Extra), Math.Max(1, Bounds.Height - HandleHeight)), Shape);
        (Stage.Width, Stage.Height) = full ? (double.NaN, double.NaN) : (fit.Width, fit.Height);
        Stage.HorizontalAlignment = full ? Avalonia.Layout.HorizontalAlignment.Stretch : Avalonia.Layout.HorizontalAlignment.Right;
        Stage.VerticalAlignment = full ? Avalonia.Layout.VerticalAlignment.Stretch : Avalonia.Layout.VerticalAlignment.Top;
    }

    /// <summary>After a pull at one edge, the other side follows, so that the window is exactly the phone again.</summary>
    public void Settle()
    {
        if (WindowState != WindowState.Normal || DataContext is null) return;
        if (_returned) Return();
        (_returned, _place) = (false, null);
        // On its side a small phone is lower than the buttons beside it; the space below it stays see-through.
        if (Shape > 1 && Height < MinHeight + 2 && Width - Extra < (Height - HandleHeight) * Shape) { Remember(); return; }
        if (Math.Abs(Width - Extra - (Height - HandleHeight) * Shape) < 2) { Remember(); return; }
        var room = Room() / 0.94;
        Take(Math.Min(HeightAfterPull(_settled, new(Width - Extra, Height - HandleHeight), Shape), Math.Min(room.Height - HandleHeight, (room.Width - Extra) / Shape)));
        Remember();
    }

    /// <summary>The side that was pulled more decides.</summary>
    public static double HeightAfterPull(Size before, Size now, double shape) =>
        Math.Abs(now.Height - before.Height) * shape >= Math.Abs(now.Width - before.Width) ? now.Height : now.Width / shape;

    void Remember()
    {
        if (Shape > 1) _wideLength = Width - Extra; else _tallLength = Height - HandleHeight;
        _settled = new(Width - Extra, Height - HandleHeight);
    }

    /// <param name="height">Of the phone alone, without the handle above it.</param>
    /// <param name="at">Where the window goes; it stays where it is when this is left out.</param>
    void Take(double height, Func<PixelPoint>? at = null)
    {
        if (Shape < 1) height = Math.Max(MinHeight - HandleHeight, height);
        (Width, Height) = (Extra + height * Shape, Math.Max(MinHeight, height + HandleHeight));
        _settled = new(Width - Extra, Height - HandleHeight);
        KeepOnScreen(at?.Invoke());
    }

    /// <summary>The middle of the handle, from the left side of the window.</summary>
    double Grip => Width - Extra - Fit(new(Width - Extra, Height - HandleHeight), Shape).Width / 2;
    long _sized = -1000;

    /// <summary>The two buttons on the handle, for everyone who does not find or like the edges.</summary>
    void OnResize(object? sender, RoutedEventArgs e)
    {
        if (WindowState != WindowState.Normal) return;
        var room = Room() / 0.94;
        var larger = (string)((Button)sender!).Tag! == "1";
        var height = (Width - Extra) / Shape * (larger ? 1.12 : 1 / 1.12);
        // The handle stays under the mouse, so that the same button can be clicked again.
        var (from, grip) = (Position, Grip);
        Take(Math.Min(Math.Max((MinWidth - Extra) / Shape, height), Math.Min(room.Height - HandleHeight, (room.Width - Extra) / Shape)),
            () => from.WithX(from.X + (int)Math.Round((grip - Grip) * DesktopScaling)));
        Remember();
        _sized = Environment.TickCount64;
    }

    /// <summary>While the person still pulls the edge, the window must not move on its own.</summary>
    static bool MouseIsDown() => OperatingSystem.IsWindows() ? ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0
        : OperatingSystem.IsMacOS() && CGEventSourceButtonState(0, 0);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    [return: MarshalAs(UnmanagedType.I1)] static extern bool CGEventSourceButtonState(int state, uint button);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty || Stage is null) return;
        if (_unfitted && WindowState == WindowState.Normal) { Return(); _returned = true; _settle.Stop(); _settle.Start(); }
        var full = WindowState == WindowState.FullScreen;
        Stage.CornerRadius = new(full ? 0 : 28);
        ShapeStage();
        Root.Background = full ? Avalonia.Media.Brushes.Black : null;
    }

    void ToggleFullScreen()
    {
        if (WindowState != WindowState.FullScreen) _place = WindowState == WindowState.Normal ? Position : null;
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
    }
    /// <summary>Where the window was before full screen, for when it comes back in another size.</summary>
    PixelPoint? _place;
    /// <summary>Linux gives the window its old size a moment after it says that full screen is over, so this is done once more then.</summary>
    void Return() { FitScreen(); KeepOnScreen(_place); }
    bool _returned;
    void OnFullScreen(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    /// <summary>Gives the keyboard to Android, unless the person is writing or choosing something in a panel. Only in the
    /// window in use: a second phone that has just started must not take the keyboard from the first.</summary>
    void KeyboardToPhone()
    {
        if (IsActive && DataContext is MainViewModel { IsRunning: true } && FocusManager?.GetFocusedElement() is null or Button or Visual { IsEffectivelyVisible: false }) Screen.Focus();
    }

    /// <summary>Pastes only when asked: the PC's clipboard may hold passwords, so it is never shared on its own.</summary>
    void Paste() { if (Clipboard is { } c) Vm.Paste(() => c.TryGetTextAsync()); }

    /// <summary>Text copied inside Android reaches the PC while this window is the one in use.</summary>
    async Task CopyFromAndroidAsync(ScreenClient client, CancellationToken ct)
    {
        try
        {
            await foreach (var text in client.ClipboardAsync(ct))
                if (IsActive && text.Length > 0 && Clipboard is { } c)
                    // Another program can hold the PC's clipboard for a moment. That must not end the copying for good.
                    try { await c.SetTextAsync(text); } catch (Exception e) when (e is TimeoutException or COMException or InvalidOperationException) { }
        }
        catch (Exception e) when (e is RpcException or OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>The wheel moves a finger over the screen, one eighth of the phone's height for each notch.</summary>
    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!Vm.IsRunning || _touching) return;
        e.Handled = true;
        // As in a PC's browser, Shift turns the wheel sideways.
        var notches = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Delta.X == 0 ? new Vector(e.Delta.Y, 0) : e.Delta;
        Scroll(e.GetPosition(Screen), notches * (Tall * 0.12));
    }

    void TurnPage(int up)
    {
        var page = (Vm.Rotation % 2 == 0 ? Screen.Bounds.Height : Screen.Bounds.Width) * 0.7;
        // A held key repeats faster than the page moves; what is waiting would run on after the key is let go.
        if (Vm.IsRunning && !_touching && _wheel.Length < page) Scroll(Screen.Bounds.WithX(0).WithY(0).Center, new(0, up * page));
    }

    /// <param name="by">The way to go, as the person sees it. It is added to what is still to go, so nothing is lost while the finger moves.</param>
    async void Scroll(Point at, Vector by)
    {
        var now = Environment.TickCount64;
        if (!_scrolling && now - _lastWheel > 500) _wheel = default;
        (_lastWheel, _wheelAt) = (now, at);
        // Turned pictures scroll along their own axis.
        _wheel += Vm.Rotation switch { 1 => new Vector(-by.Y, by.X), 2 => -by, 3 => new Vector(by.Y, -by.X), _ => by };
        // Android takes a finger that hardly moves for a tap. Touchpads send tiny steps, so they are collected first.
        var least = Tall * 0.02;
        if (_scrolling || _wheel.Length < least) return;
        _scrolling = true;
        // The finger rests before it leaves, or Android would let the page slide on.
        for (var still = 0; still < 7 && !_touching && DataContext is MainViewModel { IsRunning: true }; await Task.Delay(12))
        {
            var left = _wheel.Length;
            if (left < (_finger is null ? least : 1)) { still++; continue; }
            still = 0;
            var step = left <= least ? _wheel : _wheel / left * Math.Clamp(left / 4, least, Tall * 0.1);
            if (_finger is not { } p || !Middle.Contains(p + step))
            {
                LiftWheel();
                if (left < least) { _wheel = default; continue; }
                Touch(p = StartOf(_wheelAt, step), true);
            }
            _wheel -= step;
            Touch(p += step, true);
            _finger = p;
        }
        LiftWheel();
        _scrolling = false;
    }

    double Tall => Math.Max(Screen.Bounds.Width, Screen.Bounds.Height);

    /// <summary>Swipes that begin at the very edge are Android's own: home, back and the notifications.</summary>
    Rect Middle => new(Screen.Bounds.Width * 0.08, Screen.Bounds.Height * 0.08, Screen.Bounds.Width * 0.84, Screen.Bounds.Height * 0.84);

    /// <summary>At the mouse, or as near as leaves the finger some way to go.</summary>
    Point StartOf(Point at, Vector step)
    {
        var m = Middle;
        // A very narrow phone has less room than that from side to side.
        var room = Math.Min(Tall * 0.15, Math.Min(m.Width, m.Height) / 2);
        return new(Along(at.X, step.X, m.Left, m.Right), Along(at.Y, step.Y, m.Top, m.Bottom));
        double Along(double v, double d, double from, double to) => Math.Clamp(v, d < 0 ? from + room : from, d > 0 ? to - room : to);
    }

    void LiftWheel()
    {
        if (_finger is not { } p) return;
        _finger = null;
        if (DataContext is not null) Touch(p, false);
    }

    /// <summary>The mouse and the wheel are the same finger.</summary>
    void StopWheel() { _wheel = default; LiftWheel(); }

    void LiftMouse()
    {
        if (!_touching) return;
        _touching = false;
        if (DataContext is not null) Touch(_lastPoint, false);
    }

    Vector _wheel;
    Point _wheelAt;
    Point? _finger;
    long _lastWheel;
    bool _scrolling;

    // ---- live screen ----
    CancellationTokenSource? _resized;
    (int, int) _streaming;

    (int Width, int Height) StreamSize()
    {
        double w = Vm.ScreenSize.Width, h = Vm.ScreenSize.Height;
        var shown = Math.Max(Stage.Bounds.Width, Stage.Bounds.Height) * RenderScaling / Math.Max(w, h);
        return ScaledFor((int)w, (int)h, shown);
    }

    /// <summary>In steps, so that dragging the window's edge does not restart the picture all the time.</summary>
    public static (int Width, int Height) ScaledFor(int width, int height, double shown)
    {
        var step = shown <= 0.5 ? 0.5 : shown <= 0.75 ? 0.75 : 1;
        return ((int)(width * step) / 2 * 2, (int)(height * step) / 2 * 2);
    }

    void CheckStreamSize()
    {
        if (_resized is not { } r || StreamSize() == _streaming) return;
        try { r.Cancel(); } catch (ObjectDisposedException) { }
    }

    async Task StreamAsync(RunInfo run, CancellationToken ct)
    {
        // After a restart by the watchdog the loop of the engine before must end, also when it is just waiting for its next try.
        var mine = ++_stream;
        // The engine opens its control port a little after it starts, and can drop it during a restart.
        while (!ct.IsCancellationRequested && mine == _stream)
        {
            ScreenClient? client = null;
            try
            {
                client = new ScreenClient(run.GrpcPort, Discovery.Token(Vm.Paths, run.GrpcPort));
                _screen = Vm.Client = client;
                _ = CopyFromAndroidAsync(client, ct);
                // Only as many pixels as the window shows: a small window then costs a fraction of the work.
                while (!ct.IsCancellationRequested)
                {
                    using var size = _resized = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var (w, h) = _streaming = StreamSize();
                    try { await foreach (var f in client.FramesAsync(w, h, size.Token)) Show(f); }
                    catch (Exception e) when (e is RpcException or OperationCanceledException && size.IsCancellationRequested && !ct.IsCancellationRequested) { continue; }
                    if (!size.IsCancellationRequested) break;
                }
            }
            catch (Exception e) when (e is RpcException or OperationCanceledException or ObjectDisposedException or IOException or HttpRequestException) { }
            finally { client?.Dispose(); }
            try { await Task.Delay(500, ct); } catch (OperationCanceledException) { return; }
        }
    }

    int _stream;

    public void Show(Frame f)
    {
        if (_bitmap is null || _bitmap.PixelSize.Width != f.Width || _bitmap.PixelSize.Height != f.Height)
            Screen.Source = _bitmap = new(new PixelSize(f.Width, f.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        var rgba = f.Rgba.Span;
        if (!MemoryMarshal.TryGetArray(f.Rgba, out var pixels)) pixels = new(f.Rgba.ToArray());
        using (var fb = _bitmap.Lock())
            for (var y = 0; y < f.Height; y++)
                Marshal.Copy(pixels.Array!, pixels.Offset + y * f.Width * 4, fb.Address + y * fb.RowBytes, f.Width * 4);
        Screen.InvalidateVisual();
        if (_sawPicture) return;
        for (var i = 0; i < rgba.Length; i += 4 * 97)
            if (rgba[i] + rgba[i + 1] + rgba[i + 2] > 30) { _sawPicture = true; return; }
    }
    bool _sawPicture;

    /// <summary>Some graphics drivers draw nothing at all. Then the person should learn what to change, not stare at black.</summary>
    async Task WarnIfBlackAsync()
    {
        var watch = ++_blackWatch;
        await Task.Delay(TimeSpan.FromSeconds(25));
        if (watch != _blackWatch || DataContext is not MainViewModel { IsRunning: true } vm) return;
        if (!_sawPicture) { vm.WarnBlack(); return; }
        // Chrome alone may stay black. "Chrome fix" and "Without GPU" already avoid what causes that.
        for (var black = 0; watch == _blackWatch && vm is { IsRunning: true, Config.Gpu: "host" or "auto" }; await Task.Delay(TimeSpan.FromSeconds(5)))
        {
            black = IsActive && LooksBlack() ? black + 1 : 0;
            // A page may load, and a film may begin in the dark, but not for so long.
            // Something else that is black, such as a game or a sleeping phone, is asked about once a minute only.
            if (black % 12 == 3 && await vm.WarnBlackChromeAsync()) return;
        }
    }
    int _blackWatch;

    bool LooksBlack()
    {
        if (_bitmap is not { } b) return false;
        using var fb = b.Lock();
        return IsBlack(fb.Address, fb.Size.Width, fb.Size.Height, fb.RowBytes);
    }

    /// <summary>Black between Android's own bars, which are at the short or at the long sides. A dark page still shows Chrome's grey bar or some text. Nothing is copied, and most pictures are done with the first dot.</summary>
    public static bool IsBlack(IntPtr rgba, int width, int height, int rowBytes)
    {
        for (var y = height * 6 / 100; y < height * 94 / 100; y += 2)
            for (var x = width * 6 / 100; x < width * 94 / 100; x += 3)
                if ((Marshal.ReadInt32(rgba, y * rowBytes + x * 4) & 0xF8F8F8) != 0) return false;
        return true;
    }

    void Touch(Point p, bool down)
    {
        if (Screen.Bounds.Width <= 0 || Screen.Bounds.Height <= 0) return;
        _lastPoint = p;
        Vm.Input(new() { X = Math.Clamp(p.X / Screen.Bounds.Width, 0, 1), Y = Math.Clamp(p.Y / Screen.Bounds.Height, 0, 1), Down = down });
    }

    static string? KeyName(Key k) => k switch
    {
        Key.Enter => "Enter", Key.Back => "Backspace", Key.Escape => "GoBack", Key.Tab => "Tab", Key.Delete => "Delete",
        Key.Left => "ArrowLeft", Key.Right => "ArrowRight", Key.Up => "ArrowUp", Key.Down => "ArrowDown",
        Key.Home => "GoHome", Key.BrowserBack => "GoBack", _ => null,
    };

    /// <summary>The key for Android together with Ctrl and Shift, for example "Ctrl+C". Null for what arrives as text.</summary>
    public static string? KeyFor(Key k, KeyModifiers held)
    {
        var name = KeyName(k);
        // AltGr is Ctrl and Alt together, and writes letters such as @.
        if (held.HasFlag(KeyModifiers.Alt)) return name;
        var ctrl = held.HasFlag(KeyModifiers.Control) || OperatingSystem.IsMacOS() && held.HasFlag(KeyModifiers.Meta);
        if (ctrl) name ??= k is >= Key.A and <= Key.Z ? k.ToString() : k is >= Key.D0 and <= Key.D9 ? k.ToString()[1..] : null;
        // Someone who writes capitals and corrects one still holds Shift, and wants a plain Backspace.
        var shift = held.HasFlag(KeyModifiers.Shift) && (ctrl || k != Key.Back);
        return name is null or "GoBack" or "GoHome" ? name : (ctrl ? "Ctrl+" : "") + (shift ? "Shift+" : "") + name;
    }

    void OnNavKey(object? sender, RoutedEventArgs e) => Vm.Input(new() { Key = (string)((Button)sender!).Tag! });

    // ---- files ----
    static List<string> Paths(IEnumerable<IStorageItem>? items) =>
        [.. (items ?? []).Select(i => i.TryGetLocalPath()).OfType<string>()];

    async void OnPickApk(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Android APK") { Patterns = ["*.apk", "*.apks", "*.xapk", "*.apkm"] }],
        });
        await Vm.TakeFilesAsync(Paths(files));
    }

    // ---- borderless window ----
    WindowEdge? EdgeAt(Point p)
    {
        // The handle is for moving, up to its upper border.
        if (WindowState != WindowState.Normal || Handle.IsPointerOver) return null;
        bool l = p.X < Edge, r = p.X > Bounds.Width - Edge, t = p.Y < Edge, b = p.Y > Bounds.Height - Edge;
        return (l, r, t, b) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest, (_, true, true, _) => WindowEdge.NorthEast,
            (true, _, _, true) => WindowEdge.SouthWest, (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.West, (_, true, _, _) => WindowEdge.East,
            (_, _, true, _) => WindowEdge.North, (_, _, _, true) => WindowEdge.South, _ => null,
        };
    }

    static Cursor CursorFor(WindowEdge? e) => e switch
    {
        WindowEdge.NorthWest or WindowEdge.SouthEast => Diagonal1, WindowEdge.NorthEast or WindowEdge.SouthWest => Diagonal2,
        WindowEdge.West or WindowEdge.East => Horizontal, WindowEdge.North or WindowEdge.South => Vertical, _ => Cursor.Default,
    };
    static readonly Cursor Diagonal1 = new(StandardCursorType.TopLeftCorner), Diagonal2 = new(StandardCursorType.TopRightCorner),
        Move = new(StandardCursorType.SizeAll), Horizontal = new(StandardCursorType.SizeWestEast), Vertical = new(StandardCursorType.SizeNorthSouth);

    void OnEdgePressed(object? sender, PointerPressedEventArgs e)
    {
        if (EdgeAt(e.GetPosition(this)) is not { } edge || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        BeginResizeDrag(edge, e);
        e.Handled = true;
    }

    void OnDrag(object? sender, PointerPressedEventArgs e)
    {
        if (WindowState != WindowState.FullScreen && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && EdgeAt(e.GetPosition(this)) is null) BeginMoveDrag(e);
    }

    void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnClose(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.CloseReason == WindowCloseReason.OSShutdown) AppUpdater.Shared.PcIsEnding = true;
        if (_closing || DataContext is not MainViewModel { Phase: Phase.Booting or Phase.Running or Phase.Stopping } vm) return;
        // Let Android save its snapshot first so the next start is quick.
        e.Cancel = true;
        _closing = true;
        _ = vm.ShutDownAsync().ContinueWith(_ => Dispatcher.UIThread.Post(Close), TaskScheduler.Default);
    }
}
