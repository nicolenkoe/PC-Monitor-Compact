using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

internal sealed class WidgetHints : IDisposable
{
    internal const int VisibleMilliseconds = 2000;
    const int Delay = 320, Fade = 330;
    internal static Font CreateHintFont()
    {
        Font system = SystemFonts.MessageBoxFont;
        return new Font(system.FontFamily, Math.Max(12f, system.SizeInPoints), system.Style);
    }
    readonly Stopwatch clock = new Stopwatch();
    readonly Timer timer = new Timer { Interval = 25 };
    readonly Timer metricTimer = new Timer { Interval = 1000 };
    readonly List<Action> metricSamples = new List<Action>();
    readonly Form monitor;
    HintPopup popup;
    string pending;
    Func<string> liveText;
    Func<double[]> liveGraph;
    string shownText;
    double[] shownGraph;
    double graphMaximum;
    Point anchor;
    bool fading;
    bool disposed;

    internal WidgetHints(Form monitor)
    {
        this.monitor = monitor;
        timer.Tick += (s, e) => Tick();
        metricTimer.Tick += (s, e) => {
            if (!monitor.Visible) return;
            foreach (Action sample in metricSamples) sample();
        };
        monitor.VisibleChanged += (s, e) => { if (!monitor.Visible) Hide(); };
        monitor.FormClosed += (s, e) => Dispose();
    }

    internal void Add(Control control, string text)
    {
        Add(control, () => text);
    }

    internal void Add(Control control, Func<string> text)
    {
        Attach(control, text, false, null, 0);
    }

    internal void AddLive(Control control, Func<string> text, Func<double[]> graph = null, double maximum = 0)
    {
        Attach(control, text, true, graph, maximum);
    }

    internal static double[] AppendSample(double[] history, double value)
    {
        var result = new double[Math.Min(25, history.Length + 1)];
        Array.Copy(history, history.Length - result.Length + 1, result, 0, result.Length - 1);
        result[result.Length - 1] = value;
        return result;
    }

    internal void AddMetricHistory(Label caption, Label value, string title)
    {
        var history = new double[0];
        metricSamples.Add(() => {
            double percent;
            // Metric values are updated even when the caption paints the complete row.
            if (double.TryParse(value.Text.Trim().TrimEnd('%').Trim(), out percent) &&
                percent >= 0 && percent <= 100)
                history = AppendSample(history, percent);
        });
        Func<string> text = () => title + "\r\n" + (history.Length == 0 ? "Ожидание данных" : "Сейчас " + value.Text);
        AddLive(caption, text, () => history, 100);
        AddLive(value, text, () => history, 100);
        metricTimer.Start();
    }

    void Attach(Control control, Func<string> text, bool live, Func<double[]> graph, double maximum)
    {
        control.MouseEnter += (s, e) => {
            Hide();
            pending = text();
            if (live) { liveText = text; liveGraph = graph; graphMaximum = maximum; }
            clock.Restart();
            timer.Start();
        };
        control.MouseLeave += (s, e) => {
            if (live || popup == null || !popup.Visible) Hide();
            else if (!fading) { fading = true; clock.Restart(); }
        };
        control.MouseDown += (s, e) => Hide();
    }

    void Tick()
    {
        if (liveText != null && pending == null)
        {
            if (!monitor.Visible || (monitor.ContextMenuStrip != null && monitor.ContextMenuStrip.Visible))
                Hide();
            else
                UpdateLive();
            return;
        }
        if (fading)
        {
            if (clock.ElapsedMilliseconds >= Fade) Hide();
            else popup.Opacity = .96 * (1 - (double)clock.ElapsedMilliseconds / Fade);
            return;
        }
        if (pending != null && clock.ElapsedMilliseconds >= Delay)
        {
            if (!monitor.Visible || (monitor.ContextMenuStrip != null && monitor.ContextMenuStrip.Visible))
            {
                Hide();
                return;
            }
            if (popup == null) popup = new HintPopup();
            anchor = Cursor.Position;
            if (liveText == null) popup.ShowText(pending, anchor);
            else
            {
                UpdateLive();
                timer.Interval = 200;
            }
            pending = null;
            clock.Restart();
        }
        else if (pending == null && clock.ElapsedMilliseconds >= VisibleMilliseconds)
        {
            fading = true;
            clock.Restart();
        }
    }

    void UpdateLive()
    {
        string text = liveText();
        double[] graph = liveGraph == null ? null : liveGraph();
        if (text == shownText && graph == shownGraph) return;
        shownText = text;
        shownGraph = graph;
        popup.ShowText(text, anchor, graph, graphMaximum);
    }

    void Hide()
    {
        if (disposed) return;
        timer.Stop();
        timer.Interval = 25;
        pending = null;
        liveText = null;
        liveGraph = null;
        shownText = null;
        shownGraph = null;
        fading = false;
        if (popup != null) popup.Hide();
    }

    internal void Dismiss() { Hide(); }

    internal void ShowMessage(string text)
    {
        if (disposed) return;
        Hide();
        using (new WidgetUiCoordinates())
        {
            if (popup == null) popup = new HintPopup();
            popup.ShowText(text, Cursor.Position);
        }
        clock.Restart();
        timer.Start();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Dispose();
        metricTimer.Dispose();
        if (popup != null) popup.Dispose();
        popup = null;
    }

    sealed class HintPopup : Form
    {
        readonly Font hintFont = CreateHintFont();
        double[] graph;
        double graphMaximum;
        readonly Label label = new Label { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 4),
            UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };

        internal HintPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(65, 65, 69);
            ForeColor = Color.WhiteSmoke;
            Font = hintFont;
            Controls.Add(label);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x80 | 0x20;
                return parameters;
            }
        }

        internal void ShowText(string value, Point cursor, double[] samples = null, double maximum = 0)
        {
            graph = samples;
            graphMaximum = maximum;
            label.Text = value;
            Rectangle area = Screen.FromPoint(cursor).WorkingArea;
            var measured = TextRenderer.MeasureText(value, Font, new Size(Math.Max(1, Math.Min(area.Width - 16, 380)), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int height = measured.Height + 9;
            label.Dock = samples == null ? DockStyle.Fill : DockStyle.Top;
            label.Height = height;
            ClientSize = new Size(Math.Min(area.Width, Math.Max(samples == null ? 0 : 240, measured.Width + 16)),
                height + (samples == null ? 0 : 70));
            Location = new Point(Math.Max(area.Left, Math.Min(cursor.X + 12, area.Right - Width)),
                cursor.Y + 20 + Height <= area.Bottom ? cursor.Y + 20 : Math.Max(area.Top, cursor.Y - Height - 8));
            Opacity = .96;
            Show();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (graph == null) return;
            var area = new Rectangle(9, label.Bottom + 3, Math.Max(1, ClientSize.Width - 19), 54);
            using (var grid = new Pen(Color.Gray))
                e.Graphics.DrawRectangle(grid, area);
            if (graph.Length < 2) return;
            double peak = graphMaximum;
            foreach (double value in graph) peak = Math.Max(peak, value);
            peak = Math.Max(.001, peak);
            var points = new PointF[graph.Length];
            for (int i = 0; i < graph.Length; i++)
                points[i] = new PointF(area.Left + (float)i * area.Width / (graph.Length - 1),
                    area.Bottom - (float)(graph[i] / peak * area.Height));
            using (var line = new Pen(Color.LightSkyBlue, 2))
                e.Graphics.DrawLines(line, points);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) hintFont.Dispose();
        }
    }
}
