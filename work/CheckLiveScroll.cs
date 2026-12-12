using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class CheckLiveScroll
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint x, uint y, int data, UIntPtr extra);

    [STAThread]
    static int Main(string[] args)
    {
        var host = Assembly.LoadFrom(args[0]);
        Assembly helper;
        using (var stream = host.GetManifestResourceStream("ScreenTranslator.dll"))
        using (var bytes = new MemoryStream())
        {
            stream.CopyTo(bytes);
            helper = Assembly.Load(bytes.ToArray());
        }
        const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
        var sessionType = helper.GetType("ScrollScreenshotSession", true);
        bool upward = args.Length > 1 && args[1] == "--held-up";
        bool held = upward || (args.Length > 1 && args[1] == "--held");
        bool quick = args.Length > 1 && args[1] == "--quick";
        using ((IDisposable)Activator.CreateInstance(helper.GetType("CaptureCoordinates", true), true))
        using (var source = new Form { Text = "Тест прокрутки PC Monitor", ClientSize = new Size(420, 345),
            StartPosition = FormStartPosition.CenterScreen, AutoScaleMode = AutoScaleMode.None })
        using (var page = new Bitmap(420, 900, PixelFormat.Format24bppRgb))
        using (var timer = new Timer { Interval = quick ? 120 : 250 })
        {
            int offset = upward ? 100 : 0, phase = 0, result = 1;
            int finalOffset = upward ? 27 : 73;
            bool pressed = false;
            Point originalCursor = Cursor.Position;
            Form session = null;
            var random = new Random(23);
            using (var graphics = Graphics.FromImage(page))
            {
                graphics.Clear(Color.White);
                for (int y = 10; y < page.Height; y += 14)
                    for (int x = 12; x < page.Width - 16; x += 8)
                        if (random.Next(3) != 0) graphics.FillRectangle(Brushes.DarkSlateGray, x, y, random.Next(3, 8), 3);
            }
            source.Paint += (s, e) => e.Graphics.DrawImageUnscaled(page, 0, -offset);
            source.MouseWheel += (s, e) => {
                if (e.Delta != 0) { offset -= Math.Sign(e.Delta) * 73; source.Refresh(); }
            };
            source.Shown += (s, e) => { source.Activate(); timer.Start(); };
            timer.Tick += (s, e) =>
            {
                try
                {
                    if (phase == 0)
                    {
                        if (GetForegroundWindow() != source.Handle)
                            throw new Exception("Controlled scroll fixture is not the active window.");
                        source.Refresh();
                        DwmFlush();
                        var viewport = source.RectangleToScreen(source.ClientRectangle);
                        var snapshot = helper.GetType("ScreenSelection", true).GetMethod("Snapshot",
                            BindingFlags.Static | BindingFlags.NonPublic);
                        var pointer = new Point(viewport.Left + 70, viewport.Top + 85);
                        Cursor.Position = pointer;
                        using (var frame = (Bitmap)snapshot.Invoke(null, new object[] { viewport }))
                        {
                            if (held) { mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); pressed = true; }
                            session = (Form)Activator.CreateInstance(sessionType, Internal, null, held
                                ? new object[] { viewport, frame, upward ? 120 : -120, pointer }
                                : new object[] { viewport, frame }, null);
                        }
                        session.Show();
                        if (!held) mouse_event(0x0800, 0, 0, -120, UIntPtr.Zero);
                    }
                    else if (held && phase == 2)
                    {
                        if (offset != finalOffset || session.IsDisposed) throw new Exception("The first wheel did not scroll the source while held.");
                        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                        pressed = false;
                    }
                    else if (phase == (held ? 5 : quick ? 1 : 3))
                    {
                        if (offset != finalOffset) throw new Exception("The fixture did not receive the wheel event: " + offset);
                        if (!session.IsDisposed)
                            Console.WriteLine("Capture status: " + session.Controls.OfType<Label>().Single().Text);
                        Console.WriteLine("Wheel timer: " + sessionType.GetField("lastWheel", Internal).GetValue(session));
                        if (!held) session.Controls.OfType<Button>().Single(button => button.Text == "Готово").PerformClick();
                        else if (!session.IsDisposed) throw new Exception("Mouse release did not finish capture.");
                        using (var image = (Bitmap)sessionType.GetProperty("Result", Internal).GetValue(session, null))
                        {
                            if (image == null || image.Size != new Size(420, 418))
                                throw new Exception("Scroll capture did not append exactly 73 rows. Result: " +
                                    (image == null ? "missing" : image.Size.ToString()));
                            for (int y = 0; y < image.Height; y += 13)
                                for (int x = 0; x < image.Width; x += 17)
                                    if (image.GetPixel(x, y).ToArgb() != page.GetPixel(x, y + (upward ? finalOffset : 0)).ToArgb())
                                        throw new Exception("Stitched image differs from the controlled source.");
                        }
                        result = 0;
                        Console.WriteLine("A real wheel event scrolled the Windows fixture and the screenshot appended 73 rows.");
                        source.Close();
                    }
                    phase++;
                }
                catch (Exception error) { Console.Error.WriteLine(error); source.Close(); }
            };
            try { Application.Run(source); }
            finally
            {
                if (pressed) mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                if (session != null) session.Dispose();
                Cursor.Position = originalCursor;
            }
            return result;
        }
    }
}
