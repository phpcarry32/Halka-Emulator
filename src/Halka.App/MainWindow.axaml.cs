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
    const double PanelWidth = 320, RailWidth = 60, HandleHeight = 36;
    ScreenClient? _screen;
    WriteableBitmap? _bitmap;
    bool _touching, _closing, _swallowText;
    Point _lastPoint;
    long _lastMove;

    MainViewModel Vm => (MainViewModel)DataContext!;

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Rail.Classes.Set("low", e.NewSize.Height < 600);
        Handle.PointerPressed += (s, e) => { if (e.ClickCount == 2) ToggleFullScreen(); else OnDrag(s, e); };
        // There is no title bar: the handle and the rail always drag the window, and so does the screen area while Android is off.
        Rail.PointerPressed += OnDrag;
        Stage.PointerPressed += (s, e) => { if (!Vm.IsRunning) OnDrag(s, e); };
        AddHandler(PointerPressedEvent, OnEdgePressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) => Cursor = EdgeAt(e.GetPosition(this)) is null && Handle.IsPointerOver ? Move : CursorFor(EdgeAt(e.GetPosition(this))), RoutingStrategies.Tunnel);
        Screen.PointerPressed += (_, e) =>
        {
            if (!Vm.IsRunning) return;
            Screen.Focus();
            // As on other emulators, the right mouse button is Back.
            if (e.GetCurrentPoint(Screen).Properties.IsRightButtonPressed) { Vm.Input(new() { Key = "GoBack" }); return; }
            var p = e.GetPosition(Screen);
            if (Vm.PickSpot(p.X / Screen.Bounds.Width, p.Y / Screen.Bounds.Height)) return;
            _touching = true;
            e.Pointer.Capture(Screen);
            Touch(p, true);
        };
        Screen.PointerCaptureLost += (_, _) => { if (_touching) { _touching = false; Touch(_lastPoint, false); } };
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
            if (e.Key == Key.V && (e.KeyModifiers == KeyModifiers.Control || OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta)) { e.Handled = true; _ = PasteAsync(); return; }
            if (Vm.MappedKey(e.Key.ToString(), true)) { _swallowText = true; e.Handled = true; return; }
            _swallowText = false;
            if (KeyName(e.Key) is { } k) { e.Handled = true; Vm.Input(new() { Key = k }); }
        };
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
        Activated += (_, _) => GiveWay();
        Deactivated += (_, _) => { GiveWay(); if (DataContext is MainViewModel vm) vm.ReleaseKeys(); };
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
        vm.Disconnected += () => { _screen?.Dispose(); _screen = null; vm.Client = null; Screen.Source = null; _bitmap = null; };
        vm.PropertyChanged += (_, e) =>
        {
            // The panel grows the window instead of squeezing the phone screen.
            if (e.PropertyName == nameof(MainViewModel.PanelOpen)) FitPanel(vm.PanelOpen);
            if (e.PropertyName == nameof(MainViewModel.Rotation)) Turn(vm.Rotation);
            if (e.PropertyName == nameof(MainViewModel.IsRunning) && vm.IsRunning) { GiveWay(); FitScreen(); _ = WarnIfBlackAsync(); }
        };
    }

    /// <summary>The space the taskbar leaves free, with a small margin.</summary>
    Size Room() => Screens.ScreenFromWindow(this) is { } s ? new Size(s.WorkingArea.Width / s.Scaling, s.WorkingArea.Height / s.Scaling) * 0.94 : new Size(1366, 768);

    /// <summary>Small laptop screens are lower than the usual window.</summary>
    public static double HeightFor(double wanted, double room, double least) => Math.Max(least, Math.Min(wanted, room));

    /// <summary>Moves the window just enough that its close button and panel are never outside the screen.</summary>
    void KeepOnScreen()
    {
        if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } s) return;
        Position = Inside(Position, PixelSize.FromSize(new Size(Width, Height), s.Scaling), s.WorkingArea);
    }

    public static PixelPoint Inside(PixelPoint at, PixelSize size, PixelRect area) => new(
        Math.Max(area.X, Math.Min(at.X, area.Right - size.Width)), Math.Max(area.Y, Math.Min(at.Y, area.Bottom - size.Height)));

    bool _panelShown;
    void FitPanel(bool open)
    {
        if (open == _panelShown) return;
        _panelShown = open;
        _settled = new(Width - RailWidth - (open ? 0 : PanelWidth), Height - HandleHeight);
        MinWidth = open ? 300 + PanelWidth : 300;
        Width = Math.Max(MinWidth, Width + (open ? PanelWidth : -PanelWidth));
        KeepOnScreen();
    }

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
    double Shape => DataContext is MainViewModel { Config: { Width: > 0, Height: > 0 } c }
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
    void Take(double height)
    {
        if (Shape < 1) height = Math.Max(MinHeight - HandleHeight, height);
        (Width, Height) = (Extra + height * Shape, Math.Max(MinHeight, height + HandleHeight));
        _settled = new(Width - Extra, Height - HandleHeight);
        KeepOnScreen();
    }

    /// <summary>The two buttons on the handle, for everyone who does not find or like the edges.</summary>
    void OnResize(object? sender, RoutedEventArgs e)
    {
        if (WindowState != WindowState.Normal) return;
        var room = Room() / 0.94;
        var larger = (string)((Button)sender!).Tag! == "1";
        var height = (Width - Extra) / Shape * (larger ? 1.12 : 1 / 1.12);
        // On its side the phone may become quite small, but not smaller than the handle.
        Take(Math.Max(MinWidth / Math.Max(1, Shape), Math.Min(height, Math.Min(room.Height - HandleHeight, (room.Width - Extra) / Shape))));
        Remember();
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
        if (_unfitted && WindowState == WindowState.Normal) FitScreen();
        var full = WindowState == WindowState.FullScreen;
        Stage.CornerRadius = new(full ? 0 : 28);
        ShapeStage();
        Root.Background = full ? Avalonia.Media.Brushes.Black : null;
    }

    void ToggleFullScreen() => WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
    void OnFullScreen(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    /// <summary>Pastes only when asked: the PC's clipboard may hold passwords, so it is never shared on its own.</summary>
    async Task PasteAsync()
    {
        if (_screen is not { } s || Clipboard is not { } c || await c.TryGetTextAsync() is not { Length: > 0 } text) return;
        try { await s.SetClipboardAsync(text); } catch (Exception e) when (e is RpcException or ObjectDisposedException) { return; }
        await Vm.PressKeyCommand.ExecuteAsync("paste");
    }

    /// <summary>Text copied inside Android reaches the PC while this window is the one in use.</summary>
    async Task CopyFromAndroidAsync(ScreenClient client, CancellationToken ct)
    {
        try
        {
            await foreach (var text in client.ClipboardAsync(ct))
                if (IsActive && text.Length > 0 && Clipboard is { } c) await c.SetTextAsync(text);
        }
        catch (Exception e) when (e is RpcException or OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>One notch of the wheel becomes a short swipe.</summary>
    async void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!Vm.IsRunning || _touching || _scrolling) return;
        _scrolling = true;
        var p = e.GetPosition(Screen);
        // Turned pictures scroll along their own axis.
        var step = Vm.Rotation switch { 1 => new Point(-1, 0), 2 => new Point(0, -1), 3 => new Point(1, 0), _ => new Point(0, 1) } * (Math.Sign(e.Delta.Y) * Screen.Bounds.Height * 0.02);
        Touch(p, true);
        for (var i = 0; i < 6; i++) { p += step; Touch(p, true); await Task.Delay(12); }
        Touch(p, false);
        _scrolling = false;
    }
    bool _scrolling;

    // ---- live screen ----
    CancellationTokenSource? _resized;
    (int, int) _streaming;

    (int Width, int Height) StreamSize()
    {
        double w = Vm.Config.Width, h = Vm.Config.Height;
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
        // The engine opens its control port a little after it starts, and can drop it during a restart.
        while (!ct.IsCancellationRequested)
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
            if (_screen != client) return;
            try { await Task.Delay(500, ct); } catch (OperationCanceledException) { return; }
        }
    }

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
        await Task.Delay(TimeSpan.FromSeconds(25));
        if (!_sawPicture && DataContext is MainViewModel { IsRunning: true } vm) vm.WarnBlack();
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
        Key.Home => "GoHome", _ => null,
    };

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
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && EdgeAt(e.GetPosition(this)) is null) BeginMoveDrag(e);
    }

    void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnClose(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || DataContext is not MainViewModel { Phase: Phase.Booting or Phase.Running or Phase.Stopping } vm) return;
        // Let Android save its snapshot first so the next start is quick.
        e.Cancel = true;
        _closing = true;
        _ = vm.ShutDownAsync().ContinueWith(_ => Dispatcher.UIThread.Post(Close), TaskScheduler.Default);
    }
}
