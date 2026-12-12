using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class LocalUpdate
{
    static readonly AssemblyName Current = AssemblyName.GetAssemblyName(Application.ExecutablePath);
    internal static string VersionLabel { get { return "Версия " + Current.Version.ToString(2); } }
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);

    static string DownloadsFolder()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr path;
        int result = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out path);
        try { return result == 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    internal static string FindBestUpdate(string[] folders, AssemblyName current)
    {
        return folders.Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(folder => FindNewer(folder, current))
            .Where(path => path != null)
            .OrderByDescending(path => ReadVersion(path, current.Name))
            .FirstOrDefault();
    }

    internal static string FindNewer(string folder, AssemblyName current)
    {
        if (!Directory.Exists(folder)) return null;
        return Directory.EnumerateFiles(folder, "PC-Monitor-Compact*.exe")
            .Select(path => new { Path = path, Version = ReadVersion(path, current.Name) })
            .Where(item => item.Version != null && item.Version > current.Version)
            .OrderByDescending(item => item.Version).Select(item => item.Path).FirstOrDefault();
    }

    static Version ReadVersion(string path, string name)
    {
        try
        {
            var file = AssemblyName.GetAssemblyName(path);
            return file.Name == name ? file.Version : null;
        }
        catch (BadImageFormatException) { return null; }
        catch (IOException) { return null; }
    }

    internal static void Check(Form owner, Action<Action> restart)
    {
        try
        {
            string path = FindBestUpdate(new[] { Path.GetDirectoryName(Application.ExecutablePath),
                DownloadsFolder(), LocalTranslation.ReadResource("UpdateSource.txt").Trim() }, Current);
            if (path == null)
            {
                var choice = MessageBox.Show(owner,
                    "В папке программы, «Загрузках» и папке выпусков нет более новой сборки.\r\n\r\n" +
                    "Да — выбрать EXE из другой папки.\r\nНет — перезапустить текущую версию.",
                    "Обновление PC Monitor", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
                if (choice == DialogResult.Cancel) return;
                if (choice == DialogResult.No)
                {
                    restart(RestartCurrent);
                    return;
                }
                using (var dialog = new OpenFileDialog { Filter = "Приложение PC Monitor (*.exe)|*.exe",
                    CheckFileExists = true, Title = "Выберите EXE PC Monitor", InitialDirectory = DownloadsFolder() })
                {
                    if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                    path = dialog.FileName;
                }
            }
            Version version = ReadVersion(path, Current.Name);
            if (version == Current.Version)
            {
                restart(RestartCurrent);
                return;
            }
            if (version == null || version < Current.Version)
                throw new InvalidOperationException("Выберите более новую сборку PC Monitor Compact.");
            if (MessageBox.Show(owner, "Запустить версию " + version.ToString(2) + "? Текущий монитор закроется.",
                "Обновление PC Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string executable = StageUpdate(path, version, Current.Name, LocalTranslation.Settings);
            restart(() => {
                StartAfterExit(executable);
                try
                {
                    WindowsStartup.Migrate(executable);
                }
                catch (Exception error)
                {
                    MessageBox.Show(owner, "Новая версия запущена. Автозагрузку нужно включить в её меню.\r\n" +
                        error.Message, "Обновление PC Monitor");
                }
            });
        }
        catch (Exception error)
        {
            MessageBox.Show(owner, error.Message, "Обновление PC Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    internal static string FindEncoder()
    {
        string adjacent = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(adjacent)) return adjacent;

        // Older updater versions copied the application without this sidecar.
        string releaseFolder = LocalTranslation.ReadResource("UpdateSource.txt").Trim();
        string release = Path.Combine(releaseFolder, "PC-Monitor-Compact-v" + Current.Version.ToString(2) + ".exe");
        return ReadVersion(release, Current.Name) == Current.Version
            ? Path.Combine(releaseFolder, "ffmpeg.exe") : adjacent;
    }

    static void RestartCurrent()
    {
        StartAfterExit(Application.ExecutablePath);
    }

    internal static string StageUpdate(string source, Version version, string assembly, string settings)
    {
        string destination = Path.Combine(settings, "updates",
            version.ToString() + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        string executable = Path.Combine(destination, "PC-Monitor-Compact.exe");
        string encoder = Path.Combine(Path.GetDirectoryName(source), "ffmpeg.exe");
        if (File.Exists(encoder))
            File.Copy(encoder, Path.Combine(destination, Path.GetFileName(encoder)));
        File.Copy(source, executable);
        if (ReadVersion(executable, assembly) != version)
            throw new IOException("Скопированная сборка не прошла проверку версии.");
        return executable;
    }

    static void StartAfterExit(string executable)
    {
        using (var current = Process.GetCurrentProcess())
        using (Process.Start(new ProcessStartInfo(executable, "--wait-for-restart " + current.Id) {
            WorkingDirectory = Path.GetDirectoryName(executable), UseShellExecute = false
        })) { }
    }
}
