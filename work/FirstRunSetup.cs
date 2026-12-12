using System;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class FirstRunSetup
{
    const string AppConfig =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n  <runtime>\r\n" +
        "    <AppContextSwitchOverrides value=\"Switch.System.Windows.Forms.DoNotScaleForDpiChanges=true\" />\r\n" +
        "  </runtime>\r\n</configuration>\r\n";

    internal static string HomeExecutable(string settings)
    {
        return Path.Combine(settings, "app", "PC-Monitor-Compact.exe");
    }

    internal static bool IsReady(string settings)
    {
        return HasPython(settings) &&
            File.Exists(Path.Combine(settings, "translator-en-ru-v1", "ready")) &&
            File.Exists(Path.Combine(settings, "silero-v5.6", "v5_6_ru.pt")) &&
            SileroVoice.EngineReady();
    }

    internal static bool HasPython(string settings)
    {
        if (File.Exists(Path.Combine(settings, "runtime", "Python312", "python.exe"))) return true;
        try { return File.Exists(LocalTranslation.FindPython()); }
        catch (InvalidOperationException) { return false; }
    }

    internal static string InstallPrompt(string settings)
    {
        var missing = new List<string>();
        if (!HasPython(settings)) missing.Add("Python");
        if (!File.Exists(Path.Combine(settings, "translator-en-ru-v1", "ready"))) missing.Add("перевод");
        if (!File.Exists(Path.Combine(settings, "silero-v5.6", "v5_6_ru.pt")) || !SileroVoice.EngineReady())
            missing.Add("голос");
        if (!File.Exists(FfmpegPath())) missing.Add("запись видео");
        if (missing.Count == 0) return "Всё уже установлено.";
        return "Нажмите «Установить».\r\nНе хватает: " + string.Join(", ", missing) + ".\r\nТо, что уже стоит, программа не трогает.";
    }

    internal static void Ensure()
    {
        string settings = LocalTranslation.Settings;
        string home = HomeExecutable(settings);
        if (!string.Equals(Application.ExecutablePath, home, StringComparison.OrdinalIgnoreCase))
        {
            CopyBundleIfPresent(settings);
            CloseRunningCopy(home);
            PublishHome(home);
            WindowsStartup.SaveLink(DesktopShortcut(), home);
            try { WindowsStartup.RetargetIfPresent(home); }
            catch (Exception) { }
            int id;
            using (var current = Process.GetCurrentProcess()) id = current.Id;
            Process.Start(new ProcessStartInfo(home, "--wait-for-restart " + id) {
                WorkingDirectory = Path.GetDirectoryName(home),
                UseShellExecute = false
            });
            Environment.Exit(0);
        }
        WindowsStartup.SaveLink(DesktopShortcut(), home);
        try { WindowsStartup.RetargetIfPresent(home); }
        catch (Exception) { }
        CopyBundleIfPresent(settings);
        if (ReadyEnough()) return;
        using (var window = new SetupWindow(settings))
            window.ShowDialog();
    }

    static bool ReadyEnough()
    {
        return IsReady(LocalTranslation.Settings) && File.Exists(FfmpegPath());
    }

    static void CopyBundleIfPresent(string settings)
    {
        if (IsReady(settings)) return;
        string bundle = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Данные");
        if (!Directory.Exists(bundle)) return;
        using (var window = new FirstRunWindow(bundle, settings))
            window.ShowDialog();
    }

    static string DesktopShortcut()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "PC Monitor Compact.lnk");
    }

    static string FfmpegPath()
    {
        return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "ffmpeg.exe");
    }

    static void CloseRunningCopy(string home)
    {
        int self = Process.GetCurrentProcess().Id;
        var ids = new List<int>();
        foreach (Process process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == self) continue;
                if (!process.ProcessName.StartsWith("PC-Monitor", StringComparison.OrdinalIgnoreCase)) continue;
                ids.Add(process.Id);
            }
            catch (InvalidOperationException) { }
            finally { process.Dispose(); }
        }
        foreach (int id in ids) StopProcess(id);
        for (int attempt = 0; attempt < 20 && File.Exists(home) && !CanReplace(home); attempt++)
        {
            foreach (int id in ids) StopProcess(id);
            System.Threading.Thread.Sleep(250);
        }
    }

    static void StopProcess(int id)
    {
        try
        {
            using (Process process = Process.GetProcessById(id))
            {
                if (process.HasExited) return;
                try { process.CloseMainWindow(); } catch (InvalidOperationException) { }
                if (process.WaitForExit(2000)) return;
                try { process.Kill(); } catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
                process.WaitForExit(3000);
            }
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    static bool CanReplace(string path)
    {
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static void PublishHome(string home)
    {
        string directory = Path.GetDirectoryName(home);
        Directory.CreateDirectory(directory);
        if (!string.Equals(Application.ExecutablePath, home, StringComparison.OrdinalIgnoreCase))
        {
            IOException last = null;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    File.Copy(Application.ExecutablePath, home, true);
                    last = null;
                    break;
                }
                catch (IOException error)
                {
                    last = error;
                    CloseRunningCopy(home);
                    System.Threading.Thread.Sleep(400);
                }
            }
            if (last != null) throw last;
        }
        CopyCompanions(Path.GetDirectoryName(Application.ExecutablePath), directory);
        WriteInstallFiles(directory);
    }

    internal static void CopyCompanions(string fromDirectory, string toDirectory)
    {
        if (string.IsNullOrEmpty(fromDirectory) || string.IsNullOrEmpty(toDirectory)) return;
        Directory.CreateDirectory(toDirectory);
        foreach (string name in new[] { "ffmpeg.exe", "UiQuery.exe" })
        {
            string source = Path.Combine(fromDirectory, name);
            string destination = Path.Combine(toDirectory, name);
            if (!File.Exists(source) || string.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(source, destination, true);
        }
    }

    internal static void WriteInstallFiles(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "PC-Monitor-Compact.exe.config"), AppConfig, Encoding.UTF8);
        string query = Path.Combine(directory, "UiQuery.exe");
        if (!File.Exists(query)) ExtractUiQuery(query);
    }

    static void ExtractUiQuery(string destination)
    {
        using (var resource = typeof(FirstRunSetup).Assembly.GetManifestResourceStream("UiQuery.exe"))
        {
            if (resource == null)
                throw new InvalidOperationException("В установщике нет служебного файла. Соберите программу ещё раз.");
            using (var file = File.Create(destination))
                resource.CopyTo(file);
        }
    }

    internal static void DownloadMissing(string settings, Action<string> status)
    {
        if (!HasPython(settings)) InstallPython(settings, status);
        if (!File.Exists(Path.Combine(settings, "translator-en-ru-v1", "ready")))
        {
            status("Скачиваю перевод…");
            LocalTranslation.Setup();
        }
        if (!File.Exists(Path.Combine(settings, "silero-v5.6", "v5_6_ru.pt")) || !SileroVoice.EngineReady())
        {
            status("Скачиваю голос…");
            SileroVoice.InstallSilent();
        }
        string ffmpeg = FfmpegPath();
        if (!File.Exists(ffmpeg)) DownloadFfmpeg(ffmpeg, status);
        if (!IsReady(settings) || !File.Exists(ffmpeg))
            throw new InvalidOperationException(InstallPrompt(settings));
    }

    static void InstallPython(string settings, Action<string> status)
    {
        status("Скачиваю Python…");
        string destination = Path.Combine(settings, "runtime", "Python312");
        Directory.CreateDirectory(destination);
        string package = Path.Combine(Path.GetTempPath(), "python-3.12.10-amd64.exe");
        DownloadFile("https://www.python.org/ftp/python/3.12.10/python-3.12.10-amd64.exe", package, 80000000);
        status("Устанавливаю Python…");
        var info = new ProcessStartInfo(package,
            "/quiet InstallAllUsers=0 PrependPath=0 Include_test=0 Include_doc=0 Include_pip=1 " +
            "Shortcuts=0 AssociateFiles=0 TargetDir=\"" + destination + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var process = Process.Start(info))
        {
            if (!process.WaitForExit(20 * 60 * 1000))
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                throw new InvalidOperationException("Установка Python не закончилась.");
            }
        }
        if (HasPython(settings)) return;
        throw new InvalidOperationException("Новый Python не встал. Уже установленный программа не трогает. Нажмите «Установить» ещё раз.");
    }

    static void DownloadFfmpeg(string destination, Action<string> status)
    {
        status("Скачиваю запись видео…");
        string zip = Path.Combine(Path.GetTempPath(), "ffmpeg-essentials.zip");
        DownloadFile("https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip", zip, 220000000);
        string folder = Path.Combine(Path.GetTempPath(), "ffmpeg-essentials-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var info = new ProcessStartInfo(SystemTool("tar.exe"), "-xf \"" + zip + "\" -C \"" + folder + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var process = Process.Start(info))
        {
            if (!process.WaitForExit(3 * 60 * 1000) || process.ExitCode != 0)
                throw new InvalidOperationException("Не удалось распаковать запись видео.");
        }
        string found = Directory.EnumerateFiles(folder, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (found == null) throw new InvalidOperationException("В архиве видео нет нужного файла.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        File.Copy(found, destination, true);
    }

    internal static void DownloadFile(string url, string destination, long maxBytes)
    {
        if (!Allowed(url)) throw new InvalidOperationException("Ссылка для загрузки не подходит.");
        string partial = destination + ".part";
        var info = new ProcessStartInfo(SystemTool("curl.exe"),
            "--fail --location --silent --show-error --connect-timeout 20 --max-time 1200 --retry 2 " +
            "--max-filesize " + maxBytes + " --user-agent \"PC-Monitor-Compact\" --output \"" + partial + "\" \"" + url + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var process = Process.Start(info))
        {
            if (!process.WaitForExit(25 * 60 * 1000))
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                throw new InvalidOperationException("Загрузка не закончилась.");
            }
            if (process.ExitCode != 0 || !File.Exists(partial) || new FileInfo(partial).Length == 0)
                throw new InvalidOperationException("Не удалось скачать файл. Проверьте интернет.");
        }
        if (File.Exists(destination)) File.Delete(destination);
        File.Move(partial, destination);
    }

    static bool Allowed(string url)
    {
        if (string.IsNullOrEmpty(url) || url.IndexOf('"') >= 0 || url.IndexOf(' ') >= 0) return false;
        Uri uri;
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        string host = uri.Host;
        return host.Equals("www.python.org", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("www.gyan.dev", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    static string SystemTool(string file)
    {
        string root = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        string native = Path.Combine(root, "Sysnative", file);
        if (File.Exists(native)) return native;
        string system = Path.Combine(Environment.SystemDirectory, file);
        if (File.Exists(system)) return system;
        throw new InvalidOperationException("Не найден " + file + ".");
    }

    internal static void CopyBundle(string bundle, string settings)
    {
        Directory.CreateDirectory(settings);
        CopyTree(Path.Combine(bundle, "translator-en-ru-v1"), Path.Combine(settings, "translator-en-ru-v1"));
        CopyTree(Path.Combine(bundle, "silero-v5.6"), Path.Combine(settings, "silero-v5.6"));
        CopyTree(Path.Combine(bundle, "runtime"), Path.Combine(settings, "runtime"));
        string appearance = Path.Combine(bundle, "appearance-v1.txt");
        string appearanceDest = Path.Combine(settings, "appearance-v1.txt");
        if (File.Exists(appearance) && !File.Exists(appearanceDest))
            File.Copy(appearance, appearanceDest);
        if (!IsReady(settings))
            throw new InvalidOperationException(
                "Не удалось скопировать Python, перевод и голос. Оставьте архив на диске, где есть место, и откройте программу ещё раз.");
    }

    static void CopyTree(string source, string destination)
    {
        if (!Directory.Exists(source))
            throw new InvalidOperationException("В архиве нет папки «" + Path.GetFileName(source) + "».");
        string robocopy = Path.Combine(Environment.SystemDirectory, "robocopy.exe");
        var info = new ProcessStartInfo(robocopy,
            "\"" + source + "\" \"" + destination + "\" /E /XO /R:1 /W:1 /NFL /NDL /NJH /NJS /nc /ns /np")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using (var process = Process.Start(info))
        {
            if (!process.WaitForExit(30 * 60 * 1000))
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                throw new InvalidOperationException("Копирование «" + Path.GetFileName(source) + "» не закончилось.");
            }
            if (process.ExitCode >= 8)
                throw new InvalidOperationException("Не удалось скопировать «" + Path.GetFileName(source) + "».");
        }
    }
}

sealed class FirstRunWindow : Form
{
    readonly string bundle;
    readonly string settings;
    readonly Label text = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    readonly Stopwatch clock = new Stopwatch();
    readonly Timer tick = new Timer { Interval = 1000 };

    internal FirstRunWindow(string bundle, string settings)
    {
        this.bundle = bundle;
        this.settings = settings;
        Text = "PC Monitor Compact";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ControlBox = false;
        TopMost = true;
        ClientSize = new Size(460, 150);
        Font = new Font("Segoe UI", 11f);
        text.Text = Status();
        Controls.Add(text);
        tick.Tick += (s, e) => text.Text = Status();
        Shown += OnShown;
    }

    string Status()
    {
        return "Первый запуск.\r\nКопирую Python, перевод и голос.\r\nПодождите. Прошло " +
            (int)clock.Elapsed.TotalMinutes + " мин " + clock.Elapsed.Seconds + " сек.";
    }

    async void OnShown(object sender, EventArgs e)
    {
        clock.Start();
        tick.Start();
        try
        {
            await Task.Run(() => FirstRunSetup.CopyBundle(bundle, settings));
            Close();
        }
        catch (Exception error)
        {
            tick.Stop();
            text.Text = error.Message;
            text.Dock = DockStyle.Top;
            text.Height = 100;
            ControlBox = true;
            var close = new Button { Text = "Закрыть", DialogResult = DialogResult.OK };
            close.SetBounds(180, 108, 100, 30);
            Controls.Add(close);
            AcceptButton = close;
            CancelButton = close;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tick.Dispose();
        base.Dispose(disposing);
    }
}

sealed class SetupWindow : Form
{
    readonly string settings;
    readonly Label text = new Label { Dock = DockStyle.Top, Height = 90, TextAlign = ContentAlignment.MiddleCenter };
    readonly Button install = new Button { Text = "Установить" };
    readonly Stopwatch clock = new Stopwatch();
    readonly Timer tick = new Timer { Interval = 1000 };
    string detail;

    internal SetupWindow(string settings)
    {
        this.settings = settings;
        detail = FirstRunSetup.InstallPrompt(settings);
        Text = "PC Monitor Compact";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        ClientSize = new Size(460, 160);
        Font = new Font("Segoe UI", 11f);
        text.Text = detail;
        install.SetBounds(160, 108, 140, 36);
        install.Click += OnInstall;
        Controls.Add(text);
        Controls.Add(install);
        AcceptButton = install;
        tick.Tick += (s, e) => text.Text = detail + "\r\nПрошло " +
            (int)clock.Elapsed.TotalMinutes + " мин " + clock.Elapsed.Seconds + " сек.";
    }

    async void OnInstall(object sender, EventArgs e)
    {
        install.Enabled = false;
        ControlBox = false;
        clock.Start();
        tick.Start();
        try
        {
            await Task.Run(() => FirstRunSetup.DownloadMissing(settings, SetDetail));
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception error)
        {
            tick.Stop();
            detail = error.Message;
            try
            {
                File.WriteAllText(Path.Combine(settings, "install-error.txt"), error.ToString());
            }
            catch (IOException) { }
            text.Text = detail;
            install.Text = "Закрыть";
            install.Enabled = true;
            install.Click -= OnInstall;
            install.Click += (s, args) => Close();
            ControlBox = true;
            CancelButton = install;
        }
    }

    void SetDetail(string value)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke((Action)(() => SetDetail(value)));
        else detail = value;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tick.Dispose();
        base.Dispose(disposing);
    }
}
