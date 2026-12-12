using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

static class MeasureRect
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    delegate bool EnumProc(IntPtr window, IntPtr param);

    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    static void Main()
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        EnumWindows((window, param) => {
            if (!IsWindowVisible(window)) return true;
            uint processId;
            GetWindowThreadProcessId(window, out processId);
            Process process;
            try { process = Process.GetProcessById((int)processId); }
            catch (ArgumentException) { return true; }
            if (process.ProcessName.IndexOf("PC-Monitor", StringComparison.OrdinalIgnoreCase) < 0) return true;
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            if (title.ToString().IndexOf("PC Monitor", StringComparison.OrdinalIgnoreCase) < 0) return true;
            Rect rect;
            if (!GetWindowRect(window, out rect)) return true;
            Console.WriteLine(process.ProcessName + " pid=" + processId + " " +
                (rect.Right - rect.Left) + "x" + (rect.Bottom - rect.Top) + " @ " + rect.Left + "," + rect.Top);
            return true;
        }, IntPtr.Zero);
    }
}
