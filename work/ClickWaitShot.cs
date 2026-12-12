using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

static class ClickWaitShot
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x, int y, int w, int h);
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr region, out Rect rect);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr window);
    delegate bool EnumProc(IntPtr window, IntPtr param);
    struct Rect { public int Left, Top, Right, Bottom; }

    static void Main(string[] args)
    {
        SetProcessDpiAwareness(2);
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr hwnd = IntPtr.Zero;
        uint pid = 0;
        Rect before = new Rect();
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
            if (!GetWindowRect(window, out before)) return true;
            hwnd = window;
            pid = processId;
            return false;
        }, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) { Console.WriteLine("NO WINDOW"); return; }
        string dir = @"C:\Users\Админ\Documents\PC MONITOR\work\staging\";
        string caption = args.Length > 0 ? args[0] : "Активное окно";
        string tag = args.Length > 1 ? args[1] : "translate";
        Shot(dir + "wait-before-" + tag + ".png", before);
        Console.WriteLine("before " + Size(before) + " " + Region(hwnd) + " dpi=" + GetDpiForWindow(hwnd));
        IntPtr button = FindChild(hwnd, caption);
        if (button == IntPtr.Zero) { Console.WriteLine("NO BUTTON"); return; }
        PostMessage(button, 0x0201, new IntPtr(1), IntPtr.Zero);
        PostMessage(button, 0x0202, IntPtr.Zero, IntPtr.Zero);
        Thread.Sleep(3000);
        Rect after;
        GetWindowRect(hwnd, out after);
        Shot(dir + "wait-after-" + tag + ".png", after);
        Console.WriteLine("after3s " + Size(after) + " " + Region(hwnd) + " dpi=" + GetDpiForWindow(hwnd));
        CloseExtras(pid, hwnd);
    }

    static IntPtr FindChild(IntPtr parent, string caption)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (window, param) => {
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            if (title.ToString().IndexOf(caption, StringComparison.OrdinalIgnoreCase) < 0) return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    static string Size(Rect rect)
    {
        return (rect.Right - rect.Left) + "x" + (rect.Bottom - rect.Top) + " @ " + rect.Left + "," + rect.Top;
    }

    static string Region(IntPtr hwnd)
    {
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        int kind = GetWindowRgn(hwnd, region);
        Rect box;
        GetRgnBox(region, out box);
        DeleteObject(region);
        return "rgn " + kind + " " + (box.Right - box.Left) + "x" + (box.Bottom - box.Top);
    }

    static void Shot(string path, Rect rect)
    {
        int w = Math.Max(1, rect.Right - rect.Left);
        int h = Math.Max(1, rect.Bottom - rect.Top);
        using (var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var graphics = Graphics.FromImage(bitmap))
            {
                IntPtr dest = graphics.GetHdc();
                IntPtr src = GetDC(IntPtr.Zero);
                BitBlt(dest, 0, 0, w, h, src, rect.Left, rect.Top, 0x00CC0020 | 0x40000000);
                ReleaseDC(IntPtr.Zero, src);
                graphics.ReleaseHdc(dest);
            }
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    static void CloseExtras(uint pid, IntPtr widget)
    {
        EnumWindows((window, param) => {
            uint processId;
            GetWindowThreadProcessId(window, out processId);
            if (processId != pid || window == widget || !IsWindowVisible(window)) return true;
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            string text = title.ToString();
            if (text.Length == 0 || text.IndexOf("PC Monitor Compact", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
            Console.WriteLine("closed " + text);
            return true;
        }, IntPtr.Zero);
    }
}
