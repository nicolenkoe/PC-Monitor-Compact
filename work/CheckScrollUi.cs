using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class CheckScrollUi
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, StringBuilder command, IntPtr processSecurity,
        IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string directory,
        ref Startup startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle, uint exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle, out uint exitCode);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        internal int Size;
        internal string Reserved, Desktop, Title;
        internal uint X, Y, XSize, YSize, Columns, Rows, Fill, Flags;
        internal ushort Show, ReservedSize;
        internal IntPtr ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { internal IntPtr Process, Thread; internal int ProcessId, ThreadId; }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2) return Launch(args[0], args[1]);
            using (var report = new StreamWriter(args[1]))
            {
                try
                {
                    Check(args[0], report);
                    return 0;
                }
                catch (Exception error) { report.WriteLine(error); return 1; }
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static int Launch(string executable, string report)
    {
        string name = "PCMonitorScrollTest" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x01ff, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            string runner = Assembly.GetExecutingAssembly().Location;
            var command = new StringBuilder("\"" + runner + "\" \"" + executable + "\" \"" + report + "\" --child");
            var startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = "WinSta0\\" + name };
            ProcessInfo child;
            if (!CreateProcess(runner, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000,
                IntPtr.Zero, null, ref startup, out child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (WaitForSingleObject(child.Process, 20000) != 0)
                {
                    TerminateProcess(child.Process, 1);
                    throw new TimeoutException("Scroll screenshot toolbar test did not finish on the isolated desktop.");
                }
                uint exit;
                GetExitCodeProcess(child.Process, out exit);
                Console.WriteLine(File.ReadAllText(report));
                return (int)exit;
            }
            finally { CloseHandle(child.Thread); CloseHandle(child.Process); }
        }
        finally { CloseDesktop(desktop); }
    }

    static void Check(string executable, StreamWriter report)
    {
        var host = Assembly.LoadFrom(executable);
        Type type;
        using (var resource = host.GetManifestResourceStream("ScreenTranslator.dll"))
        using (var data = new MemoryStream())
        {
            resource.CopyTo(data);
            type = Assembly.Load(data.ToArray()).GetType("ScrollScreenshotSession", true);
        }
        using (var frame = new Bitmap(220, 100, PixelFormat.Format24bppRgb))
        {
            frame.SetPixel(35, 18, Color.LightSeaGreen);
            foreach (bool save in new[] { true, false, true, false })
                CheckAction(type, frame, save);
        }
        report.WriteLine("Passed repeated real toolbar button clicks on an isolated Windows desktop: no-scroll save and cancel.");
    }

    static void CheckAction(Type type, Bitmap frame, bool save)
    {
        using (var session = (Form)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { new Rectangle(70, 70, frame.Width, frame.Height), frame }, null))
        using (var driver = new Timer { Interval = 80 })
        {
            string action = save ? "Готово" : "Отмена";
            driver.Tick += (s, e) => {
                driver.Stop();
                session.Controls.OfType<Button>().Single(button => button.Text == action).PerformClick();
            };
            session.Shown += (s, e) => driver.Start();
            session.ShowDialog();
            using (var result = (Bitmap)type.GetProperty("Result", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session, null))
            {
                if (!save && result != null) throw new Exception("Cancelling returned a screenshot.");
                if (save && (result == null || result.Size != frame.Size ||
                    result.GetPixel(35, 18).ToArgb() != Color.LightSeaGreen.ToArgb()))
                    throw new Exception("Saving without scrolling did not return the initial bitmap.");
            }
        }
    }
}
