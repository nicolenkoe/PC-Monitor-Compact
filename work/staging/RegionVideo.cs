using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

internal sealed class RegionVideo : Form
{
    const int FramesPerSecond = 10;
    readonly Timer timer = new Timer { Interval = 1000 / FramesPerSecond };
    readonly Rectangle region;
    readonly AviFile video;
    readonly ScrollScreenshotSession.CaptureOutline outline;
    readonly string encoder;
    internal Exception Failure { get; private set; }

    internal RegionVideo(Rectangle selection, string path)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        region = selection;
        if (region.Width < 4 || region.Height < 4)
            throw new InvalidOperationException("Для записи выберите область побольше.");
        ClientSize = new Size(92, 32);
        Rectangle work = Screen.FromRectangle(selection).WorkingArea;
        var right = new Rectangle(selection.Right + 4, selection.Top, Width, Height);
        var above = new Rectangle(selection.Right - Width, selection.Top - Height - 4, Width, Height);
        Location = work.Contains(right) ? right.Location : work.Contains(above) ? above.Location :
            ScrollScreenshotSession.PlaceControls(selection, Size, work);
        encoder = LocalUpdate.FindEncoder();
        if (!File.Exists(encoder))
            throw new FileNotFoundException("Для записи MP4 нужен ffmpeg.exe рядом с PC Monitor.");
        video = new AviFile(path, region.Size);
        outline = new ScrollScreenshotSession.CaptureOutline(region, Color.HotPink);
        var stop = new Button { Dock = DockStyle.Fill, Text = "■ Стоп", BackColor = Color.Firebrick,
            ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        stop.Click += (sender, args) => Close();
        Controls.Add(stop);
        timer.Tick += (sender, args) => Frame();
        Shown += (sender, args) => { outline.Show(); BringToFront(); timer.Start(); };
        FormClosed += (sender, args) => { timer.Stop(); outline.Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    internal void RequestStop()
    {
        try { BeginInvoke((Action)Close); }
        catch (InvalidOperationException) { } // The Stop button may already have closed the recorder.
    }

    void Frame()
    {
        try
        {
            using (var frame = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb))
            {
                using (var graphics = Graphics.FromImage(frame))
                    graphics.CopyFromScreen(region.Location, Point.Empty, region.Size);
                video.Add(frame);
            }
            if (video.BytesWritten >= 1500000000) Close();
        }
        catch (Exception error) { Failure = error; Close(); }
    }

    internal int Finish() { return video.Finish(); }

    internal static void EncodeMp4(string source, string destination)
    {
        string encoderPath = LocalUpdate.FindEncoder();
        var start = new ProcessStartInfo(encoderPath,
            "-nostdin -hide_banner -loglevel error -n -i \"" + source + "\" " +
            "-c:v libx264 -preset medium -b:v 2M -maxrate 2M -bufsize 4M " +
            "-vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -movflags +faststart -an \"" +
            destination + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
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
