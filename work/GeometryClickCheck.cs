using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

static class GeometryClickCheck
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);
    delegate bool EnumProc(IntPtr window, IntPtr param);

    struct Rect
    {
        public int Left, Top, Right, Bottom;
        public bool Near(Rect other)
        {
            return Math.Abs(Left - other.Left) <= 2 && Math.Abs(Top - other.Top) <= 2 &&
                Math.Abs(Right - other.Right) <= 2 && Math.Abs(Bottom - other.Bottom) <= 2;
        }
        public override string ToString()
        {
            return (Right - Left) + "x" + (Bottom - Top) + " @ " + Left + "," + Top;
        }
    }

    static IntPtr widget;
    static uint widgetProcess;

    [STAThread]
    static int Main()
    {
        SetProcessDpiAwareness(2);
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        Process chosen = null;
        foreach (var process in Process.GetProcesses())
        {
            if (process.ProcessName.IndexOf("PC-Monitor-Compact", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (chosen == null || process.StartTime > chosen.StartTime) chosen = process;
        }
        if (chosen != null)
        {
            widgetProcess = (uint)chosen.Id;
            EnumWindows((window, param) => {
                uint id;
                GetWindowThreadProcessId(window, out id);
                if (id != widgetProcess || !IsWindowVisible(window)) return true;
                var title = new StringBuilder(256);
                GetWindowText(window, title, title.Capacity);
                if (title.ToString().IndexOf("PC Monitor", StringComparison.OrdinalIgnoreCase) < 0) return true;
                widget = window;
                return false;
            }, IntPtr.Zero);
        }
        var report = new StringBuilder();
        if (widget == IntPtr.Zero)
        {
            report.AppendLine("FAIL no widget");
            Console.Write(report);
            return 1;
        }
        Rect before;
        GetWindowRect(widget, out before);
        report.AppendLine("before=" + before + " pid=" + widgetProcess);
        var root = AutomationElement.FromHandle(widget);
        var buttons = root.FindAll(TreeScope.Descendants, new PropertyCondition(
            AutomationElement.ControlTypeProperty, ControlType.Button));
        AutomationElement translate = null, speak = null;
        foreach (AutomationElement button in buttons)
        {
            string name = button.Current.Name ?? "";
            report.AppendLine("button=" + name);
            if (name.IndexOf("Активное окно", StringComparison.OrdinalIgnoreCase) >= 0) translate = button;
            if (name.IndexOf("Озвучить", StringComparison.OrdinalIgnoreCase) >= 0) speak = button;
        }
        int width = before.Right - before.Left;
        int height = before.Bottom - before.Top;
        if (width < 120 || height < 300)
        {
            report.AppendLine("FAIL start is shrunk, not clicking");
            Console.Write(report);
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "geometry-click-check.txt"), report.ToString());
            return 3;
        }
        bool ok = ClickAndWatch("translate", translate, before, report);
        if (ok) ok = ClickAndWatch("speak", speak, before, report);
        CloseExtraWindows(report);
        Thread.Sleep(400);
        Rect after;
        GetWindowRect(widget, out after);
        report.AppendLine("after=" + after);
        if (!after.Near(before)) ok = false;
        report.AppendLine(ok ? "PASS" : "FAIL");
        string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "geometry-click-check.txt");
        System.IO.File.WriteAllText(path, report.ToString());
        Console.Write(report);
        return ok ? 0 : 2;
    }

    static bool ClickAndWatch(string label, AutomationElement button, Rect before, StringBuilder report)
    {
        if (button == null)
        {
            report.AppendLine(label + "=NO BUTTON");
            return false;
        }
        try
        {
            var invoke = (InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern);
            invoke.Invoke();
        }
        catch (Exception error)
        {
            report.AppendLine(label + "=CLICK " + error.GetType().Name + " " + error.Message);
            return false;
        }
        bool ok = true;
        for (int i = 0; i < 12; i++)
        {
            Thread.Sleep(250);
            Rect now;
            if (!GetWindowRect(widget, out now)) continue;
            report.AppendLine(label + " " + (i * 250) + "ms " + now);
            if (!now.Near(before)) return false;
        }
        return ok;
    }

    static void CloseExtraWindows(StringBuilder report)
    {
        EnumWindows((window, param) => {
            uint id;
            GetWindowThreadProcessId(window, out id);
            if (id != widgetProcess || window == widget || !IsWindowVisible(window)) return true;
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            string text = title.ToString();
            if (text.Length == 0) return true;
            if (text.IndexOf("PC Monitor Compact", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
            report.AppendLine("closed=" + text);
            return true;
        }, IntPtr.Zero);
    }
}
