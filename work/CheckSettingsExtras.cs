using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

static class CheckSettingsExtras
{
    [STAThread]
    static int Main(string[] args)
    {
        var executable = Assembly.LoadFrom(args[0]);
        using (var form = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow", true), true))
        {
            var helper = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ScreenTranslator");
            const BindingFlags Methods = BindingFlags.Static | BindingFlags.NonPublic;
            var startup = helper.GetType("WindowsStartup", true);
            string shortcut = Path.Combine(args[1], "startup-test.lnk");
            startup.GetMethod("SaveLink", Methods).Invoke(null, new object[] { shortcut, args[0] });
            if (!string.Equals((string)startup.GetMethod("LinkTarget", Methods)
                .Invoke(null, new object[] { shortcut }), args[0], StringComparison.OrdinalIgnoreCase))
                throw new Exception("Startup shortcut target did not round-trip.");
            if (form.ContextMenuStrip.Items.Cast<ToolStripItem>().Any(item => item.Text.StartsWith("Непрозрачность")))
                throw new Exception("Legacy opacity entries are still present.");
            var update = helper.GetType("LocalUpdate", true);
            var previous = new AssemblyName(executable.GetName().FullName) { Version = new Version(1, 7) };
            if (update.GetMethod("FindNewer", Methods).Invoke(null, new object[] { args[1], previous }) == null)
                throw new Exception("Update did not recognize the newer build.");
            var noticeType = helper.GetType("ScreenshotNotice", true);
            using (var notice = (Form)Activator.CreateInstance(noticeType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { form, "Изображения → PC Monitor Compact" }, null))
            {
                if (!(bool)noticeType.GetProperty("ShowWithoutActivation", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(notice, null) || !notice.Controls[0].Text.Contains("Скопирован в буфер обмена"))
                    throw new Exception("Screenshot notification is incomplete.");
            }
            form.Close();
        }
        Console.WriteLine("Passed startup shortcut, opacity menu, local update discovery and silent screenshot notice.");
        return 0;
    }
}
