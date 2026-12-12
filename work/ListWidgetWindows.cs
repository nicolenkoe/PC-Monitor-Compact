using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

static class ListWidgetWindows
{
    delegate bool Proc(IntPtr window, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(Proc cb, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);

    static void Main()
    {
        EnumWindows((window, param) => {
            uint processId;
            GetWindowThreadProcessId(window, out processId);
            Process process;
            try { process = Process.GetProcessById((int)processId); }
            catch (ArgumentException) { return true; }
            if (process.ProcessName.IndexOf("PC-Monitor", StringComparison.OrdinalIgnoreCase) < 0) return true;
            if (!IsWindowVisible(window)) return true;
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            string text = title.ToString();
            Console.WriteLine(process.Id + " [" + text + "]");
            if (text.Length > 0 && text.IndexOf("PC Monitor Compact", StringComparison.OrdinalIgnoreCase) < 0)
            {
                PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                Console.WriteLine("closed " + text);
            }
            return true;
        }, IntPtr.Zero);
    }
}
