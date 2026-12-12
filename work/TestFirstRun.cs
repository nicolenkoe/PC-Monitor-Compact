using System;
using System.IO;
using System.Windows.Forms;

static class TestFirstRun
{
    [STAThread]
    static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "pcmon-firstrun-test");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        string bundle = Path.Combine(root, "bundle");
        string settings = Path.Combine(root, "settings");
        Touch(Path.Combine(bundle, "runtime", "Python312", "python.exe"));
        Touch(Path.Combine(bundle, "translator-en-ru-v1", "ready"));
        Touch(Path.Combine(bundle, "silero-v5.6", "v5_6_ru.pt"));
        Touch(Path.Combine(bundle, "silero-v5.6", "runtime", "torch", "__init__.py"));
        File.WriteAllText(Path.Combine(bundle, "appearance-v1.txt"), "from-bundle");
        Application.EnableVisualStyles();
        using (var window = new FirstRunWindow(bundle, settings))
            window.ShowDialog();
        if (!FirstRunSetup.IsReady(settings)) Environment.Exit(2);
        if (File.ReadAllText(Path.Combine(settings, "appearance-v1.txt")) != "from-bundle") Environment.Exit(3);
        File.WriteAllText(Path.Combine(settings, "appearance-v1.txt"), "keep");
        FirstRunSetup.CopyBundle(bundle, settings);
        if (File.ReadAllText(Path.Combine(settings, "appearance-v1.txt")) != "keep") Environment.Exit(4);
        Console.WriteLine("OK");
    }

    static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, "x");
    }
}
