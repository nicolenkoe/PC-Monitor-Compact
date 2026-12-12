using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

static class CaptureWidget
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    delegate bool EnumProc(IntPtr window, IntPtr param);
    struct Rect { public int Left, Top, Right, Bottom; }

    static void Main()
    {
        SetProcessDpiAwareness(2);
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        Rect found = new Rect();
        IntPtr hwnd = IntPtr.Zero;
        bool hit = false;
        EnumWindows((window, param) => {
            if (hit || !IsWindowVisible(window)) return true;
            uint processId;
            GetWindowThreadProcessId(window, out processId);
            Process process;
            try { process = Process.GetProcessById((int)processId); }
            catch (ArgumentException) { return true; }
            if (process.ProcessName.IndexOf("PC-Monitor", StringComparison.OrdinalIgnoreCase) < 0) return true;
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            if (title.ToString().IndexOf("PC Monitor", StringComparison.OrdinalIgnoreCase) < 0) return true;
            if (!GetWindowRect(window, out found)) return true;
            hwnd = window;
            hit = true;
            Console.WriteLine("live " + (found.Right - found.Left) + "x" + (found.Bottom - found.Top) +
                " @ " + found.Left + "," + found.Top);
            return false;
        }, IntPtr.Zero);
        if (!hit) { Console.WriteLine("NO WINDOW"); return; }
        int w = found.Right - found.Left;
        int h = found.Bottom - found.Top;
        using (var bitmap = new Bitmap(w, h))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(found.Left, found.Top, 0, 0, new Size(w, h));
            bitmap.Save(@"C:\Users\Админ\Documents\PC MONITOR\work\staging\widget-now.png", ImageFormat.Png);
            IntPtr screen = GetDC(IntPtr.Zero);
            int cx = found.Left + w / 2;
            int cy = found.Top + h / 2;
            uint center = GetPixel(screen, cx, cy);
            uint corner = GetPixel(screen, found.Left + 8, found.Top + 8);
            ReleaseDC(IntPtr.Zero, screen);
            Console.WriteLine("pixel center=" + center.ToString("X8") + " corner=" + corner.ToString("X8"));
            using (var printed = new Bitmap(w, h))
            using (var pg = Graphics.FromImage(printed))
            {
                IntPtr pdc = pg.GetHdc();
                bool ok = PrintWindow(hwnd, pdc, 2);
                pg.ReleaseHdc(pdc);
                printed.Save(@"C:\Users\Админ\Documents\PC MONITOR\work\staging\widget-print.png", ImageFormat.Png);
                Console.WriteLine("print=" + ok);
            }
            using (var big = new Bitmap(w * 3, h * 3))
            using (var grow = Graphics.FromImage(big))
            {
                grow.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                grow.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                grow.DrawImage(bitmap, new Rectangle(0, 0, w * 3, h * 3), new Rectangle(0, 0, w, h), GraphicsUnit.Pixel);
                big.Save(@"C:\Users\Админ\Documents\PC MONITOR\work\staging\widget-now-x3.png", ImageFormat.Png);
            }
        }
        Console.WriteLine("saved widget-now.png " + w + "x" + h);
    }
}
