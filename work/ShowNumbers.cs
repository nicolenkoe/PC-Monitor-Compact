using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

static class ShowNumbers
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    delegate bool EnumProc(IntPtr window, IntPtr param);
    struct Rect { public int Left, Top, Right, Bottom; }

    static void Main()
    {
        SetProcessDpiAwareness(2);
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        IntPtr hwnd = IntPtr.Zero;
        Rect found = new Rect();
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
            return false;
        }, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) { Console.WriteLine("NO WINDOW"); return; }
        var root = AutomationElement.FromHandle(hwnd);
        foreach (AutomationElement item in root.FindAll(TreeScope.Children, Condition.TrueCondition))
        {
            string name = item.Current.Name ?? "";
            var box = item.Current.BoundingRectangle;
            if (name.Length == 0 && box.Width < 2) continue;
            Console.WriteLine(name + " | " + (int)box.X + "," + (int)box.Y + " " + (int)box.Width + "x" + (int)box.Height);
        }
        int w = found.Right - found.Left;
        int h = found.Bottom - found.Top;
        IntPtr region = CreateRoundRectRgn(0, 0, w, h, 28, 28);
        Console.WriteLine("region " + SetWindowRgn(hwnd, region, true) + " " + w + "x" + h);
        System.Threading.Thread.Sleep(300);
        string path = @"C:\Users\Админ\Documents\PC MONITOR\work\staging\widget-look.png";
        using (var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            using (var graphics = Graphics.FromImage(bitmap))
            {
                IntPtr dest = graphics.GetHdc();
                IntPtr src = GetDC(IntPtr.Zero);
                BitBlt(dest, 0, 0, w, h, src, found.Left, found.Top, 0x00CC0020 | 0x40000000);
                ReleaseDC(IntPtr.Zero, src);
                graphics.ReleaseHdc(dest);
            }
            bitmap.Save(path, ImageFormat.Png);
        }
        Console.WriteLine("saved");
    }
}
