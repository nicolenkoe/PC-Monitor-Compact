using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class RegionVideo : Form
{
    const int FramesPerSecond = 10;
    readonly Timer timer = new Timer { Interval = 1000 / FramesPerSecond };
    readonly Rectangle region;
    readonly AviFile video;
    readonly ScrollScreenshotSession.CaptureOutline outline;
    readonly bool includeWidget;
    readonly Stopwatch elapsed = new Stopwatch();
    bool captureExcluded, dragged, dragReady;
    Point dragPointer, dragOrigin;
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect rect);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);
    internal Exception Failure { get; private set; }

    internal RegionVideo(Rectangle selection, string path, bool includeWidget = false)
    {
        this.includeWidget = includeWidget;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        region = selection;
        if (region.Width < 4 || region.Height < 4)
            throw new InvalidOperationException("Для записи выберите область побольше.");
        Bounds = StopBounds(region, Screen.FromRectangle(region).Bounds, new Size(118, 32));
        Opacity = 0.99;
        var stop = new Button { Dock = DockStyle.Fill, Text = "■ Стоп · 00:00", BackColor = Color.Firebrick,
            ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        stop.Click += (sender, args) => { if (!dragged) Close(); };
        stop.MouseDown += (sender, args) => StartDrag(args);
        stop.MouseMove += (sender, args) => MoveDrag(args);
        stop.MouseUp += (sender, args) => dragReady = false;
        stop.MouseCaptureChanged += (sender, args) => dragReady = false;
        Controls.Add(stop);
        video = new AviFile(path, region.Size);
        outline = new ScrollScreenshotSession.CaptureOutline(region, Color.HotPink);
        timer.Tick += (sender, args) => {
            string time = "■ Стоп · " + ((int)elapsed.Elapsed.TotalMinutes).ToString("00") +
                ":" + elapsed.Elapsed.Seconds.ToString("00");
            if (stop.Text != time) stop.Text = time;
            Frame();
        };
        Shown += (sender, args) => {
            uint affinity;
            captureExcluded = SetWindowDisplayAffinity(Handle, 0x11) &&
                GetWindowDisplayAffinity(Handle, out affinity) && affinity == 0x11;
            using (new CaptureCoordinates())
            {
                CaptureCoordinates.NativeRect actual;
                if (!GetWindowRect(Handle, out actual))
                {
                    Failure = new InvalidOperationException("Не удалось разместить кнопку «Стоп». Повторите запись.");
                    Close();
                    return;
                }
                Rectangle placed = StopBounds(region, Screen.FromRectangle(region).Bounds, actual.Bounds.Size);
                if (!SetWindowPos(Handle, IntPtr.Zero, placed.X, placed.Y, placed.Width, placed.Height, 0x14) ||
                    !GetWindowRect(Handle, out actual) ||
                    !Screen.FromRectangle(placed).Bounds.Contains(actual.Bounds) ||
                    (!captureExcluded && actual.Bounds.IntersectsWith(region)))
                {
                    Failure = new InvalidOperationException("Не удалось разместить «Стоп» вне записи. Выберите область чуть меньше и повторите.");
                    Close();
                    return;
                }
            }
            outline.Show();
            BringToFront();
            elapsed.Start();
            timer.Start();
        };
        FormClosed += (sender, args) => { timer.Stop(); outline.Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    void StartDrag(MouseEventArgs mouse)
    {
        if (mouse.Button != MouseButtons.Left) return;
        dragged = false;
        using (new CaptureCoordinates())
        {
            CaptureCoordinates.NativeRect actual;
            bool located = GetWindowRect(Handle, out actual);
            dragReady = located && GetCursorPos(out dragPointer);
            if (dragReady)
                dragOrigin = actual.Bounds.Location;
        }
    }

    void MoveDrag(MouseEventArgs mouse)
    {
        if (!dragReady || mouse.Button != MouseButtons.Left) return;
        using (new CaptureCoordinates())
        {
            Point pointer;
            CaptureCoordinates.NativeRect actual;
            if (!GetCursorPos(out pointer) || !GetWindowRect(Handle, out actual)) return;
            int dx = pointer.X - dragPointer.X, dy = pointer.Y - dragPointer.Y;
            if (!dragged && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
            dragged = true;
            var screen = Screen.FromPoint(pointer).Bounds;
            Size size = actual.Bounds.Size;
            int x = Math.Max(screen.Left, Math.Min(dragOrigin.X + dx, screen.Right - size.Width));
            int y = Math.Max(screen.Top, Math.Min(dragOrigin.Y + dy, screen.Bottom - size.Height));
            if (captureExcluded || !new Rectangle(x, y, size.Width, size.Height).IntersectsWith(region))
                SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, 0x15);
        }
    }

    internal static Rectangle StopBounds(Rectangle selection, Rectangle screen, Size size)
    {
        const int gap = 4;
        int x = Math.Max(screen.Left, Math.Min(selection.Right - size.Width, screen.Right - size.Width));
        int y = Math.Max(screen.Top, Math.Min(selection.Top, screen.Bottom - size.Height));
        var candidates = new[] {
            new Rectangle(selection.Right + gap, y, size.Width, size.Height),
            new Rectangle(x, selection.Top - size.Height - gap, size.Width, size.Height),
            new Rectangle(selection.Left - size.Width - gap, y, size.Width, size.Height),
            new Rectangle(x, selection.Bottom + gap, size.Width, size.Height)
        };
        foreach (var candidate in candidates)
            if (screen.Contains(candidate)) return candidate;

        Rectangle inside = Rectangle.Intersect(selection, screen);
        size = new Size(Math.Min(size.Width, inside.Width), Math.Min(size.Height, inside.Height));
        int insetX = Math.Min(gap, inside.Width - size.Width);
        int insetY = Math.Min(gap, inside.Height - size.Height);
        return new Rectangle(inside.Right - size.Width - insetX, inside.Top + insetY, size.Width, size.Height);
    }

    internal void RequestStop()
    {
        try { BeginInvoke((Action)Close); }
        catch (InvalidOperationException) { } // The Stop button may already have closed the recorder.
    }

    void Frame()
    {
        try
        {
            using (var frame = ScreenSelection.Snapshot(region, includeWidget))
                video.Add(frame);
            if (video.BytesWritten >= 1500000000) Close();
        }
        catch (Exception error) { Failure = error; Close(); }
    }

    internal int Finish() { return video.Finish(); }

    internal static string RequireEncoder()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
        if (!File.Exists(path))
            throw new FileNotFoundException("Для записи MP4 нужен ffmpeg.exe. Распакуйте оба EXE из архива программы в одну папку и повторите.");
        return path;
    }

    internal static string[] SplitAtSize(string source, int frameCount, int maximumMb)
    {
        long limit = maximumMb * 1000000L;
        long bytes = new FileInfo(source).Length;
        if (maximumMb <= 0 || bytes <= limit) return new[] { source };
        int seconds = Math.Max(2, (int)Math.Min(int.MaxValue,
            (frameCount / (double)FramesPerSecond) * limit * 0.8 / bytes));
        string folder = Path.GetDirectoryName(source);
        string stem = Path.GetFileNameWithoutExtension(source);
        string staging = Path.Combine(folder, ".part-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var moved = new List<string>();
        try
        {
            for (;;)
            {
                string pattern = Path.Combine(staging, "%03d.mp4");
                RunEncoder("-nostdin -hide_banner -loglevel error -n -i \"" + source +
                    "\" -map 0 -c copy -f segment -segment_time " + seconds +
                    " -segment_start_number 1 -reset_timestamps 1 \"" + pattern + "\"");
                var parts = Directory.GetFiles(staging, "*.mp4").OrderBy(part => part, StringComparer.Ordinal).ToArray();
                if (parts.Length > 1 && parts.All(part => new FileInfo(part).Length <= limit))
                {
                    foreach (string part in parts)
                    {
                        string target = Path.Combine(folder, stem + " - " + Path.GetFileName(part));
                        File.Move(part, target);
                        moved.Add(target);
                    }
                    File.Delete(source);
                    return moved.ToArray();
                }
                foreach (string part in parts) File.Delete(part);
                if (seconds <= 2)
                    throw new IOException("Не удалось уместить части в выбранный лимит.");
                seconds = Math.Max(2, seconds / 2);
            }
        }
        catch
        {
            foreach (string part in moved) File.Delete(part);
            throw;
        }
        finally
        {
            try
            {
                foreach (string part in Directory.GetFiles(staging, "*.mp4")) File.Delete(part);
                Directory.Delete(staging);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static void EncodeMp4(string source, string destination, string[] audio, int microphoneGain)
    {
        string inputs = string.Concat(audio.Select(path => " -i \"" + path + "\""));
        string sound = " -an";
        if (audio.Length > 0)
        {
            string filter = string.Join(";", audio.Select((path, i) => "[" + (i + 1) +
                ":a]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo" +
                (path.EndsWith(".mic.wav", StringComparison.OrdinalIgnoreCase) ? ",volume=" + microphoneGain + "dB" : "") +
                ",apad[a" + i + "]"));
            if (audio.Length > 1)
                filter += ";[a0][a1]amix=inputs=2:duration=longest:normalize=0[mix]";
            filter += (audio.Length > 1 ? ";[mix]" : ";[a0]") + "alimiter=limit=0.93:level=0:latency=1[aout]";
            sound = " -filter_complex \"" + filter + "\" -map 0:v:0 -map \"[aout]\" -c:a aac -b:a 160k -shortest";
        }
        RunEncoder(
            "-nostdin -hide_banner -loglevel error -n -i \"" + source + "\" " +
            inputs + " " +
            "-c:v libx264 -preset medium -b:v 2M -maxrate 2M -bufsize 4M -g 20 " +
            "-vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -movflags +faststart" + sound + " \"" +
            destination + "\"");
    }

    static void RunEncoder(string arguments)
    {
        var start = new ProcessStartInfo(RequireEncoder(), arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        };
        using (var process = Process.Start(start))
        {
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Не удалось сохранить MP4. " + error.Trim());
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            if (outline != null) outline.Dispose();
            if (video != null) video.Dispose();
        }
        base.Dispose(disposing);
    }

    internal sealed class AviFile : IDisposable
    {
        readonly BinaryWriter output;
        readonly List<KeyValuePair<int, int>> frames = new List<KeyValuePair<int, int>>();
        readonly long riffSize, mainCount, streamCount, movieSize;
        bool finished;
        internal long BytesWritten { get { return output.BaseStream.Position; } }

        internal AviFile(string path, Size size)
        {
            output = new BinaryWriter(new FileStream(path, FileMode.CreateNew));
            riffSize = Begin("RIFF");
            Tag("AVI ");
            long header = Begin("LIST");
            Tag("hdrl");
            long main = Begin("avih");
            Numbers(1000000 / FramesPerSecond, 0, 0, 16);
            mainCount = BytesWritten;
            Numbers(0, 0, 1, 0, size.Width, size.Height, 0, 0, 0, 0);
            End(main);
            long stream = Begin("LIST");
            Tag("strl");
            long streamHeader = Begin("strh");
            Tag("vids");
            Tag("MJPG");
            Numbers(0, 0, 0, 1, FramesPerSecond, 0);
            streamCount = BytesWritten;
            Numbers(0, 0, -1, 0);
            output.Write((short)0);
            output.Write((short)0);
            output.Write((short)size.Width);
            output.Write((short)size.Height);
            End(streamHeader);
            long format = Begin("strf");
            Numbers(40, size.Width, size.Height);
            output.Write((short)1);
            output.Write((short)24);
            Tag("MJPG");
            Numbers(0, 0, 0, 0, 0);
            End(format);
            End(stream);
            End(header);
            movieSize = Begin("LIST");
            Tag("movi");
        }

        internal void Add(Bitmap frame)
        {
            using (var buffer = new MemoryStream())
            {
                frame.Save(buffer, ImageFormat.Jpeg);
                int offset = checked((int)(BytesWritten - movieSize - 4));
                long frameSize = Begin("00dc");
                output.Write(buffer.GetBuffer(), 0, (int)buffer.Length);
                End(frameSize);
                if ((buffer.Length & 1) != 0) output.Write((byte)0);
                frames.Add(new KeyValuePair<int, int>(offset, (int)buffer.Length));
            }
        }

        internal int Finish()
        {
            if (finished) return frames.Count;
            End(movieSize);
            long index = Begin("idx1");
            foreach (var frame in frames)
            {
                Tag("00dc");
                Numbers(16, frame.Key, frame.Value);
            }
            End(index);
            Patch(mainCount, frames.Count);
            Patch(streamCount, frames.Count);
            End(riffSize);
            output.Flush();
            finished = true;
            return frames.Count;
        }

        void Tag(string tag) { output.Write(System.Text.Encoding.ASCII.GetBytes(tag)); }
        void Numbers(params int[] values) { foreach (int value in values) output.Write(value); }
        long Begin(string name) { Tag(name); long position = BytesWritten; output.Write(0); return position; }
        void End(long position) { Patch(position, checked((int)(BytesWritten - position - 4))); }
        void Patch(long position, int value)
        {
            long end = BytesWritten;
            output.BaseStream.Position = position;
            output.Write(value);
            output.BaseStream.Position = end;
        }
        public void Dispose() { output.Dispose(); }
    }
}
