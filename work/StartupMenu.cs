using System;
using System.ComponentModel;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class StartupMenu
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "PC Monitor Compact";

    internal static void Install(ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem("Автозагрузка");
        item.Click += Toggle;
        menu.Opening += Refresh;
        menu.Items.Insert(menu.Items.Count - 1, item);
    }

    static string Command()
    {
        return "\"" + Application.ExecutablePath + "\"";
    }

    static bool IsEnabled(RegistryKey key)
    {
        return key != null && string.Equals(key.GetValue(ValueName) as string,
            Command(), StringComparison.OrdinalIgnoreCase);
    }

    static void Refresh(object sender, CancelEventArgs args)
    {
        var menu = (ContextMenuStrip)sender;
        var item = (ToolStripMenuItem)menu.Items[menu.Items.Count - 2];
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                item.Checked = IsEnabled(key);
        }
        catch (UnauthorizedAccessException) { item.Checked = false; }
        catch (SecurityException) { item.Checked = false; }
        catch (IOException) { item.Checked = false; }
    }

    static void Toggle(object sender, EventArgs args)
    {
        var item = (ToolStripMenuItem)sender;
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (IsEnabled(key))
                    key.DeleteValue(ValueName, false);
                else
                    key.SetValue(ValueName, Command(), RegistryValueKind.String);
                item.Checked = IsEnabled(key);
            }
        }
        catch (UnauthorizedAccessException) { ShowError(); }
        catch (SecurityException) { ShowError(); }
        catch (IOException) { ShowError(); }
    }

    static void ShowError()
    {
        MessageBox.Show("Не удалось изменить настройку автозагрузки.",
            "PC Monitor Compact", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
