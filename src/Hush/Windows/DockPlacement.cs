using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;

namespace Hush.Windows;

internal enum DockEdge { Bottom, Left, Right }

// Offset is the center of the dock along the monitor's work area, independent of DPI.
internal sealed record DockPosition(DockEdge Edge = DockEdge.Bottom, double Offset = 0.5, string Monitor = "")
{
    public bool IsValid() => Enum.IsDefined(Edge) && Offset is >= 0 and <= 1
        && Monitor is { Length: <= 128 } && !Array.Exists(Monitor.ToCharArray(), char.IsControl);

    public Point Locate(Rectangle area, Size size, int inset)
    {
        int x = Edge switch
        {
            DockEdge.Left => area.Left,
            DockEdge.Right => area.Right,
            _ => area.Left + (int)Math.Round(area.Width * Offset - size.Width / 2.0)
        };
        int y = Edge == DockEdge.Bottom ? area.Bottom
            : area.Top + (int)Math.Round(area.Height * Offset - size.Height / 2.0);
        return Clamp(area, size, new Point(x, y), inset);
    }

    internal static Point Clamp(Rectangle area, Size size, Point origin, int inset = 0)
    {
        static int Fit(int value, int start, int space, int margin)
        {
            if (space <= 0)
                return start;
            int padding = Math.Min(space / 2, margin);
            return Math.Clamp(value, start + padding, start + space - padding);
        }
        return new Point(Fit(origin.X, area.Left, area.Width - size.Width, inset),
            Fit(origin.Y, area.Top, area.Height - size.Height, inset));
    }

    internal static DockPosition Snap(Rectangle area, Point pointer, Rectangle dock, string monitor)
    {
        int left = pointer.X - area.Left;
        int right = area.Right - pointer.X;
        int bottom = area.Bottom - pointer.Y;
        var edge = bottom <= Math.Min(left, right) ? DockEdge.Bottom
            : left < right ? DockEdge.Left : DockEdge.Right;
        double offset = edge == DockEdge.Bottom
            ? (dock.Left + dock.Width / 2.0 - area.Left) / Math.Max(1, area.Width)
            : (dock.Top + dock.Height / 2.0 - area.Top) / Math.Max(1, area.Height);
        return new DockPosition(edge, Math.Clamp(offset, 0, 1), monitor);
    }
}

internal sealed class DockPlacement : IDisposable
{
    private readonly Window _window;
    private readonly FrameworkElement _grip;
    private readonly DispatcherTimer _drag;
    private HwndSource? _source;
    private DockPosition _position = new();
    private Point _start;
    private System.Windows.Point _grab;
    private int _primaryButton;
    private bool _moved;

    public event Action<DockPosition>? Moved;
    public event Action? Clicked;

    public DockPlacement(Window window, FrameworkElement grip)
    {
        _window = window;
        _grip = grip;
        // An inactive window cannot reliably capture the mouse beyond its own bounds.
        // Follow the pointer only during a grip drag, without activating the dock.
        _drag = new DispatcherTimer(DispatcherPriority.Input, window.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(15)
        };
        _drag.Tick += Drag;
        grip.PreviewMouseLeftButtonDown += StartDrag;
        window.SourceInitialized += Attach;
        window.IsVisibleChanged += VisibilityChanged;
        window.SizeChanged += SizeChanged;
        window.Closed += Closed;
        if (PresentationSource.FromVisual(window) is HwndSource)
            Attach(window, EventArgs.Empty);
    }

    public void Apply(DockPosition position)
    {
        _position = position.IsValid() ? position : new DockPosition();
        Place();
    }

    private void Attach(object? sender, EventArgs e)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle);
        _source?.AddHook(DisplayChanged);
        Place();
    }

    private nint DisplayChanged(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int displayChange = 0x7E, dpiChanged = 0x02E0, settingChange = 0x1A;
        if (message is displayChange or dpiChanged or settingChange)
            _window.Dispatcher.InvokeAsync(Place, DispatcherPriority.Loaded);
        return 0;
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_window.IsVisible)
            Place();
        else
            _drag.Stop();
    }

    private void SizeChanged(object sender, SizeChangedEventArgs e) => Place();

    private Size PixelSize(DpiScale dpi) => new(
        (int)Math.Ceiling(_window.ActualWidth * dpi.DpiScaleX),
        (int)Math.Ceiling(_window.ActualHeight * dpi.DpiScaleY));

    private void Place()
    {
        if (_source == null || !_window.IsVisible || _drag.IsEnabled || _window.ActualWidth <= 0)
            return;
        var screen = Array.Find(Forms.Screen.AllScreens, s =>
            string.Equals(s.DeviceName, _position.Monitor, StringComparison.OrdinalIgnoreCase))
            ?? Forms.Screen.PrimaryScreen;
        if (screen == null)
            return;

        var dpi = VisualTreeHelper.GetDpi(_window);
        Move(_position.Locate(screen.WorkingArea, PixelSize(dpi), (int)Math.Round(12 * dpi.DpiScaleX)));
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        _grab = e.GetPosition(_window);
        _start = Forms.Cursor.Position;
        _primaryButton = Forms.SystemInformation.MouseButtonsSwapped ? 0x02 : 0x01;
        _moved = false;
        _drag.Start();
        e.Handled = true;
    }

    private void Drag(object? sender, EventArgs e)
    {
        bool released = !KeyboardState.IsDown(_primaryButton);
        if (released)
            _drag.Stop();
        var pointer = Forms.Cursor.Position;
        if (!_moved && Math.Abs(pointer.X - _start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pointer.Y - _start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            if (released)
                Clicked?.Invoke();
            return;
        }

        _moved = true;
        var screen = Forms.Screen.FromPoint(pointer);
        var dpi = VisualTreeHelper.GetDpi(_window);
        var size = PixelSize(dpi);
        var origin = new Point(pointer.X - (int)Math.Round(_grab.X * dpi.DpiScaleX),
            pointer.Y - (int)Math.Round(_grab.Y * dpi.DpiScaleY));
        var location = DockPosition.Clamp(screen.WorkingArea, size, origin);
        if (!released)
        {
            Move(location);
            return;
        }

        _position = DockPosition.Snap(screen.WorkingArea, pointer, new Rectangle(location, size), screen.DeviceName);
        Moved?.Invoke(_position);
        Place();
    }

    private void Move(Point location)
    {
        const uint noResize = 1, noZOrder = 4, noActivate = 16;
        if (_source is { IsDisposed: false } source &&
            !SetWindowPos(source.Handle, 0, location.X, location.Y, 0, 0, noResize | noZOrder | noActivate))
            Trace.TraceWarning("Dock placement failed (Win32 {0}).", Marshal.GetLastWin32Error());
    }

    private void Closed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        _drag.Stop();
        _drag.Tick -= Drag;
        _grip.PreviewMouseLeftButtonDown -= StartDrag;
        _window.SourceInitialized -= Attach;
        _window.IsVisibleChanged -= VisibilityChanged;
        _window.SizeChanged -= SizeChanged;
        _window.Closed -= Closed;
        if (_source is { IsDisposed: false })
            _source.RemoveHook(DisplayChanged);
        _source = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
