using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SinhalaTranslator;

/// <summary>
/// Full-screen crosshair layer over a frozen picture of the screen. The user drags a box;
/// <see cref="Result"/> gives that box in snapshot pixels, or null if they cancelled.
/// </summary>
public partial class SelectionOverlay : Window
{
    private const int MinimumSizePx = 8;

    private readonly ScreenSnapshot _snapshot;
    private readonly TaskCompletionSource<Int32Rect?> _result = new();
    private Point? _dragStart;
    private Rect _selection = Rect.Empty;

    public Task<Int32Rect?> Result => _result.Task;

    public SelectionOverlay(ScreenSnapshot snapshot)
    {
        InitializeComponent();
        _snapshot = snapshot;
        Snapshot.Source = snapshot.ToBitmapSource();

        // A first guess in WPF units; the exact pixel bounds are applied once the window exists.
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        SourceInitialized += (_, _) => CoverAllMonitors();
        DpiChanged += (_, _) => CoverAllMonitors();
        Loaded += OnLoaded;
        Root.SizeChanged += (_, _) =>
        {
            UpdateVeil();
            if (Hint.Visibility == Visibility.Visible) PlaceHintOnCursorMonitor();
        };

        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonUp += (_, _) => Finish(null);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(null); };
        Deactivated += (_, _) => Finish(null);   // the user switched away: never leave a screen-sized window behind
        Closed += (_, _) => _result.TrySetResult(null);
    }

    /// <summary>Places the window over every monitor in exact physical pixels.</summary>
    private void CoverAllMonitors()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var b = _snapshot.Bounds;
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, b.X, b.Y, b.Width, b.Height, Native.SWP_NOACTIVATE);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        CoverAllMonitors();
        Activate();
        Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Focus();
        UpdateVeil();
        PlaceHintOnCursorMonitor();
    }

    /// <summary>Puts the instructions at the top centre of the monitor the mouse is on.</summary>
    private void PlaceHintOnCursorMonitor()
    {
        Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var b = _snapshot.Bounds;
        var monitor = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(b.X, b.Y, b.Width, b.Height);
        if (Native.GetCursorPos(out var cursor))
            monitor = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)).Bounds;

        var unitsPerPixel = Root.ActualWidth / b.Width;
        var centreX = (monitor.X + monitor.Width / 2.0 - b.X) * unitsPerPixel;
        var topY = (monitor.Y - b.Y) * unitsPerPixel + 24;
        Canvas.SetLeft(Hint, centreX - Hint.DesiredSize.Width / 2);
        Canvas.SetTop(Hint, topY);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(Root);
        _selection = new Rect(_dragStart.Value, _dragStart.Value);
        CaptureMouse();
        Hint.Visibility = Visibility.Collapsed;
        SelectionBorder.Visibility = Visibility.Visible;
        UpdateSelectionVisuals();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is null) return;
        _selection = new Rect(_dragStart.Value, e.GetPosition(Root));
        UpdateSelectionVisuals();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart is null) return;
        ReleaseMouseCapture();
        _dragStart = null;

        var pixels = ToSnapshotPixels(_selection);
        if (pixels.Width < MinimumSizePx || pixels.Height < MinimumSizePx)
        {
            // A click or a tiny drag: forget it and let the user try again.
            _selection = Rect.Empty;
            SelectionBorder.Visibility = Visibility.Collapsed;
            SizeLabel.Visibility = Visibility.Collapsed;
            Hint.Visibility = Visibility.Visible;
            UpdateVeil();
            return;
        }
        Finish(pixels);
    }

    /// <summary>
    /// WPF units to snapshot pixels. The image fills the window exactly, so a simple ratio works
    /// on any mix of monitor scaling settings.
    /// </summary>
    private Int32Rect ToSnapshotPixels(Rect r)
    {
        var sx = _snapshot.Bounds.Width / Root.ActualWidth;
        var sy = _snapshot.Bounds.Height / Root.ActualHeight;
        var x = (int)Math.Floor(r.X * sx);
        var y = (int)Math.Floor(r.Y * sy);
        var right = (int)Math.Ceiling(r.Right * sx);
        var bottom = (int)Math.Ceiling(r.Bottom * sy);
        x = Math.Clamp(x, 0, _snapshot.Bounds.Width);
        y = Math.Clamp(y, 0, _snapshot.Bounds.Height);
        right = Math.Clamp(right, x, _snapshot.Bounds.Width);
        bottom = Math.Clamp(bottom, y, _snapshot.Bounds.Height);
        return new Int32Rect(x, y, right - x, bottom - y);
    }

    private void UpdateSelectionVisuals()
    {
        Canvas.SetLeft(SelectionBorder, _selection.X);
        Canvas.SetTop(SelectionBorder, _selection.Y);
        SelectionBorder.Width = _selection.Width;
        SelectionBorder.Height = _selection.Height;

        var bigEnough = _selection.Width > 24 && _selection.Height > 12;
        SizeLabel.Visibility = bigEnough ? Visibility.Visible : Visibility.Collapsed;
        if (bigEnough)
        {
            Canvas.SetLeft(SizeLabel, _selection.X);
            var below = _selection.Bottom + 8;
            Canvas.SetTop(SizeLabel, below + 28 < Root.ActualHeight ? below : _selection.Y - 32);
        }
        UpdateVeil();
    }

    private void UpdateVeil()
    {
        var group = new GeometryGroup { FillRule = FillRule.EvenOdd };
        group.Children.Add(new RectangleGeometry(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight)));
        if (!_selection.IsEmpty && _selection.Width > 0 && _selection.Height > 0)
            group.Children.Add(new RectangleGeometry(_selection));
        Veil.Data = group;
    }

    private void Finish(Int32Rect? result)
    {
        if (_result.Task.IsCompleted) return;
        _result.TrySetResult(result);
        Close();
    }
}
