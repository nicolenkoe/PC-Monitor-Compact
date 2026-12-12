using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal sealed class WidgetGeometryTrace
{
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly string path;
    readonly int processId;
    readonly object logLock = new object();
    readonly List<Observer> observers = new List<Observer>();
    bool available = true;

    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect rect);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute,
        out CaptureCoordinates.NativeRect rect, int size);

    internal static WidgetGeometryTrace Start(Form widget)
    {
        string target = Environment.GetEnvironmentVariable("PCMONITOR_GEOMETRY_TRACE");
        string[] arguments = Environment.GetCommandLineArgs();
        int option = Array.IndexOf(arguments, "--diagnostics", 1);
        if (option >= 0 && option + 1 < arguments.Length) target = arguments[option + 1];
        if (string.IsNullOrWhiteSpace(target) || !Path.IsPathRooted(target)) return null;
        var trace = new WidgetGeometryTrace(target);
        trace.Watch(widget, "widget");
        for (int i = 0; i < widget.Controls.Count; i++)
            trace.Watch(widget.Controls[i], "child-" + i + "-" + widget.Controls[i].GetType().Name);
        trace.Mark("installed");
        return trace;
    }

    WidgetGeometryTrace(string path)
    {
        this.path = path;
        using (var process = Process.GetCurrentProcess()) processId = process.Id;
    }

    void Watch(Control control, string name)
    {
        var watcher = new Observer(this, control, name);
        observers.Add(watcher);
        control.HandleCreated += (s, e) => watcher.Attach();
        control.HandleDestroyed += (s, e) => Write(name + " destroyed");
        control.FontChanged += (s, e) => watcher.Changed("font");
        control.ForeColorChanged += (s, e) => watcher.Changed("foreground color");
        control.BackColorChanged += (s, e) => watcher.Changed("background color");
        if (control.IsHandleCreated) watcher.Attach();
    }

    internal void Mark(string marker)
    {
        Write("MARK " + marker);
        foreach (var observer in observers) observer.Snapshot();
    }

    internal void Event(string name, string values = "")
    {
        Write("EVENT " + name + (string.IsNullOrEmpty(values) ? "" : " " + values));
    }

    internal void Timing(string name, long started, string values = "")
    {
        long milliseconds = (Stopwatch.GetTimestamp() - started) * 1000 / Stopwatch.Frequency;
        Event(name, "duration_ms=" + milliseconds + (values.Length == 0 ? "" : " " + values));
    }

    internal void Error(string operation, Exception error)
    {
        Event(operation, "error=" + error.GetType().Name + " hresult=0x" + error.HResult.ToString("X8") +
            " caller=" + new StackTrace(error, false).ToString().Replace(Environment.NewLine, " | "));
    }

    void Write(string line)
    {
        lock (logLock)
        {
            if (!available) return;
            try
            {
                File.AppendAllText(path, clock.ElapsedMilliseconds + " pid=" + processId +
                    " thread=" + Thread.CurrentThread.ManagedThreadId + " " + line + Environment.NewLine);
            }
            catch (IOException) { available = false; }
            catch (UnauthorizedAccessException) { available = false; }
        }
    }

    sealed class Observer : NativeWindow
    {
        readonly WidgetGeometryTrace trace;
        readonly Control control;
        readonly string name;

        internal Observer(WidgetGeometryTrace trace, Control control, string name)
        {
            this.trace = trace;
            this.control = control;
            this.name = name;
        }

        internal void Attach()
        {
            if (Handle != IntPtr.Zero) ReleaseHandle();
            AssignHandle(control.Handle);
            Log("attached");
        }

        internal void Snapshot() { if (Handle != IntPtr.Zero) Log("snapshot"); }

        internal void Changed(string reason)
        {
            if (Handle != IntPtr.Zero) Log(reason, true);
        }

        void Log(string reason, bool stack = false)
        {
            if (!trace.available) return;
            CaptureCoordinates.NativeRect rect;
            bool got = GetWindowRect(Handle, out rect);
            CaptureCoordinates.NativeRect frame = new CaptureCoordinates.NativeRect();
            bool physical = name == "widget" &&
                DwmGetWindowAttribute(Handle, 9, out frame, Marshal.SizeOf(typeof(CaptureCoordinates.NativeRect))) == 0;
            trace.Write(name + " " + reason + " hwnd=" + Handle.ToInt64().ToString("X") +
                " awareness=" + GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) +
                " dpi=" + GetDpiForWindow(Handle) + " managed=" + control.Bounds +
                " native=" + (got ? rect.Bounds.ToString() : "unavailable") +
                (physical ? " physical=" + frame.Bounds : "") +
                " font=" + control.Font.Name + "/" + control.Font.SizeInPoints + "/" + control.Font.Style +
                " ink=" + control.ForeColor.ToArgb().ToString("X8") +
                " background=" + control.BackColor.ToArgb().ToString("X8") +
                (stack ? " caller=" + new StackTrace(false).ToString().Replace(Environment.NewLine, " | ") : ""));
        }

        protected override void WndProc(ref Message message)
        {
            int kind = message.Msg;
            bool tracked = kind == 0x0046 || kind == 0x0047 || kind == 0x0005 || kind == 0x0018 ||
                kind == 0x0030 || kind == 0x02E0 || kind == 0x02E2 || kind == 0x02E3;
            if (tracked) Log("before " + kind.ToString("X"), kind == 0x0046 || kind == 0x0030 || kind == 0x02E0);
            base.WndProc(ref message);
            if (tracked && Handle != IntPtr.Zero) Log("after " + kind.ToString("X"));
        }
    }
}
