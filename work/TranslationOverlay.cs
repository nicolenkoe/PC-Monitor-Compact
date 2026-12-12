using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class TranslationOverlay : Form
{
    sealed class Line
    {
        internal Rectangle Bounds;
        internal string Text;
        internal Color Background;
    }

    readonly Line[] lines;
    readonly Rectangle close;

    TranslationOverlay(Rectangle selection, Line[] lines)
    {
        this.lines = lines;
        Text = "Перевод на экране";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Bounds = selection;
        close = new Rectangle(Math.Max(0, selection.Width - 23), 0,
            Math.Min(23, selection.Width), Math.Min(23, selection.Height));
        var region = new Region(close);
        foreach (var line in lines) region.Union(line.Bounds);
        Region = region;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        MouseUp += (s, e) => { if (e.Button == MouseButtons.Right || close.Contains(e.Location)) Close(); };
    }

    internal static Task<TranslationOverlay> Start(Rectangle selection, Bitmap image,
        LocalTranslation.OcrLine[] recognized, string[] translated)
    {
        var lines = new List<Line>();
        Rectangle tile = new Rectangle(Point.Empty, image.Size);
        for (int i = 0; i < recognized.Length && i < translated.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(translated[i]) ||
                string.Equals(recognized[i].Text.Trim(), translated[i].Trim(), StringComparison.Ordinal)) continue;
            Rectangle bounds = recognized[i].Bounds;
            bounds.Inflate(2, 1);
            bounds.Intersect(tile);
            if (bounds.Width < 2 || bounds.Height < 3) continue;
            var samples = new[] { image.GetPixel(bounds.Left, bounds.Top),
                image.GetPixel(bounds.Right - 1, bounds.Top), image.GetPixel(bounds.Left, bounds.Bottom - 1),
                image.GetPixel(bounds.Right - 1, bounds.Bottom - 1) };
            lines.Add(new Line { Bounds = bounds, Text = translated[i],
                Background = Color.FromArgb((int)samples.Average(color => color.R),
                    (int)samples.Average(color => color.G), (int)samples.Average(color => color.B)) });
        }
        if (lines.Count == 0) return Task.FromResult<TranslationOverlay>(null);
        var ready = new TaskCompletionSource<TranslationOverlay>();
        var thread = new Thread(() => {
            try
            {
                using (new CaptureCoordinates())
                using (var overlay = new TranslationOverlay(selection, lines.ToArray()))
                {
                    overlay.Shown += (s, e) => ready.TrySetResult(overlay);
                    Application.Run(overlay);
                    ready.TrySetResult(null);
                }
            }
            catch (Exception error) { ready.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }

    internal Task CloseFromWidget()
    {
        var closed = new TaskCompletionSource<bool>();
        try
        {
            BeginInvoke((Action)(() =>
            {
                try { Close(); }
                finally { closed.TrySetResult(true); }
            }));
        }
        catch (InvalidOperationException) { closed.TrySetResult(true); }
        return closed.Task;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        foreach (var line in lines)
        {
            using (var fill = new SolidBrush(line.Background)) e.Graphics.FillRectangle(fill, line.Bounds);
            Color ink = line.Background.GetBrightness() < 0.47f ? Color.White : Color.Black;
            for (float size = Math.Max(5, line.Bounds.Height * 0.8f); size >= 5; size--)
            {
                using (var font = new Font("Segoe UI", size, GraphicsUnit.Pixel))
                {
                    if (size > 5 && TextRenderer.MeasureText(e.Graphics, line.Text, font,
                        new Size(int.MaxValue, int.MaxValue), flags).Width > line.Bounds.Width) continue;
                    TextRenderer.DrawText(e.Graphics, line.Text, font, line.Bounds, ink,
                        flags | TextFormatFlags.EndEllipsis);
                    break;
                }
            }
        }
        e.Graphics.FillRectangle(Brushes.DimGray, close);
        TextRenderer.DrawText(e.Graphics, "×", SystemFonts.MessageBoxFont, close, Color.White,
            flags | TextFormatFlags.HorizontalCenter);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Region != null)
        {
            var region = Region;
            Region = null;
            region.Dispose();
        }
        base.Dispose(disposing);
    }
}
