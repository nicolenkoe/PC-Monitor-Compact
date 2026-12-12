using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal sealed class TaskbarEdgeReveal : IDisposable
{
    const uint NoActivate = 0x0010;
    const uint NoOwnerZOrder = 0x0200;
    const uint AsyncPosition = 0x4000;
    const uint NoMove = 0x0002;
    const uint NoSize = 0x0001;
    static readonly IntPtr Topmost = new IntPtr(-1), NotTopmost = new IntPtr(-2);
    readonly object gate = new object();
    int away;
    readonly Stopwatch clock = Stopwatch.StartNew();
    const int EdgeDwellMilliseconds = 200;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 };
    readonly Control owner;
    readonly MouseCallback mouseCallback;
    IntPtr mouseHook;
    IntPtr pendingMonitor, raised, previousWindow;
    bool wasTopmost, attempted;
    int pendingEdge;
    Rectangle before, placed;
    long edgeSince, awaySince;

    [StructLayout(LayoutKind.Sequential)]
    struct AppBar
    {
        internal int Size;
        internal IntPtr Window;
        internal uint Callback, Edge;
        internal CaptureCoordinates.NativeRect Rect;
        internal IntPtr Value;
    }

    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message, ref AppBar data);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string name, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string title);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);
    delegate IntPtr MouseCallback(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, MouseCallback callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    internal TaskbarEdgeReveal(Control owner)
    {
        this.owner = owner;
        mouseCallback = OnMouse;
        timer.Tick += (s, e) => StartPoll();
    }

    internal bool Enabled
    {
        set
        {
            if (value) timer.Start();
            else
            {
                timer.Stop();
                if (raised != IntPtr.Zero) RunAway(Restore);
                ResetEdge();
            }
        }
    }

    void StartPoll()
    {
        if (Interlocked.Exchange(ref away, 1) == 1) return;
        var thread = new Thread(() => {
            try
            {
                lock (gate)
                    using (new CaptureCoordinates()) Poll();
            }
            catch (InvalidOperationException)
            {
                try { owner.BeginInvoke((Action)(() => timer.Stop())); }
                catch (InvalidOperationException) { }
            }
            finally { Interlocked.Exchange(ref away, 0); }
        }) { IsBackground = true };
        thread.Start();
    }

    void RunAway(Action work)
    {
        var thread = new Thread(() => {
            lock (gate)
                using (new CaptureCoordinates()) work();
        }) { IsBackground = true };
        thread.Start();
    }

    void Poll()
    {
        Point cursor;
        if (!GetCursorPos(out cursor)) return;
        long now = clock.ElapsedMilliseconds;
        if (raised != IntPtr.Zero)
        {
            var foreground = GetForegroundWindow();
            CaptureCoordinates.NativeRect current;
            bool near = GetWindowRect(raised, out current) && Expanded(current.Bounds).Contains(cursor);
            if (near || foreground == raised || GetAncestor(foreground, 3) == raised)
            {
                awaySince = 0;
                return;
            }
            if (awaySince == 0) awaySince = now;
            if (now - awaySince < 450) return;
            Restore();
        }

        Rectangle screen = CaptureCoordinates.CurrentMonitor();
        int edge = EdgeAt(cursor, screen);
        if (edge < 0) { ResetEdge(); return; }
        IntPtr monitor = MonitorFromPoint(cursor, 0);
        if (monitor == IntPtr.Zero) { ResetEdge(); return; }
        if (pendingMonitor != monitor || pendingEdge != edge)
        {
            pendingMonitor = monitor;
            pendingEdge = edge;
            edgeSince = now;
            attempted = false;
        }
        if (attempted || now - edgeSince < EdgeDwellMilliseconds) return;
        attempted = true;
        Reveal(monitor, screen, edge, cursor);
    }

    void ResetEdge()
    {
        pendingMonitor = IntPtr.Zero;
        attempted = false;
    }

    static Rectangle Expanded(Rectangle rect) { rect.Inflate(5, 5); return rect; }

    internal static int EdgeAt(Point point, Rectangle screen)
    {
        if (!screen.Contains(point)) return -1;
        if (point.Y >= screen.Bottom - 3) return 3;
        if (point.Y < screen.Top + 3) return 1;
        if (point.X < screen.Left + 3) return 0;
        return point.X >= screen.Right - 3 ? 2 : -1;
    }

    internal static int EdgeOf(Rectangle bar, Rectangle screen)
    {
        if (bar.Width >= bar.Height)
            return bar.Top + bar.Height / 2 < screen.Top + screen.Height / 2 ? 1 : 3;
        return bar.Left + bar.Width / 2 < screen.Left + screen.Width / 2 ? 0 : 2;
    }

    internal static Rectangle Docked(Rectangle bar, Rectangle screen, int edge)
    {
        if (edge == 0) bar.X = screen.Left;
        if (edge == 1) bar.Y = screen.Top;
        if (edge == 2) bar.X = screen.Right - bar.Width;
        if (edge == 3) bar.Y = screen.Bottom - bar.Height;
        return bar;
    }

    static IntPtr FindTaskbar(IntPtr monitor)
    {
        IntPtr primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero && MonitorFromWindow(primary, 2) == monitor) return primary;
        for (IntPtr window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null);
             window != IntPtr.Zero; window = FindWindowEx(IntPtr.Zero, window, "Shell_SecondaryTrayWnd", null))
            if (MonitorFromWindow(window, 2) == monitor) return window;
        return IntPtr.Zero;
    }

    void Reveal(IntPtr monitor, Rectangle screen, int edge, Point cursor)
    {
        IntPtr bar = FindTaskbar(monitor);
        CaptureCoordinates.NativeRect native;
        if (bar == IntPtr.Zero || !IsWindowVisible(bar) || !GetWindowRect(bar, out native)) return;
        Rectangle bounds = native.Bounds;
        if (bounds.Width < 4 || bounds.Height < 4 || EdgeOf(bounds, screen) != edge) return;
        Rectangle full = Docked(bounds, screen, edge);
        bool move = false;
        if (bounds != full && !screen.Contains(bounds))
        {
            var appBar = new AppBar { Size = Marshal.SizeOf(typeof(AppBar)), Window = bar };
            move = (SHAppBarMessage(4, ref appBar).ToUInt64() & 1) != 0;
        }
        if (!move)
        {
            // Probe inside the bar, rather than at its invisible resize border.
            Rectangle interior = Rectangle.Intersect(bounds, screen);
            if (interior.Width < 4 || interior.Height < 4) return;
            var probe = new Point(Math.Max(interior.Left + 2, Math.Min(cursor.X, interior.Right - 3)),
                Math.Max(interior.Top + 2, Math.Min(cursor.Y, interior.Bottom - 3)));
            if (GetAncestor(WindowFromPoint(probe), 2) == bar) return;
        }

        wasTopmost = (GetWindowLong(bar, -20) & 8) != 0;
        previousWindow = GetWindow(bar, 3);
        if (!SetWindowPos(bar, Topmost, full.X, full.Y, 0, 0,
            NoActivate | NoOwnerZOrder | NoSize | AsyncPosition | (move ? 0 : NoMove))) return;
        raised = bar;
        before = bounds;
        placed = move ? full : bounds;
        awaySince = 0;
        if (mouseHook == IntPtr.Zero)
            mouseHook = SetWindowsHookEx(14, mouseCallback, GetModuleHandle(null), 0);
    }

    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        int kind = message.ToInt32();
        if (code >= 0 && raised != IntPtr.Zero && owner.IsHandleCreated &&
            (kind == 0x0201 || kind == 0x0204 || kind == 0x0207 || kind == 0x020b))
        {
            Point click = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
            IntPtr bar = raised;
            if (!Expanded(placed).Contains(click))
            {
                try
                {
                    RunAway(() => { if (raised == bar) Restore(); });
                }
                catch (InvalidOperationException) { }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    void Restore()
    {
        if (mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(mouseHook);
            mouseHook = IntPtr.Zero;
        }
        if (IsWindow(raised))
        {
            CaptureCoordinates.NativeRect current;
            bool restorePosition = before != placed && GetWindowRect(raised, out current) && current.Bounds == placed;
            IntPtr order = !wasTopmost ? NotTopmost :
                IsWindow(previousWindow) && (GetWindowLong(previousWindow, -20) & 8) != 0 ? previousWindow : Topmost;
            SetWindowPos(raised, order, before.X, before.Y, 0, 0,
                NoActivate | NoOwnerZOrder | NoSize | AsyncPosition | (restorePosition ? 0 : NoMove));
        }
        raised = IntPtr.Zero;
        awaySince = 0;
    }

    public void Dispose()
    {
        Enabled = false;
        timer.Dispose();
    }
}
