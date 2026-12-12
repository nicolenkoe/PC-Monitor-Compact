using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class CapturePrompt
{
    internal static async Task<DialogResult> Ask(IWin32Window owner, string message, string title,
        MessageBoxButtons choices)
    {
        using (var dialog = new Form {
            Text = title, ClientSize = new Size(420, 160), StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            ShowInTaskbar = false, TopMost = true
        })
        {
            dialog.Controls.Add(new TextBox {
                Text = message, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
                Bounds = new Rectangle(12, 12, 396, 102), AccessibleName = "Сообщение"
            });
            bool onlyOk = choices == MessageBoxButtons.OK;
            var accept = new Button { Text = onlyOk ? "Закрыть" : "Да",
                DialogResult = onlyOk ? DialogResult.OK : DialogResult.Yes, Bounds = new Rectangle(152, 123, 80, 27) };
            Buttons(dialog, accept, onlyOk ? null : new Button { Text = "Нет", DialogResult = DialogResult.No,
                Bounds = new Rectangle(240, 123, 80, 27) }, choices == MessageBoxButtons.YesNoCancel ?
                new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(328, 123, 80, 27) } : null);
            return await Show(dialog, owner);
        }
    }

    static void Buttons(Form dialog, Button accept, Button no, Button cancel)
    {
        dialog.Controls.Add(accept);
        if (no != null) dialog.Controls.Add(no);
        if (cancel != null) dialog.Controls.Add(cancel);
        dialog.AcceptButton = accept;
        dialog.CancelButton = cancel ?? no ?? accept;
    }

    internal static Task<DialogResult> Show(Form dialog, IWin32Window owner)
    {
        var completion = new TaskCompletionSource<DialogResult>();
        DialogResult answer = DialogResult.Cancel;
        foreach (Control control in dialog.Controls)
        {
            var button = control as Button;
            if (button == null || button.DialogResult == DialogResult.None) continue;
            button.Click += (s, e) => { answer = button.DialogResult; dialog.Close(); };
        }
        dialog.FormClosed += (s, e) => completion.TrySetResult(answer);
        var parent = owner as Form;
        if (parent == null || parent.IsDisposed) dialog.Show();
        else dialog.Show(parent);
        return completion.Task;
    }
}

internal sealed class TranslatorButton : Button
{
    readonly int symbol;
    bool captureActive;
    internal Action BeforeMouseActivation { get; set; }

    internal TranslatorButton(int symbol) { this.symbol = symbol; }

