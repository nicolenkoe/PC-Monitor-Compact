using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

static class InspectWidget
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x, int y, int w, int h);
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr region, out Rect rect);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);
    struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect bounds, int size);
    delegate bool EnumProc(IntPtr window, IntPtr param);
    struct Rect { public int Left, Top, Right, Bottom; }

    static void Main()
    {
        SetProcessDpiAwareness(2);
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        Rect found = new Rect();
        IntPtr hwnd = IntPtr.Zero;
        string name = "";
        int pid = 0;
        EnumWindows((window, param) => {
            if (hwnd != IntPtr.Zero || !IsWindowVisible(window)) return true;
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
            name = process.ProcessName;
            pid = process.Id;
            return false;
        }, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) { Console.WriteLine("NO WINDOW"); return; }
        int w = found.Right - found.Left;
        int h = found.Bottom - found.Top;
        Console.WriteLine("proc " + name + " pid=" + pid + " rect " + w + "x" + h + " @ " + found.Left + "," + found.Top + " dpi=" + GetDpiForWindow(hwnd));
        IntPtr monitor = MonitorFromPoint(new NativePoint { X = found.Left + w / 2, Y = found.Top + h / 2 }, 2);
        uint mx, my;
        int mrc = GetDpiForMonitor(monitor, 0, out mx, out my);
        Console.WriteLine("monitor dpi rc=" + mrc + " " + mx + "x" + my + " system=" + GetDpiForSystem());
        Rect ext;
        int dwm = DwmGetWindowAttribute(hwnd, 9, out ext, Marshal.SizeOf(typeof(Rect)));
        Console.WriteLine("dwm " + dwm + " " + (ext.Right - ext.Left) + "x" + (ext.Bottom - ext.Top) + " @ " + ext.Left + "," + ext.Top);
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        int kind = GetWindowRgn(hwnd, region);
        Rect box;
        GetRgnBox(region, out box);
        DeleteObject(region);
        Console.WriteLine("rgn kind=" + kind + " " + (box.Right - box.Left) + "x" + (box.Bottom - box.Top) + " @ " + box.Left + "," + box.Top);

        string dir = @"C:\Users\Админ\Documents\PC MONITOR\work\staging\";
        using (var screen = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen))
            {
                IntPtr dest = g.GetHdc();
                IntPtr src = GetDC(IntPtr.Zero);
                BitBlt(dest, 0, 0, w, h, src, found.Left, found.Top, 0x00CC0020 | 0x40000000);
                ReleaseDC(IntPtr.Zero, src);
                g.ReleaseHdc(dest);
            }
            screen.Save(dir + "widget-screen.png", ImageFormat.Png);
            Report("screen", screen);
            SaveZoom(screen, dir + "widget-screen-x4.png");
        }
        using (var printed = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(printed))
            {
                IntPtr dc = g.GetHdc();
                bool ok = PrintWindow(hwnd, dc, 2);
                g.ReleaseHdc(dc);
                Console.WriteLine("print=" + ok);
            }
            printed.Save(dir + "widget-print.png", ImageFormat.Png);
            Report("print", printed);
        }
        SaveStrip(dir);
        ScanRight(dir + @"geometry-frames\full0.png", "video0", 3100);
        ScanRight(dir + @"geometry-frames\full8.png", "video8", 3100);
    }

    static void SaveStrip(string dir)
    {
        const int x = 2500, y = 0, w = 940, h = 520;
        using (var screen = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen))
            {
                IntPtr dest = g.GetHdc();
                IntPtr src = GetDC(IntPtr.Zero);
                BitBlt(dest, 0, 0, w, h, src, x, y, 0x00CC0020 | 0x40000000);
                ReleaseDC(IntPtr.Zero, src);
                g.ReleaseHdc(dest);
            }
            screen.Save(dir + "screen-strip.png", ImageFormat.Png);
            Caption(screen, "now");
            TextLine(screen, "now");
        }
        using (var video = new Bitmap(dir + @"geometry-frames\full0.png"))
        {
            int vw = Math.Min(w, video.Width - x);
            int vh = Math.Min(h, video.Height - y);
            using (var crop = video.Clone(new Rectangle(x, y, vw, vh), PixelFormat.Format32bppArgb))
            {
                crop.Save(dir + "video-strip.png", ImageFormat.Png);
                Caption(crop, "video");
                TextLine(crop, "video");
            }
            Console.WriteLine("video frame " + video.Width + "x" + video.Height);
        }
    }

    static void Caption(Bitmap bitmap, string label)
    {
        int x0 = bitmap.Width, y0 = bitmap.Height, x1 = -1, y1 = -1, n = 0;
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            int top = Math.Min(80, bitmap.Height);
            int left = bitmap.Width - 180;
            for (int y = 0; y < top; y++)
            {
                int row = y * stride;
                for (int x = left; x < bitmap.Width; x++)
                {
                    int i = row + x * 4;
                    int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
                    if (r < 80 || g < 80 || b < 80 || r > 210) continue;
                    n++;
                    if (x < x0) x0 = x;
                    if (y < y0) y0 = y;
                    if (x > x1) x1 = x;
                    if (y > y1) y1 = y;
                }
            }
        }
        finally { bitmap.UnlockBits(data); }
        Console.WriteLine(label + " caption " + n + " " + (x1 < x0 ? "none" : (x1 - x0 + 1) + "x" + (y1 - y0 + 1) + " @ " + x0 + "," + y0));
    }

    static void TextLine(Bitmap bitmap, string label)
    {
        int y0 = -1, y1 = -1, runs = 0, height = 0;
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            bool inRun = false;
            int runStart = 0;
            for (int y = 60; y < Math.Min(bitmap.Height, 280); y++)
            {
                int dark = 0;
                int row = y * stride;
                for (int x = 430; x < 700 && x < bitmap.Width; x++)
                {
                    int i = row + x * 4;
                    int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
                    if (r < 90 && g < 90 && b < 90) dark++;
                }
                bool ink = dark > 8;
                if (ink && !inRun) { inRun = true; runStart = y; }
                if (!ink && inRun)
                {
                    inRun = false;
                    int h = y - runStart;
                    if (h >= 4 && h <= 40)
                    {
                        runs++;
                        if (y0 < 0) { y0 = runStart; y1 = y - 1; height = h; }
                        Console.WriteLine(label + " text run y=" + runStart + " h=" + h);
                        if (runs >= 4) break;
                    }
                }
            }
        }
        finally { bitmap.UnlockBits(data); }
        Console.WriteLine(label + " first text " + (y0 < 0 ? "none" : y0 + " h=" + height));
    }

    static void SaveZoom(Bitmap source, string path)
    {
        int x0, y0, x1, y1;
        Bounds(source, out x0, out y0, out x1, out y1);
        if (x1 < x0) return;
        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        using (var big = new Bitmap(bw * 4, bh * 4))
        using (var g = Graphics.FromImage(big))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, bw * 4, bh * 4), new Rectangle(x0, y0, bw, bh), GraphicsUnit.Pixel);
            big.Save(path, ImageFormat.Png);
        }
        Console.WriteLine("zoom " + bw + "x" + bh);
    }

    static void ScanRight(string path, string label, int fromX)
    {
        using (var bitmap = new Bitmap(path))
        using (var strip = bitmap.Clone(new Rectangle(fromX, 0, bitmap.Width - fromX, bitmap.Height), PixelFormat.Format32bppArgb))
        {
            int x0, y0, x1, y1, bright, color;
            Bounds(strip, out x0, out y0, out x1, out y1, out bright, out color);
            Console.WriteLine(label + " navy-ish pending, content " + (x1 < x0 ? "none" : (x1 - x0 + 1) + "x" + (y1 - y0 + 1) + " @ " + (fromX + x0) + "," + y0));
            int nx0 = strip.Width, ny0 = strip.Height, nx1 = -1, ny1 = -1, navy = 0;
            var data = strip.LockBits(new Rectangle(0, 0, strip.Width, strip.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var bytes = new byte[stride * strip.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (int y = 0; y < strip.Height; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < strip.Width; x++)
                    {
                        int i = row + x * 4;
                        int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
                        if (b < 20 || b > 70 || r > 40 || g > 45 || b < r + 8) continue;
                        navy++;
                        if (x < nx0) nx0 = x;
                        if (y < ny0) ny0 = y;
                        if (x > nx1) nx1 = x;
                        if (y > ny1) ny1 = y;
                    }
                }
            }
            finally { strip.UnlockBits(data); }
            Console.WriteLine(label + " navy " + navy + " " + (nx1 < nx0 ? "none" : (nx1 - nx0 + 1) + "x" + (ny1 - ny0 + 1) + " @ " + (fromX + nx0) + "," + ny0));
        }
    }

    static void Report(string label, Bitmap bitmap)
    {
        int x0, y0, x1, y1, bright, color;
        Bounds(bitmap, out x0, out y0, out x1, out y1, out bright, out color);
        Console.WriteLine(label + " content " + (x1 < x0 ? "none" : (x1 - x0 + 1) + "x" + (y1 - y0 + 1) + " @ " + x0 + "," + y0) +
            " bright=" + bright + " colored=" + color);
    }

    static void Bounds(Bitmap bitmap, out int x0, out int y0, out int x1, out int y1)
    {
        int bright, color;
        Bounds(bitmap, out x0, out y0, out x1, out y1, out bright, out color);
    }

    static void Bounds(Bitmap bitmap, out int x0, out int y0, out int x1, out int y1, out int bright, out int color)
    {
        x0 = bitmap.Width; y0 = bitmap.Height; x1 = -1; y1 = -1;
        bright = 0; color = 0;
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            var bytes = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            for (int y = 0; y < bitmap.Height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < bitmap.Width; x++)
                {
                    int i = row + x * 4;
                    int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
                    int max = r > g ? (r > b ? r : b) : (g > b ? g : b);
                    int min = r < g ? (r < b ? r : b) : (g < b ? g : b);
                    if (r + g + b >= 50)
                    {
                        if (x < x0) x0 = x;
                        if (y < y0) y0 = y;
                        if (x > x1) x1 = x;
                        if (y > y1) y1 = y;
                    }
                    if (max > 140) bright++;
                    if (max > 80 && max - min > 40) color++;
                }
            }
        }
        finally { bitmap.UnlockBits(data); }
    }
}
