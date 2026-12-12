using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

internal sealed class ScreenshotNotice : Form
{
    const int FadeMilliseconds = 400;
    readonly Stopwatch clock = new Stopwatch();
    readonly Timer timer = new Timer { Interval = 25 };

    internal ScreenshotNotice(string folder)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Opacity = 0.96;
        BackColor = Color.FromArgb(68, 68, 68);
        ForeColor = Color.WhiteSmoke;
        Font = WidgetHints.CreateHintFont();
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int width = Math.Min(440, area.Width);
        string message = "Скриншот сохранён: " + folder + "\r\nСкопирован в буфер обмена";
        int height = TextRenderer.MeasureText(message, Font, new Size(Math.Max(1, width - 18), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 16;
        ClientSize = new Size(width, height);
        Location = new Point(area.Left + (area.Width - width) / 2, area.Top + Math.Max(0, (area.Height - height) / 2));
        Controls.Add(new Label {
            Text = message, Dock = DockStyle.Fill, Padding = new Padding(9, 8, 9, 8),
            UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft
        });
        timer.Tick += (s, e) => {
            long elapsed = clock.ElapsedMilliseconds - WidgetHints.VisibleMilliseconds;
            if (elapsed < 0) return;
            if (elapsed >= FadeMilliseconds) Close();
            else Opacity = 0.96 * (1 - (double)elapsed / FadeMilliseconds);
        };
        Shown += (s, e) => { clock.Start(); timer.Start(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x80 | 0x20; // No activate, tool window, click-through
            return parameters;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); Font.Dispose(); }
        base.Dispose(disposing);
    }
}
