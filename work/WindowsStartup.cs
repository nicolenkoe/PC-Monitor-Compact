using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class WindowsStartup
{
    const string Name = "PC Monitor Compact";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Link { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Name + ".lnk"); } }
    static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

    internal static void Install(Form monitor)
    {
        var menu = monitor.ContextMenuStrip;
        var oldType = monitor.GetType().Assembly.GetType("StartupMenu");
        var oldRefresh = oldType == null ? null : oldType.GetMethod("Refresh", BindingFlags.Static | BindingFlags.NonPublic);
        if (oldRefresh != null)
            menu.Opening -= (CancelEventHandler)Delegate.CreateDelegate(typeof(CancelEventHandler), oldRefresh);
        var item = new ToolStripMenuItem("Автозагрузка");
        for (int i = 0; i < menu.Items.Count; i++)
        {
            if (menu.Items[i].Text != item.Text) continue;
            var old = menu.Items[i];
            menu.Items.RemoveAt(i);
            menu.Items.Insert(i, item);
            old.Dispose();
            break;
        }
        menu.Opening += (s, e) => {
            try { item.Checked = IsEnabled(); }
            catch { item.Checked = false; }
        };
        item.Click += (s, e) => {
            try
            {
                if (IsEnabled())
                {
                    RemoveLegacy();
                    File.Delete(Link);
                }
                else
                {
                    string temporary = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".lnk");
                    byte[] previous = File.Exists(Link) ? File.ReadAllBytes(Link) : null;
                    try
                    {
                        SaveLink(temporary, Application.ExecutablePath);
                        Directory.CreateDirectory(Path.GetDirectoryName(Link));
                        File.Copy(temporary, Link, true);
                        try { RemoveLegacy(); }
                        catch
                        {
                            if (previous == null) File.Delete(Link);
                            else File.WriteAllBytes(Link, previous);
                            throw;
                        }
                    }
                    finally
                    {
                        try { if (File.Exists(temporary)) File.Delete(temporary); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
                item.Checked = IsEnabled();
            }
            catch (Exception error)
            {
                if (error is UnauthorizedAccessException || error is System.Security.SecurityException ||
                    error.HResult == unchecked((int)0x80070005))
                {
                    if (MessageBox.Show(monitor, "Windows не разрешила изменить автозагрузку. " +
                        "Проверьте, на какой EXE указывает ярлык PC Monitor Compact.\r\n\r\n" +
                        "Открыть папку автозагрузки этого пользователя?",
                        Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(Link)) { UseShellExecute = true }); }
                        catch (Exception openError) { MessageBox.Show(monitor, openError.Message, Name); }
                    }
                    return;
                }
                MessageBox.Show(monitor, "Не удалось изменить автозагрузку.\r\n" + error.Message,
                    Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
    }

    static string Legacy()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key == null ? null : key.GetValue(Name) as string;
    }

    static void RemoveLegacy()
    {
        if (Legacy() == null) return;
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            if (key != null) key.DeleteValue(Name, false);
    }

    static bool IsEnabled()
    {
        return (File.Exists(Link) && string.Equals(LinkTarget(Link), Application.ExecutablePath,
            StringComparison.OrdinalIgnoreCase)) || string.Equals(Legacy(), Command, StringComparison.OrdinalIgnoreCase);
    }

    internal static void Migrate(string executable)
    {
        if (!IsEnabled()) return;
        if (File.Exists(Link)) SaveLink(Link, executable);
        else
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (key != null) key.SetValue(Name, "\"" + executable + "\"");
    }

    internal static void RetargetIfPresent(string executable)
    {
        if (!File.Exists(Link)) return;
        string target = LinkTarget(Link);
        if (string.IsNullOrEmpty(target)) return;
        string name = Path.GetFileName(target);
        if (name.StartsWith("PC-Monitor-Compact", StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            SaveLink(Link, executable);
    }

    internal static void SaveLink(string path, string executable)
    {
        UseLink(path, shortcut => {
            shortcut.TargetPath = executable;
            shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
            shortcut.IconLocation = executable + ",0";
            shortcut.WindowStyle = 1;
            shortcut.Save();
        });
    }

    internal static string LinkTarget(string path)
    {
        string target = null;
        UseLink(path, shortcut => target = (string)shortcut.TargetPath);
        return target;
    }

    static void UseLink(string path, Action<dynamic> operation)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        object link = null;
        try
        {
            link = ((dynamic)shell).CreateShortcut(path);
            operation(link);
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
