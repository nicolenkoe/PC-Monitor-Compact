using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

static class PreviewNetwork
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            var executable = Assembly.LoadFrom(args[0]);
            using (var form = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow"), true))
            {
                var readings = form.Controls.OfType<Label>().Where(item => item.GetType().Name == "NetworkValueLabel")
                    .OrderBy(item => item.Left).ToArray();
                if (readings.Length != 2) throw new InvalidOperationException("Network readings missing.");
                var values = readings[0].GetType().GetProperty("Reading", BindingFlags.Instance | BindingFlags.NonPublic);
                form.Location = new Point(-10000, -10000);
                form.Show();
                Application.DoEvents();
                if (readings.Any(reading => !reading.Visible))
                    throw new InvalidOperationException("Both network readings must be visible in the preview.");
                int width = form.ClientSize.Width, height = form.ClientSize.Height;
                const int scale = 3, margin = 28, gap = 24, caption = 44;
                using (var sample = new Bitmap(width, height))
                using (var comparison = new Bitmap(width * scale * 3 + margin * 2 + gap * 2, height * scale + caption + margin * 2))
                using (var graphics = Graphics.FromImage(comparison))
                using (var captionFont = new Font("Segoe UI", 17))
                {
                    graphics.Clear(Color.FromArgb(242, 244, 249));
                    graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    var format = readings[0].GetType().Assembly.GetType("NetworkTraffic")
                        .GetMethod("FormatRate", BindingFlags.Static | BindingFlags.NonPublic);
                    var rates = new[] { 72500.0, 125.0, 12500000.0 };
                    var uploadRates = new[] { 6750000.0, 12500000.0, 72500.0 };
                    var titles = new[] { "Обычный трафик", "Малый трафик", "Высокая скорость" };
                    var metrics = form.Controls.OfType<Label>().Where(label => label.GetType() == typeof(Label))
                        .OrderBy(label => label.Top).ThenBy(label => label.Left).Take(8).ToArray();
                    for (int i = 0; i < metrics.Length / 2; i++)
                    {
                        metrics[i * 2 + 1].Text = new[] { "16%", "71%", "4%", "9%" }[i];
                        metrics[i * 2 + 1].ForeColor = i == 1 ? Color.Gold : Color.LightGreen;
                    }
                    for (int i = 0; i < rates.Length; i++)
                    {
                        values.SetValue(readings[0], format.Invoke(null, new object[] { rates[i] }), null);
                        values.SetValue(readings[1], format.Invoke(null, new object[] { uploadRates[i] }), null);
                        form.DrawToBitmap(sample, new Rectangle(0, 0, width, height));
                        var box = new Rectangle(margin + i * (width * scale + gap), margin + caption, width * scale, height * scale);
                        graphics.DrawImage(sample, box);
                        TextRenderer.DrawText(graphics, titles[i], captionFont,
                            new Rectangle(box.Left, margin, box.Width, caption), Color.FromArgb(28, 37, 51),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                    comparison.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
