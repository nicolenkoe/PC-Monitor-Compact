using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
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

    internal static string FindPinnedPreview(string releases, AssemblyName current)
    {
        string project = Path.GetDirectoryName(releases);
        if (string.IsNullOrEmpty(project)) return null;
        string directory = Path.Combine(project, "work", "staging");
        string marker = Path.Combine(directory, "desktop-preview.json");
        if (!File.Exists(marker)) return null;
        try
        {
            var record = new JavaScriptSerializer { MaxJsonLength = 4096 }
                .Deserialize<System.Collections.Generic.Dictionary<string, string>>(File.ReadAllText(marker));
            string file, hash;
            if (record == null || !record.TryGetValue("File", out file) || !record.TryGetValue("Sha256", out hash) ||
                string.IsNullOrWhiteSpace(file) || hash == null || hash.Length != 64 || file != Path.GetFileName(file) ||
                !string.Equals(Path.GetExtension(file), ".exe", StringComparison.OrdinalIgnoreCase)) return null;
            string path = Path.Combine(directory, file);
            Version version = ReadVersion(path, current.Name);
            if (version == null || version <= current.Version) return null;
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""),
                    hash, StringComparison.OrdinalIgnoreCase) ? path : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    static int dailyArmed;
    static int dailyRan;

    internal static void ScheduleDaily(Form owner, Action<Action> restart)
    {
        if (ReleaseApi() == null || Interlocked.Exchange(ref dailyArmed, 1) == 1) return;
        owner.Shown += (s, e) => BeginDaily(owner, restart);
    }

    static void BeginDaily(Form owner, Action<Action> restart)
    {
        if (Interlocked.Exchange(ref dailyRan, 1) == 1) return;
        string stamp = Path.Combine(LocalTranslation.Settings, "update-check.txt");
        try
        {
            if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < TimeSpan.FromHours(24))
                return;
            Directory.CreateDirectory(LocalTranslation.Settings);
            File.WriteAllText(stamp, DateTime.UtcNow.ToString("o"));
        }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        Task.Run(() => {
            RemoteRelease remote;
            try { remote = FetchRelease(); }
            catch (Exception) { return; }
            if (remote == null || remote.Version <= Current.Version) return;
            try
            {
                owner.BeginInvoke((Action)(() => {
                    if (owner.IsDisposed) return;
                    if (MessageBox.Show(owner, "Нашлась версия " + remote.Version.ToString(2) + ". Установить сейчас?",
                        "Обновление PC Monitor", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                        return;
                    try
                    {
                        string file = DownloadRelease(owner, remote);
                        Apply(owner, restart, file, remote.Version);
                    }
                    catch (Exception error)
                    {
                        MessageBox.Show(owner, error.Message, "Обновление PC Monitor",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }));
            }
            catch (InvalidOperationException) { }
        });
    }

    internal static void Check(Form owner, Action<Action> restart)
    {
        try
        {
            RemoteRelease remote = ReleaseApi() == null ? null : FetchRelease();
            string local = FindLocalNewer();
            Version localVersion = local == null ? null : ReadVersion(local, Current.Name);
            bool remoteWins = remote != null && remote.Version > Current.Version &&
                (localVersion == null || remote.Version >= localVersion);
            if (remoteWins)
            {
                Apply(owner, restart, DownloadRelease(owner, remote), remote.Version);
                return;
            }
            if (localVersion != null && localVersion > Current.Version)
            {
                Apply(owner, restart, local, localVersion);
                return;
            }
            MessageBox.Show(owner, "Новых обновлений нет. Сейчас версия " + Current.Version.ToString(2) + ".",
                "Обновление PC Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error)
        {
            MessageBox.Show(owner, error.Message, "Обновление PC Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static void Apply(Form owner, Action<Action> restart, string path, Version version)
    {
        string executable = StageUpdate(path, version, Current.Name, LocalTranslation.Settings);
        restart(() => {
            StartAfterExit(executable);
            try { WindowsStartup.Migrate(executable); }
            catch (Exception error)
            {
                MessageBox.Show(owner, "Новая версия запущена. Автозагрузку нужно включить в её меню.\r\n" +
                    error.Message, "Обновление PC Monitor");
            }
        });
    }

    static string FindLocalNewer()
    {
        string releases = ReadSource().Trim();
        string executableFolder = Path.GetDirectoryName(Application.ExecutablePath);
        string project = Path.GetDirectoryName(releases);
        string staging = string.IsNullOrEmpty(project) ? null : Path.Combine(project, "work", "staging");
        if (staging != null && (string.Equals(executableFolder, staging, StringComparison.OrdinalIgnoreCase) ||
            executableFolder.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            executableFolder = null;
        string path = FindBestUpdate(new[] { executableFolder, DownloadsFolder(), releases }, Current);
        string preview = FindPinnedPreview(releases, Current);
        if (preview != null && (path == null || ReadVersion(preview, Current.Name) > ReadVersion(path, Current.Name)))
            return preview;
        return path;
    }

    static string ReadSource()
    {
        string text = LocalTranslation.ReadResource("UpdateSource.txt") ?? "";
        return text.Trim().TrimStart('\uFEFF');
    }

    static string ReleaseApi()
    {
        foreach (string raw in ReadSource().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string value = raw.Trim();
            if (value.StartsWith("https://api.github.com/repos/", StringComparison.OrdinalIgnoreCase) &&
                value.IndexOf("/releases/latest", StringComparison.OrdinalIgnoreCase) > 0 &&
                value.IndexOf('"') < 0 && value.IndexOf(' ') < 0)
                return value;
        }
        return null;
    }

    static RemoteRelease FetchRelease()
    {
        string api = ReleaseApi();
        if (api == null) return null;
        string file = Path.Combine(Path.GetTempPath(), "pc-monitor-release-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            FirstRunSetup.DownloadFile(api, file, 2000000);
            return ParseRelease(File.ReadAllText(file));
        }
        finally
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (IOException) { }
        }
    }

    internal static RemoteRelease ParseRelease(string json)
    {
        var root = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 }
            .DeserializeObject(json) as Dictionary<string, object>;
        if (root == null) return null;
        object tagObject;
        if (!root.TryGetValue("tag_name", out tagObject)) return null;
        Version version = ParseTag(tagObject as string);
        object assetsObject;
        if (version == null || !root.TryGetValue("assets", out assetsObject)) return null;
        var assets = assetsObject as IEnumerable;
        if (assets == null || assetsObject is string) return null;
        foreach (object item in assets)
        {
            var asset = item as Dictionary<string, object>;
            if (asset == null) continue;
            object nameObject, urlObject;
            if (!asset.TryGetValue("name", out nameObject) || !asset.TryGetValue("browser_download_url", out urlObject))
                continue;
            string name = nameObject as string;
            string url = urlObject as string;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.IndexOf("PC-Monitor", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://objects.githubusercontent.com/", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://release-assets.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
                continue;
            return new RemoteRelease { Version = version, Url = StableDownload(url, name) };
        }
        return null;
    }

    static string StableDownload(string versionedUrl, string name)
    {
        const string marker = "/releases/download/";
        int index = versionedUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0 || string.IsNullOrEmpty(name) || name.IndexOf('/') >= 0) return versionedUrl;
        return versionedUrl.Substring(0, index) + "/releases/latest/download/" + name;
    }

    static Version ParseTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        tag = tag.Trim();
        if (tag[0] == 'v' || tag[0] == 'V') tag = tag.Substring(1);
        int parts = tag.Split('.').Length;
        if (parts < 2 || parts > 4) return null;
        if (parts == 2) tag += ".0.0";
        else if (parts == 3) tag += ".0";
        Version version;
        return Version.TryParse(tag, out version) ? version : null;
    }

    static string DownloadRelease(Form owner, RemoteRelease remote)
    {
        string directory = Path.Combine(Path.GetTempPath(), "pc-monitor-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "PC-Monitor-Compact.exe");
        using (var window = new UpdateWindow("Скачиваю версию " + remote.Version.ToString(2) + "…",
            () => FirstRunSetup.DownloadFile(remote.Url, file, 80000000)))
        {
            if (window.ShowDialog(owner) != DialogResult.OK)
                throw new InvalidOperationException(string.IsNullOrEmpty(window.Failure) ? "Загрузка прервана." : window.Failure);
        }
        Version got = ReadVersion(file, Current.Name);
        if (got == null || got != remote.Version)
            throw new InvalidOperationException("Скачанный файл не совпал с версией на GitHub.");
        return file;
    }

    internal static string StageUpdate(string source, Version version, string assembly, string settings)
    {
        string destination = Path.Combine(settings, "updates",
            version.ToString() + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        string executable = Path.Combine(destination, "PC-Monitor-Compact.exe");
        FirstRunSetup.CopyCompanions(Path.GetDirectoryName(source), destination);
        FirstRunSetup.CopyCompanions(Path.GetDirectoryName(Application.ExecutablePath), destination);
        FirstRunSetup.WriteInstallFiles(destination);
        File.Copy(source, executable, true);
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

sealed class RemoteRelease
{
    internal Version Version;
    internal string Url;
}

sealed class UpdateWindow : Form
{
    readonly Label text = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    readonly Action work;
    internal string Failure;

    internal UpdateWindow(string caption, Action work)
    {
        this.work = work;
        Text = "PC Monitor Compact";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ControlBox = false;
        TopMost = true;
        ClientSize = new Size(420, 120);
        Font = new Font("Segoe UI", 11f);
        text.Text = caption;
        Controls.Add(text);
        Shown += OnShown;
    }

    async void OnShown(object sender, EventArgs e)
    {
        try
        {
            await Task.Run(work);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception error)
        {
            Failure = error.Message;
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
