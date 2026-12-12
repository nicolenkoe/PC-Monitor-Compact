using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class TranslatorBootstrap
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    internal static void InitializeWidgetDpi()
    {
        // WinForms otherwise rebuilds the widget font and colors when translation opens.
        Type appContext = Type.GetType("System.AppContext");
        if (appContext != null)
        {
            var setSwitch = appContext.GetMethod("SetSwitch", new[] { typeof(string), typeof(bool) });
            if (setSwitch != null)
                setSwitch.Invoke(null, new object[] { "Switch.System.Windows.Forms.DoNotScaleForDpiChanges", true });
        }
        SetThreadDpiAwarenessContext(new IntPtr(-1));
        string[] args = Environment.GetCommandLineArgs();
        int previous;
        if (args.Length != 3 || args[1] != "--wait-for-restart" || !int.TryParse(args[2], out previous)) return;
        try
        {
            using (var process = Process.GetProcessById(previous))
                if (!process.WaitForExit(10000)) Environment.Exit(0);
        }
        catch (ArgumentException) { }
    }

    internal static void Install(Form monitor)
    {
#if PCMONITOR_DEBUG
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        var helper = Assembly.LoadFrom(Path.Combine(directory, "ScreenTranslator.dll"));
        helper.GetType("ScreenTranslator", true).GetMethod("Install")
            .Invoke(null, new object[] { monitor });
#else
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ScreenTranslator.dll"))
        using (var data = new MemoryStream())
        {
            stream.CopyTo(data);
            var helper = Assembly.Load(data.ToArray());
            try
            {
                helper.GetType("ScreenTranslator", true).GetMethod("Install")
                    .Invoke(null, new object[] { monitor });
            }
            catch (TargetInvocationException error)
            {
                Exception inner = error.InnerException ?? error;
                try
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Monitor Compact");
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "startup-error.txt"), inner.ToString());
                }
                catch (IOException) { }
                throw inner;
            }
        }
#endif
    }
}
