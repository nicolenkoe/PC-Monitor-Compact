using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

static class CheckTranslator
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var monitor = Assembly.LoadFrom(args[0]);
            using (var form = (Form)Activator.CreateInstance(monitor.GetType("MonitorWindow", true), true))
            {
                if (form.ClientSize != new Size(65, 98) || form.Controls.OfType<Button>().Count() != 3 ||
                    !form.ContextMenuStrip.Items.Cast<ToolStripItem>().Any(item => item.Text == "Автозагрузка"))
                    throw new Exception("Monitor layout or startup item missing.");
                var handle = form.Handle;
                form.Location = new Point(-10000, -10000);
                form.Show();
                Application.DoEvents();
                using (var preview = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(preview, new Rectangle(0, 0, form.Width, form.Height));
                    preview.Save(System.IO.Path.Combine("work", "monitor-test.png"));
                }
                Console.WriteLine("Monitor initialized: {0}, menu and three buttons present.", handle);
                var helper = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ScreenTranslator");
                var pipeline = helper.GetType("LocalTranslation", true);
                const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
                var time = Stopwatch.StartNew();
                string text;
                using (var image = new Bitmap(1000, 170))
                using (var graphics = Graphics.FromImage(image))
                using (var font = new Font("Segoe UI", 26))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawString("Please close this window to continue.\nThe application is ready to install.", font, Brushes.Black, 20, 20);
                    text = (string)pipeline.GetMethod("Recognize", Flags).Invoke(null, new object[] { image });
                    if (!text.Contains("ready to install")) throw new Exception("Unexpected OCR: " + text);
                    Console.WriteLine("OCR ({0:F2} s): {1}", time.Elapsed.TotalSeconds, text);
                }
                if (args.Length > 1)
                {
                    text = (string)pipeline.GetMethod("Translate", Flags, null,
                        new[] { typeof(string), typeof(string) }, null).Invoke(null, new object[] { text, args[1] });
                    if (!text.Any(c => c >= 'а' && c <= 'я')) throw new Exception("Unexpected translation: " + text);
                    Console.WriteLine("OCR and translation ({0:F2} s): {1}", time.Elapsed.TotalSeconds, text);
                }
                var speech = pipeline.GetMethod("Synthesize", Flags, null,
                    new[] { typeof(string), typeof(string) }, null);
                var wave = (byte[])speech.Invoke(null, new object[] {
                    "Установка готова.", args.Length > 1 ? args[1] : System.IO.Path.GetFullPath("work") });
                if (wave.Length < 1000 || wave[0] != 'R' || wave[1] != 'I') throw new Exception("Unexpected synthesized audio");
                Console.WriteLine("Russian voice synthesized a WAV file ({0} bytes).", wave.Length);
                form.Close();
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