    internal void SetCaptureActive(bool active)
    {
        if (captureActive == active) return;
        captureActive = active;
        Invalidate();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0021) // WM_MOUSEACTIVATE
        {
            if (BeforeMouseActivation != null) BeforeMouseActivation();
            message.Result = new IntPtr(3); // MA_NOACTIVATE
            return;
        }
        base.WndProc(ref message);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(captureActive ? Color.FromArgb(112, 30, 72) :
            ClientRectangle.Contains(PointToClient(Cursor.Position)) ? Color.FromArgb(53, 59, 71) : Parent.BackColor);
        using (var divider = new Pen(Color.FromArgb(64, 71, 83)))
            g.DrawLine(divider, 0, 0, Width, 0);
        float designWidth = symbol < 3 ? 21f : 31f;
        float scale = Math.Min(Width / (symbol < 3 ? 21f : 23f), Height / 22f);
        if (symbol == 0) scale *= 0.8f;
        g.TranslateTransform((Width - designWidth * scale) / 2, (Height - 22 * scale) / 2);
        g.ScaleTransform(scale, scale);
        if (symbol == 0)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(ForeColor, 1.45f) {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            })
            {
                g.DrawLine(pen, 1.8f, 5.2f, 12.2f, 5.2f);
                g.DrawLine(pen, 6.2f, 2.7f, 7.1f, 5.2f);
                g.DrawBezier(pen, 10.1f, 5.2f, 8.9f, 9.2f, 5.6f, 12.7f, 2.2f, 14.2f);
                g.DrawBezier(pen, 4.2f, 7.1f, 5.4f, 10.1f, 7.9f, 12.1f, 10.3f, 13.1f);
                g.DrawLines(pen, new[] { new PointF(10.1f, 19.3f), new PointF(14.7f, 9.4f),
                    new PointF(19.3f, 19.3f) });
                g.DrawLine(pen, 11.6f, 16.3f, 17.8f, 16.3f);
            }
        }
        else if (symbol == 1)
        {
            g.DrawRectangle(Pens.White, 4, 5, 12, 12);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.White, 1.15f))
            {
                g.DrawLines(pen, new[] { new PointF(7.5f, 14), new PointF(10, 8), new PointF(12.5f, 14) });
                g.DrawLine(pen, 8.5f, 12, 11.5f, 12);
            }
        }
        else if (symbol == 2)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPolygon(Brushes.White, new[] {
                new Point(4, 9), new Point(7, 9), new Point(10, 6),
                new Point(10, 16), new Point(7, 13), new Point(4, 13)
            });
            g.DrawArc(Pens.White, 7, 7, 8, 8, -55, 110);
            g.DrawArc(Pens.White, 7, 5, 12, 12, -55, 110);
        }
        else if (symbol == 3)
        {
            using (var pen = new Pen(captureActive ? Color.HotPink : Color.White))
            {
                g.DrawRectangle(pen, 7, 7, 16, 10);
                g.DrawLine(pen, 11, 5, 16, 5);
                g.DrawEllipse(pen, 12, 9, 6, 6);
            }
        }
        else if (symbol == 4)
        {
            g.DrawRectangle(Pens.White, 9, 6, 12, 12);
            g.FillRectangle(Brushes.White, 12, 4, 6, 4);
            g.DrawLine(Pens.White, 12, 11, 18, 11);
            g.DrawLine(Pens.White, 12, 14, 18, 14);
        }
        else if (symbol == 6)
        {
            using (var pen = new Pen(captureActive ? Color.HotPink : Color.White))
            {
                g.DrawRectangle(pen, 7, 7, 12, 9);
                g.DrawPolygon(pen, new[] { new Point(19, 10), new Point(24, 7),
                    new Point(24, 16), new Point(19, 13) });
            }
        }
        else
        {
            using (var pen = new Pen(captureActive ? Color.HotPink : Color.White))
            {
                g.DrawRectangle(pen, 8, 4, 12, 14);
                g.DrawLine(pen, 8, 11, 20, 11);
                g.DrawLine(pen, 23, 5, 23, 16);
                g.DrawLines(pen, new[] { new Point(21, 14), new Point(23, 17), new Point(25, 14) });
            }
        }
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
}

internal sealed class ScreenSelection : Form
{
    readonly Bitmap screen;
    readonly Font hintFont = WidgetHints.CreateHintFont();
    readonly Rectangle hintArea;
    Rectangle selection;
    Point start;
    internal bool ScrollWhileDragging { get; set; }
    internal string SelectionHint { get; set; }
    internal int FirstWheel { get; private set; }
    internal Point WheelPoint { get; private set; }

    internal ScreenSelection(Rectangle bounds) : this(bounds, false) { }
    internal ScreenSelection(Rectangle bounds, bool includeLayered) : this(bounds, Snapshot(bounds, includeLayered)) { }

    internal ScreenSelection(Rectangle bounds, Bitmap image)
    {
        Text = "Выделите необходимую область";
        screen = image;
        Rectangle display = Rectangle.Intersect(bounds, CaptureCoordinates.CurrentMonitor());
        hintArea = display.IsEmpty ? new Rectangle(Point.Empty, bounds.Size) :
            new Rectangle(display.X - bounds.X, display.Y - bounds.Y, display.Width, display.Height);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("gdi32.dll", SetLastError = true)]
    static extern bool BitBlt(IntPtr target, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, uint operation);

