using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class SingleMonitorInstance
{
    const string Caption = "PC Monitor Compact";
    delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    internal static bool Start(Form monitor, Action install)
    {
        Assembly application = monitor.GetType().Assembly;
        if (Assembly.GetEntryAssembly() != application)
        {
            install();
            return true;
        }

        using (var launch = new Mutex(false, @"Local\PCMonitorCompact.Launch"))
        {
            bool acquired;
            try { acquired = launch.WaitOne(12000); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) return false;
            try
            {
                if (!CloseOlder(application.GetName())) return false;
                var handle = monitor.Handle;
                install();
                return true;
            }
            finally { launch.ReleaseMutex(); }
        }
    }

    static bool CloseOlder(AssemblyName current)
    {
        var candidates = new Dictionary<int, IntPtr>();
        int self;
        int session;
        string directory;
        using (var process = Process.GetCurrentProcess())
        {
            self = process.Id;
            session = process.SessionId;
            directory = Path.GetDirectoryName(Application.ExecutablePath);
        }
        var title = new StringBuilder(64);
        EnumWindows((window, data) => {
            title.Clear();
            GetWindowText(window, title, title.Capacity);
            if (!string.Equals(title.ToString(), Caption, StringComparison.Ordinal)) return true;
            int process;
            GetWindowThreadProcessId(window, out process);
            if (process != 0 && process != self) candidates[process] = window;
            return true;
        }, IntPtr.Zero);
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == self || candidates.ContainsKey(process.Id) || process.SessionId != session ||
                        !process.ProcessName.StartsWith("PC-Monitor-Compact", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string path = process.MainModule.FileName;
                    if (string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase))
                        candidates.Add(process.Id, process.MainWindowHandle);
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }

        var older = new List<KeyValuePair<int, IntPtr>>();
        foreach (var candidate in candidates)
        {
            AssemblyName other = Inspect(candidate.Key);
            if (other == null || !string.Equals(other.Name, current.Name, StringComparison.Ordinal)) continue;
            if (other.Version >= current.Version) return false;
            older.Add(candidate);
        }

        var timeout = Stopwatch.StartNew();
        foreach (var candidate in older)
        {
            try
            {
                using (var process = Process.GetProcessById(candidate.Key))
                {
                    if (process.HasExited) continue;
                    if (candidate.Value != IntPtr.Zero)
                        PostMessage(candidate.Value, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                    else
                        process.Kill(); // A verified, older sibling with no window to close.
                    if (process.WaitForExit(Math.Max(0, 4000 - (int)timeout.ElapsedMilliseconds))) continue;
                }
            }
            catch (ArgumentException) { continue; }
            catch (InvalidOperationException) { continue; }
            MessageBox.Show("Старая версия PC Monitor ещё открыта. Закройте её и запустите новую снова.",
                Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        return true;
    }

    static AssemblyName Inspect(int id)
    {
        try
        {
            using (var process = Process.GetProcessById(id))
                return AssemblyName.GetAssemblyName(process.MainModule.FileName);
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (BadImageFormatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
