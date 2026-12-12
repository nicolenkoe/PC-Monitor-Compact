using System;
using System.IO;
using System.Reflection;

static class CheckOfflineSetup
{
    static int Main(string[] args)
    {
        try
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            string root = args[1];
            Directory.CreateDirectory(root);
            string settings = Path.Combine(root, "appearance-v1.txt");
            File.WriteAllText(settings, "keep existing settings");
            var installer = Assembly.LoadFrom(args[0]);
            var method = installer.GetType("OfflineSetup").GetMethod("Install", BindingFlags.Static | BindingFlags.NonPublic);
            var app = (string)method.Invoke(null, new object[] { args[0], root, null });
            if (!File.Exists(app) || File.ReadAllText(settings) != "keep existing settings" ||
                !File.Exists(Path.Combine(root, "runtime", "Python312", "python.exe")) ||
                !File.Exists(Path.Combine(root, "translator-en-ru-v1", "ready")) ||
                !File.Exists(Path.Combine(root, "silero-v5.6", "runtime", "torch", "__init__.py")) ||
                File.Exists(Path.Combine(root, "silero-v5.6", "v5_6_ru.pt")))
                throw new Exception("Offline installation is incomplete or unexpectedly contains the voice model.");
            Console.WriteLine("Offline package extracted and retained existing settings: " + app);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
