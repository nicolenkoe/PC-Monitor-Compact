using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal sealed class WidgetWindowBounds : IDisposable
{
    readonly Form widget;
    readonly IntPtr handle;
    readonly Rectangle original;
    readonly Rectangle physical;
    readonly Thread guard;
    volatile bool stop;
    internal Rectangle Original { get { return original; } }
    readonly Dictionary<IntPtr, Rectangle> children = new Dictionary<IntPtr, Rectangle>();

    const uint PositionFlags = 0x0010 | 0x0004 | 0x0200; // Keep focus and z-order.
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);

    internal WidgetWindowBounds(Form widget)
    {
        this.widget = widget;
        if (!widget.IsHandleCreated) return;
        handle = widget.Handle;
        physical = ReadPhysical();
        original = CaptureUnaware();
        guard = null;
        using (new WidgetUiCoordinates())
        {
            foreach (Control control in widget.Controls)
            {
                if (!control.IsHandleCreated) continue;
                Rectangle relative;
                if (ChildBounds(control.Handle, out relative)) children.Add(control.Handle, relative);
            }
        }
    }

    Rectangle CaptureUnaware()
    {
        bool unaware = WidgetUiCoordinates.ThreadIsUnaware;
        CaptureCoordinates.NativeRect raw;
        if (!GetWindowRect(handle, out raw)) return Rectangle.Empty;
        if (unaware)
        {
            // Already in widget coordinates. Put the window back if a context switch moved it.
            using (new WidgetUiCoordinates())
                Place(handle, raw.Bounds);
            return raw.Bounds;
        }
        // Physical pixels. The hold keeps the window still; the unaware reading is the rect to keep.
        using (new WidgetUiCoordinates())
        {
            CaptureCoordinates.NativeRect now;
            return GetWindowRect(handle, out now) ? now.Bounds : Rectangle.Empty;
        }
    }

    public void Dispose()
    {
        stop = true;
        if (guard != null && guard.IsAlive) guard.Join(300);
        if (original.IsEmpty || widget.IsDisposed || !widget.IsHandleCreated || widget.Handle != handle) return;
    }

    Rectangle ReadPhysical()
    {
        // Reading on the widget thread switches it to per-monitor coordinates and the
        // window immediately shrinks. Ask from another thread instead.
        Rectangle seen = Rectangle.Empty;
        var reader = new Thread(() => {
            WidgetUiCoordinates.PushPerMonitor();
            CaptureCoordinates.NativeRect rect;
            if (GetWindowRect(handle, out rect)) seen = rect.Bounds;
        }) { IsBackground = true };
        reader.Start();
        reader.Join();
        return seen;
    }

    void KeepPhysical()
    {
        WidgetUiCoordinates.PushPerMonitor();
        while (!stop)
        {
            CaptureCoordinates.NativeRect now;
            if (!physical.IsEmpty && GetWindowRect(handle, out now) && now.Bounds != physical)
            {
                Rectangle back = physical;
                WidgetUiCoordinates.Permit(() => SetWindowPos(handle, IntPtr.Zero, back.X, back.Y,
                    back.Width, back.Height, PositionFlags));
            }
            Thread.Sleep(5);
        }
    }

    void Place(IntPtr window, Rectangle bounds)
    {
        CaptureCoordinates.NativeRect rect;
        if (!GetWindowRect(window, out rect) || rect.Bounds == bounds) return;
        WidgetUiCoordinates.Permit(() => SetWindowPos(window, IntPtr.Zero, bounds.X, bounds.Y,
            bounds.Width, bounds.Height, PositionFlags));
    }

    bool ChildBounds(IntPtr child, out Rectangle bounds)
    {
        bounds = Rectangle.Empty;
        CaptureCoordinates.NativeRect rect;
        if (GetParent(child) != handle || !GetWindowRect(child, out rect)) return false;
        Point location = rect.Bounds.Location;
        if (!ScreenToClient(handle, ref location)) return false;
        bounds = new Rectangle(location, rect.Bounds.Size);
        return true;
    }
}
