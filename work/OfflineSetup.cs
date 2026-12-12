using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class OfflineSetup
{
    const string Executable = "PC-Monitor-Compact-v1.20.exe";
    const string Marker = "PCMCSETUPV1";

    [STAThread]
    static void Main()
    {
        EnableLongPaths();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var dialog = new Form {
            Text = "Установка PC Monitor Compact", StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(480, 200), FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false
        })
        {
            var status = new Label { Location = new Point(16, 16), Size = new Size(448, 98),
                Text = "Установка PC Monitor, Python, PyTorch и английско-русского перевода без интернета.\r\n\r\nГолос Silero загружается отдельно при первом озвучивании." };
            var progress = new ProgressBar { Location = new Point(16, 119), Size = new Size(448, 18), Visible = false };
            var install = new Button { Text = "Установить", Location = new Point(230, 154), Size = new Size(112, 30) };
            var cancel = new Button { Text = "Закрыть", Location = new Point(352, 154), Size = new Size(112, 30) };
            bool busy = false;
            string executable = null;
            cancel.Click += (s, e) => dialog.Close();
            dialog.FormClosing += (s, e) => { if (busy) e.Cancel = true; };
            install.Click += async (s, e) => {
                if (executable != null)
                {
                    try { using (Process.Start(executable)) { } dialog.Close(); }
                    catch (Exception error) { MessageBox.Show(dialog, error.Message, "PC Monitor Compact"); }
                    return;
                }
                busy = true;
                install.Enabled = cancel.Enabled = false;
                progress.Visible = true;
                status.Text = "Распаковка локальных компонентов…";
                try
                {
                    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "PC Monitor Compact");
                    var reporter = new Progress<int>(value => { if (!dialog.IsDisposed) progress.Value = value; });
                    executable = await Task.Run(() => Install(Assembly.GetExecutingAssembly().Location, root, reporter));
                    progress.Value = 100;
                    try
                    {
                        CreateShortcut(executable);
                        status.Text = "Готово. PC Monitor Compact добавлен в меню «Пуск».";
                    }
                    catch (Exception error) { status.Text = "Приложение установлено. Ярлык в меню «Пуск» не создан.\r\n" + error.Message; }
                    install.Text = "Запустить";
                }
                catch (Exception error) { status.Text = "Установка остановлена.\r\n" + error.Message; }
                finally { busy = false; install.Enabled = cancel.Enabled = true; }
            };
            dialog.Controls.AddRange(new Control[] { status, progress, install, cancel });
            dialog.AcceptButton = install;
            dialog.CancelButton = cancel;
            Application.Run(dialog);
        }
    }

    internal static string Install(string installer, string root, IProgress<int> progress)
    {
        EnableLongPaths();
        Directory.CreateDirectory(root);
        string stage = Path.Combine(root, "setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            using (var file = File.OpenRead(installer))
            using (var footer = new BinaryReader(file, Encoding.ASCII, true))
            {
                file.Seek(-Marker.Length - sizeof(long), SeekOrigin.End);
                long offset = footer.ReadInt64();
                if (Encoding.ASCII.GetString(footer.ReadBytes(Marker.Length)) != Marker ||
                    offset < 1 || offset > file.Length - Marker.Length - sizeof(long))
                    throw new InvalidDataException("Пакет установки повреждён.");
                using (var slice = new PackageStream(file, offset, file.Length - Marker.Length - sizeof(long) - offset))
                using (var archive = new ZipArchive(slice, ZipArchiveMode.Read))
                {
                    int index = 0;
                    foreach (var entry in archive.Entries)
                    {
                        foreach (string part in entry.FullName.Split('/'))
                            if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") ||
                                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                                throw new InvalidDataException("Недопустимый путь в установочном пакете.");
                        string path = Path.Combine(stage, entry.FullName.Replace('/', '\\'));
                        Directory.CreateDirectory(ExtendedPath(Path.GetDirectoryName(path)));
                        using (Stream input = entry.Open())
                        using (var output = File.Create(ExtendedPath(path))) input.CopyTo(output);
                        if (++index % 32 == 0 && progress != null) progress.Report(index * 92 / archive.Entries.Count);
                    }
                }
            }
            InstallFolder(stage, root, @"runtime\Python312", "python.exe");
            InstallFolder(stage, root, "translator-en-ru-v1", "ready");
            InstallFolder(stage, root, @"silero-v5.6\runtime", @"torch\__init__.py");
            InstallFolder(stage, root, "notices", "Components.txt");
            string app = Path.Combine(root, "app", Executable);
            Directory.CreateDirectory(Path.GetDirectoryName(app));
            if (!File.Exists(app)) File.Move(Path.Combine(stage, "app", Executable), app);
            return app;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(ExtendedPath(stage), true); }
    }

    static string ExtendedPath(string path)
    {
        return path.StartsWith(@"\\") ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
    }

    internal static void EnableLongPaths()
    {
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
    }

    static void InstallFolder(string stage, string root, string folder, string marker)
    {
        string target = Path.Combine(root, folder);
        if (File.Exists(Path.Combine(target, marker))) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        if (Directory.Exists(target))
            Directory.Move(target, target + ".before-setup-" + Guid.NewGuid().ToString("N"));
        Directory.Move(Path.Combine(stage, folder), target);
    }

    static void CreateShortcut(string executable)
    {
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        object link = null;
        try
        {
            link = ((dynamic)shell).CreateShortcut(Path.Combine(programs, "PC Monitor Compact.lnk"));
            ((dynamic)link).TargetPath = executable;
            ((dynamic)link).WorkingDirectory = Path.GetDirectoryName(executable);
            ((dynamic)link).Save();
        }
        finally
        {
            if (link != null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    sealed class PackageStream : Stream
    {
        readonly Stream file;
        readonly long offset, length;
        internal PackageStream(Stream file, long offset, long length)
        {
            this.file = file;
            this.offset = offset;
            this.length = length;
            Position = 0;
        }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position
        {
            get { return file.Position - offset; }
            set
            {
                if (value < 0 || value > length) throw new IOException("Недопустимое смещение пакета.");
                file.Position = offset + value;
            }
        }
        public override long Seek(long value, SeekOrigin origin)
        {
            Position = value + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? Position : length);
            return Position;
        }
        public override int Read(byte[] buffer, int index, int count) { return file.Read(buffer, index, (int)Math.Min(count, length - Position)); }
        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }
}
