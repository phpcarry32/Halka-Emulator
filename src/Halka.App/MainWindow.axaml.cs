using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
    const double PanelWidth = 292;
    ScreenClient? _screen;
    WriteableBitmap? _bitmap;
    bool _touching, _closing;
    long _lastMove;

    MainViewModel Vm => (MainViewModel)DataContext!;

    public MainWindow()
    {
        InitializeComponent();
        // There is no title bar: the rail always drags the window, and so does the screen area while Android is off.
        Rail.PointerPressed += OnDrag;
        Stage.PointerPressed += (s, e) => { if (!Vm.IsRunning) OnDrag(s, e); };
        AddHandler(PointerPressedEvent, OnEdgePressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) => Cursor = CursorFor(EdgeAt(e.GetPosition(this))), RoutingStrategies.Tunnel);
        Screen.PointerPressed += (_, e) => { if (!Vm.IsRunning) return; _touching = true; e.Pointer.Capture(Screen); Screen.Focus(); Touch(e.GetPosition(Screen), true); };
        Screen.PointerMoved += (_, e) =>
        {
            // Mice report up to 1000 times a second; the device only needs about 120.
            if (!_touching || Environment.TickCount64 - _lastMove < 8) return;
            _lastMove = Environment.TickCount64;
            Touch(e.GetPosition(Screen), true);
        };
        Screen.PointerReleased += (_, e) => { if (_touching) { _touching = false; Touch(e.GetPosition(Screen), false); } };
        Screen.KeyDown += (_, e) => { if (KeyName(e.Key) is { } k) { e.Handled = true; Send(s => s.KeyAsync(k)); } };
        Screen.TextInput += (_, e) => { if (e.Text is { Length: > 0 } t && !char.IsControl(t[0])) Send(s => s.TextAsync(t)); };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = Vm.IsRunning ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) => _ = Vm.InstallAsync(Paths(e.DataTransfer.TryGetFiles())));
        DataContextChanged += (_, _) => Hook();
    }

    void Hook()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.Connected += (r, ct) => _ = StreamAsync(r, ct);
        vm.Disconnected += () => { _screen?.Dispose(); _screen = null; Screen.Source = null; _bitmap = null; };
        vm.PropertyChanged += (_, e) =>
        {
            // The panel grows the window instead of squeezing the phone screen.
            if (e.PropertyName == nameof(MainViewModel.PanelOpen)) FitPanel(vm.PanelOpen);
        };
    }

    bool _panelShown;
    void FitPanel(bool open)
    {
        if (open == _panelShown) return;
        _panelShown = open;
        MinWidth = open ? 350 + PanelWidth : 350;
        Width = Math.Max(MinWidth, Width + (open ? PanelWidth : -PanelWidth));
    }

    // ---- live screen ----
    async Task StreamAsync(RunInfo run, CancellationToken ct)
    {
        // The engine opens its control port a little after it starts, and can drop it during a restart.
        while (!ct.IsCancellationRequested)
        {
            ScreenClient? client = null;
            try
            {
                client = new ScreenClient(run.GrpcPort, ScreenClient.FindToken(run.GrpcPort));
                _screen = client;
                await foreach (var f in client.FramesAsync(Vm.Config.Width, Vm.Config.Height, ct)) Show(f);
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
        using (var fb = _bitmap.Lock())
            for (var y = 0; y < f.Height; y++)
                Marshal.Copy(f.Rgba, y * f.Width * 4, fb.Address + y * fb.RowBytes, f.Width * 4);
        Screen.InvalidateVisual();
    }

    void Touch(Point p, bool down)
    {
        if (Screen.Bounds.Width <= 0 || Screen.Bounds.Height <= 0) return;
        var x = (int)Math.Clamp(p.X / Screen.Bounds.Width * Vm.Config.Width, 0, Vm.Config.Width - 1);
        var y = (int)Math.Clamp(p.Y / Screen.Bounds.Height * Vm.Config.Height, 0, Vm.Config.Height - 1);
        Send(s => s.TouchAsync(x, y, down));
    }

    async void Send(Func<ScreenClient, Task> action)
    {
        if (_screen is not { } s) return;
        // A lost tap is harmless; the stream loop and the watchdog deal with a dead connection.
        try { await action(s); }
        catch (Exception e) when (e is RpcException or OperationCanceledException or ObjectDisposedException) { }
    }

    static string? KeyName(Key k) => k switch
    {
        Key.Enter => "Enter", Key.Back => "Backspace", Key.Escape => "GoBack", Key.Tab => "Tab", Key.Delete => "Delete",
        Key.Left => "ArrowLeft", Key.Right => "ArrowRight", Key.Up => "ArrowUp", Key.Down => "ArrowDown",
        Key.Home => "GoHome", _ => null,
    };

    void OnNavKey(object? sender, RoutedEventArgs e) => Send(s => s.KeyAsync((string)((Button)sender!).Tag!));

    // ---- files ----
    static List<string> Paths(IEnumerable<IStorageItem>? items) =>
        [.. (items ?? []).Select(i => i.TryGetLocalPath()).OfType<string>()];

    async void OnPickApk(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Android APK") { Patterns = ["*.apk"] }],
        });
        await Vm.InstallAsync(Paths(files));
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
        Horizontal = new(StandardCursorType.SizeWestEast), Vertical = new(StandardCursorType.SizeNorthSouth);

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
        if (_closing || DataContext is not MainViewModel { IsLive: true } vm) return;
        // Let Android save its snapshot first so the next start is quick.
        e.Cancel = true;
        _closing = true;
        _ = vm.ShutDownAsync().ContinueWith(_ => Dispatcher.UIThread.Post(Close), TaskScheduler.Default);
    }
}