    internal static Bitmap Snapshot(Rectangle bounds, bool includeLayered = false)
    {
        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        try
        {
            using (var graphics = Graphics.FromImage(bitmap))
            {
                if (!includeLayered)
                    graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                else
                {
                    IntPtr desktop = GetDC(IntPtr.Zero);
                    if (desktop == IntPtr.Zero)
                        throw new InvalidOperationException("Экран недоступен. Вернитесь на рабочий стол и повторите захват.");
                    try
                    {
                        IntPtr target = graphics.GetHdc();
                        try
                        {
                            if (!BitBlt(target, 0, 0, bounds.Width, bounds.Height, desktop, bounds.X, bounds.Y, 0x40CC0020))
                                throw new InvalidOperationException("Не удалось захватить экран. Повторите захват из видимого окна.");
                        }
                        finally { graphics.ReleaseHdc(target); }
                    }
                    finally { ReleaseDC(IntPtr.Zero, desktop); }
                }
            }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    internal Bitmap CopySelection() { return screen.Clone(selection, PixelFormat.Format24bppRgb); }
    internal Rectangle SelectedScreenBounds
    {
        get { return new Rectangle(Left + selection.X, Top + selection.Y, selection.Width, selection.Height); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.PageUnit = GraphicsUnit.Pixel;
        var imageBounds = new Rectangle(Point.Empty, screen.Size);
        e.Graphics.DrawImage(screen, imageBounds, imageBounds, GraphicsUnit.Pixel);
        using (var shade = new SolidBrush(Color.FromArgb(110, Color.Black)))
        using (var outside = new Region(ClientRectangle))
        {
            outside.Exclude(selection);
            e.Graphics.FillRegion(shade, outside);
        }
        if (!selection.IsEmpty) e.Graphics.DrawRectangle(Pens.White, selection);
        if (!Capture && selection.IsEmpty)
        {
            string instruction = SelectionHint ?? "Выделите необходимую область";
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            Size measured = TextRenderer.MeasureText(e.Graphics, instruction, hintFont,
                new Size(Math.Max(1, hintArea.Width - 36), int.MaxValue), flags);
            int width = Math.Min(hintArea.Width, measured.Width + 24);
            var box = new Rectangle(hintArea.Left + (hintArea.Width - width) / 2,
                hintArea.Top + 22, width, measured.Height + 12);
            using (var background = new SolidBrush(Color.FromArgb(220, 48, 48, 50)))
                e.Graphics.FillRectangle(background, box);
            TextRenderer.DrawText(e.Graphics, instruction, hintFont, box, Color.White,
                flags);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        start = e.Location;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!Capture) return;
        selection = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(
            Math.Min(start.X, e.X), Math.Min(start.Y, e.Y),
            Math.Max(start.X, e.X), Math.Max(start.Y, e.Y)));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        OnMouseMove(e);
        Capture = false;
        if (selection.Width >= 4 && selection.Height >= 4)
            DialogResult = DialogResult.OK;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!ScrollWhileDragging || !Capture || e.Delta == 0 || selection.Width < 4 || selection.Height < 4)
        {
            base.OnMouseWheel(e);
            return;
        }
        FirstWheel = e.Delta;
        WheelPoint = PointToScreen(e.Location);
        Capture = false;
        DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
        return base.ProcessCmdKey(ref message, key);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            screen.Dispose();
            hintFont.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class TranslationResult : Form
{
    readonly Func<IDisposable> protectWidget;
    readonly TextBox text = new TextBox {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true, ScrollBars = ScrollBars.Vertical
    };
    readonly Button copy = new Button { Text = "Копировать", Dock = DockStyle.Fill, Enabled = false };
    readonly Button speak = new Button { Text = "Озвучить", Dock = DockStyle.Fill, Enabled = false };

    internal TranslationResult(Action onSpeak, Func<IDisposable> protectWidget)
    {
        this.protectWidget = protectWidget;
        Text = "Перевод на русский";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(520, 265);
        MinimumSize = SizeFromClientSize(new Size(330, 150));
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Font = new Font("Segoe UI", 12);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Margin = Padding.Empty, Padding = new Padding(4) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
            Margin = Padding.Empty, Font = new Font("Segoe UI", 13, GraphicsUnit.Pixel) };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var close = new Button { Text = "Закрыть", Dock = DockStyle.Fill };
        copy.Click += (s, e) => {
            try { Clipboard.SetText(text.Text); }
            catch (ExternalException) { MessageBox.Show(this, "Буфер обмена занят. Попробуйте ещё раз."); }
        };
        speak.Click += (s, e) => onSpeak();
        close.Click += (s, e) => Close();
        toolbar.Controls.Add(copy, 0, 0);
        toolbar.Controls.Add(speak, 1, 0);
        toolbar.Controls.Add(close, 2, 0);
        layout.Controls.Add(text, 0, 0);
        layout.Controls.Add(toolbar, 0, 1);
        Controls.Add(layout);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0010) // WM_CLOSE
        {
            using (protectWidget != null ? protectWidget() : null)
            {
                WidgetUiCoordinates.ReassertUnaware();
                using (new WidgetUiCoordinates())
                    base.WndProc(ref message);
            }
            return;
        }
        base.WndProc(ref message);
    }

    protected override void OnLoad(EventArgs e)
    {
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2),
            area.Top + Math.Max(0, (area.Height - Height) / 2));
        base.OnLoad(e);
    }

    internal void Display(string value, bool translated = false)
    {
        text.Text = value.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        copy.Enabled = speak.Enabled = translated;
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref message, key);
    }

}
