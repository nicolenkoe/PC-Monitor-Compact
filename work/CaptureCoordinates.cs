using System;
using System.Drawing;
using System.Runtime.InteropServices;

internal sealed class CaptureCoordinates : IDisposable
{
    const uint MonitorDefaultToNearest = 2;
    readonly IntPtr previous;
    readonly bool holdUi;

    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
        internal Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        internal int Size;
        internal NativeRect Monitor, Work;
        internal int Flags;
    }

    internal CaptureCoordinates()
    {
        holdUi = System.Threading.Thread.CurrentThread.ManagedThreadId == WidgetUiCoordinates.UiThread
            && WidgetUiCoordinates.UiThread != 0;
        if (holdUi)
        {
            previous = IntPtr.Zero;
            return; // Switching the widget thread shrinks and shifts its window.
        }
        previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); // Per-monitor V2
        if (previous == IntPtr.Zero)
            previous = SetThreadDpiAwarenessContext(new IntPtr(-3)); // Per-monitor V1
        if (previous == IntPtr.Zero)
            throw new InvalidOperationException("Не удалось получить физические координаты экрана.");
    }

    internal static Rectangle VirtualScreen
    {
        get { return new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77),
            GetSystemMetrics(78), GetSystemMetrics(79)); }
    }

    internal static Rectangle CurrentMonitor()
    {
        Point cursor;
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        if (GetCursorPos(out cursor) && GetMonitorInfo(MonitorFromPoint(cursor, MonitorDefaultToNearest), ref info))
            return info.Monitor.Bounds;
        return VirtualScreen;
    }

    public void Dispose()
    {
        if (holdUi || previous == IntPtr.Zero) return;
        SetThreadDpiAwarenessContext(previous);
    }
}
