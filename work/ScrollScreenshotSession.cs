using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Automation;

internal sealed class ScrollScreenshotSession : Form
{
    const int WmMouseWheel = 0x020A;
    const int WmLeftButtonUp = 0x0202;
    const int WmKeyDown = 0x0100;
    const int VkEnter = 0x0D, VkEscape = 0x1B;
    Rectangle viewport;
    readonly Rectangle initialViewport;
    readonly ScrollScreenshotStitcher stitcher;
    readonly IntPtr source;
    readonly Timer timer = new Timer { Interval = 110 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Label status;
    readonly Button done;
    readonly Hook mouseCallback, keyCallback;
    readonly bool heldMode;
    IntPtr mouseHook, keyHook;
    CaptureOutline outline;
    long lastWheel = -2000;
    long lastFrame;
    long releasedAt = -1;
    Point? releasedPointer;
    bool pending, limited;

    delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int type, Hook hook, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int capacity);
    static readonly UIntPtr ReplayWheelTag = new UIntPtr(0x50434D57);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint x, uint y, int data, UIntPtr extra);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    internal Bitmap Result { get; private set; }
    internal string Warning { get; private set; }
    internal Exception Failure { get; private set; }

    internal ScrollScreenshotSession(Rectangle viewport, Bitmap initial) : this(viewport, initial, 0, Point.Empty) { }

    readonly bool includeWidget;

    internal ScrollScreenshotSession(Rectangle viewport, Bitmap initial, int firstWheel, Point wheelPoint, bool includeWidget = false)
    {
        this.includeWidget = includeWidget;
        this.viewport = viewport;
        initialViewport = viewport;
        stitcher = new ScrollScreenshotStitcher(initial);
        source = ViewportWindow();
        heldMode = firstWheel != 0;
        mouseCallback = ObserveMouse;
        keyCallback = ObserveKey;
        Text = "Скриншот с прокруткой";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(31, 39, 51);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 13, GraphicsUnit.Pixel);
        ClientSize = new Size(305, 83);
        status = new Label { Text = "Листайте внутри области или нажмите «Готово».",
            Location = new Point(9, 8), Size = new Size(287, 36) };
        done = new Button { Text = "Готово", Bounds = new Rectangle(9, 48, 134, 27), ForeColor = Color.Black };
        var cancel = new Button { Text = "Отмена", Bounds = new Rectangle(154, 48, 142, 27), ForeColor = Color.Black };
        done.Click += (s, e) => Finish();
        cancel.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { status, done, cancel });
        if (heldMode)
        {
            done.Hide();
            cancel.Hide();
            ClientSize = new Size(305, 48);
            status.Text = "Листайте вверх или вниз. Отпустите кнопку мыши для сохранения.";
        }
        Location = PlaceControls(viewport, Size, Screen.FromRectangle(viewport).WorkingArea);
        // The separate outline supplies feedback in held mode. Keep this
        // status form out of screen captures even when its DPI differs.
        if (heldMode) Opacity = 0;
        timer.Tick += (s, e) => {
            long now = clock.ElapsedMilliseconds;
            Point pointer;
            if (heldMode && (GetAsyncKeyState(1) & 0x8000) != 0 && GetCursorPos(out pointer))
                ExtendSelection(pointer);
            if (heldMode && (GetAsyncKeyState(1) & 0x8000) == 0)
            {
                if (releasedPointer.HasValue)
                {
                    ExtendSelection(releasedPointer.Value);
                    releasedPointer = null;
                }
                if (releasedAt < 0) releasedAt = now;
                if (now - releasedAt >= 180) { Finish(); return; }
            }
            long elapsed = now - lastWheel;
            if (elapsed > 900) pending = false;
            if (source != IntPtr.Zero && !limited && (pending ||
                (now - lastFrame >= 300 && GetCursorPos(out pointer) && viewport.Contains(pointer))))
            {
                lastFrame = now;
                AppendFrame(pending);
            }
        };
        Shown += (s, e) => {
            IntPtr module = GetModuleHandle(null);
            mouseHook = SetWindowsHookEx(14, mouseCallback, module, 0);
            keyHook = SetWindowsHookEx(13, keyCallback, module, 0);
            if (heldMode)
            {
                Point point = WheelTargetPoint(wheelPoint);
                IntPtr target = WindowFromPoint(point);
                bool forwarded = false;
                if (source != IntPtr.Zero && GetAncestor(target, 2) == source)
                {
                    if (GetForegroundWindow() != source) SetForegroundWindow(source);
                    Point current;
                    if (GetForegroundWindow() == source && GetCursorPos(out current) &&
                        Rectangle.Inflate(viewport, 2, 2).Contains(current) &&
                        GetAncestor(WindowFromPoint(current), 2) == source)
                    {
                        forwarded = ScrollSource(firstWheel, point);
                    }
                    else
                        forwarded = ForwardWheel(target, firstWheel, point);
                }
                if (forwarded)
                {
                    lastWheel = clock.ElapsedMilliseconds;
                    pending = true;
                }
                else Warning = "Окно не приняло первый шаг прокрутки.";
                outline = new CaptureOutline(viewport);
                outline.Show();
            }
            timer.Start();
        };
    }

    internal static Point PlaceControls(Rectangle area, Size controls, Rectangle work)
    {
        int x = Math.Max(work.Left, Math.Min(area.Left, work.Right - controls.Width));
        int y = Math.Max(work.Top, Math.Min(area.Top, work.Bottom - controls.Height));
        if (area.Bottom + controls.Height + 4 <= work.Bottom) return new Point(x, area.Bottom + 4);
        if (area.Top - controls.Height - 4 >= work.Top) return new Point(x, area.Top - controls.Height - 4);
        if (area.Right + controls.Width + 4 <= work.Right) return new Point(area.Right + 4, y);
        if (area.Left - controls.Width - 4 >= work.Left) return new Point(area.Left - controls.Width - 4, y);
        return new Point(x, work.Bottom - controls.Height);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    IntPtr ViewportWindow()
    {
        IntPtr window = GetAncestor(WindowFromPoint(new Point(initialViewport.Left + initialViewport.Width / 2,
            initialViewport.Top + initialViewport.Height / 2)), 2);
        return window == GetDesktopWindow() || window == GetShellWindow() ? IntPtr.Zero : window;
    }

    IntPtr ObserveMouse(int code, IntPtr message, IntPtr data)
    {
        if (heldMode && code >= 0 && message.ToInt32() == WmLeftButtonUp)
            releasedPointer = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
        if (code >= 0 && message.ToInt32() == WmMouseWheel && !limited)
        {
            var pointer = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4));
            if (Rectangle.Inflate(viewport, 2, 2).Contains(pointer))
            {
                lastWheel = clock.ElapsedMilliseconds;
                pending = true;
                if (heldMode && unchecked((uint)Marshal.ReadIntPtr(data, IntPtr.Size == 8 ? 24 : 20).ToInt64()) != ReplayWheelTag.ToUInt32() &&
                    source != IntPtr.Zero && GetForegroundWindow() == source)
                {
                    Point point = WheelTargetPoint(pointer);
                    IntPtr target = WindowFromPoint(point);
                    if (point != pointer && GetAncestor(target, 2) == source)
                    {
                        int delta = Marshal.ReadInt32(data, 8) >> 16;
                        BeginInvoke((Action)(() => {
                            if (!IsDisposed && GetForegroundWindow() == source)
                                ScrollSource(delta, point);
                        }));
                        return new IntPtr(1);
                    }
                }
            }
        }
        return CallNextHookEx(mouseHook, code, message, data);
    }

    Point WheelTargetPoint(Point point)
    {
        int x = Math.Max(1, viewport.Width / 6);
        int y = Math.Max(1, viewport.Height / 6);
        if (Rectangle.Inflate(viewport, -x, -y).Contains(point)) return point;
        return new Point(viewport.Left + viewport.Width / 2, viewport.Top + viewport.Height / 2);
    }

    static bool ReplayWheel(int delta, Point target)
    {
        Point original;
        if (!GetCursorPos(out original) || !SetCursorPos(target.X, target.Y)) return false;
        try { mouse_event(0x0800, 0, 0, delta, ReplayWheelTag); }
        finally
        {
            Point current;
            if (GetCursorPos(out current) && current == target) SetCursorPos(original.X, original.Y);
        }
        return true;
    }

    bool ScrollSource(int delta, Point point)
    {
        var className = new System.Text.StringBuilder(80);
        GetClassName(source, className, className.Capacity);
        if (className.ToString() == "CabinetWClass" && ScrollExplorer(delta))
            return true;
        return ReplayWheel(delta, point);
    }

    bool ScrollExplorer(int delta)
    {
        try
        {
            var center = new System.Windows.Point(viewport.Left + viewport.Width / 2,
                viewport.Top + viewport.Height / 2);
            AutomationElement element = AutomationElement.FromPoint(center);
            AutomationElement root = AutomationElement.FromHandle(source);
            while (element != null && !element.Equals(root))
            {
                object pattern;
                if (element.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern))
                {
                    var scroll = (ScrollPattern)pattern;
                    if (scroll.Current.VerticallyScrollable)
                    {
                        var amount = delta < 0 ? ScrollAmount.SmallIncrement : ScrollAmount.SmallDecrement;
                        scroll.Scroll(ScrollAmount.NoAmount, amount);
                        return true;
                    }
                }
                element = TreeWalker.RawViewWalker.GetParent(element);
            }
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        catch (ExternalException) { }
        return false;
    }

    static bool ForwardWheel(IntPtr target, int delta, Point point)
    {
        return PostMessage(target, WmMouseWheel, new IntPtr(delta << 16),
            new IntPtr((point.Y & 0xffff) << 16 | (point.X & 0xffff)));
    }

    void ExtendSelection(Point pointer)
    {
        NativeRect window;
        if (limited || pointer.Y <= viewport.Bottom || pointer.X < viewport.Left - 2 ||
            pointer.X > viewport.Right + 2 || !GetWindowRect(source, out window))
            return;
        int bottom = Math.Min(pointer.Y, Math.Min(window.Bottom, Screen.FromRectangle(initialViewport).Bounds.Bottom));
        if (bottom <= viewport.Bottom) return;
        viewport.Height = bottom - viewport.Top;
        outline.SetViewport(viewport);
        if (viewport.IntersectsWith(Bounds)) Opacity = 0;
        DwmFlush();
        pending = true;
        lastWheel = clock.ElapsedMilliseconds;
    }

    IntPtr ObserveKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message.ToInt32() == WmKeyDown)
        {
            int key = Marshal.ReadInt32(data);
            IntPtr foreground = GetForegroundWindow();
            if ((key == VkEscape || (!heldMode && key == VkEnter)) && (foreground == source || foreground == Handle) &&
                (GetAsyncKeyState(0x10) & 0x8000) == 0 && (GetAsyncKeyState(0x11) & 0x8000) == 0 &&
                (GetAsyncKeyState(0x12) & 0x8000) == 0)
            {
                BeginInvoke((Action)(key == VkEnter ? (Action)Finish : Close));
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(keyHook, code, message, data);
    }

    void AppendFrame(bool reportMismatch)
    {
        bool overlaps = !heldMode && viewport.IntersectsWith(Bounds);
        try
        {
            if (overlaps) { Opacity = 0; DwmFlush(); }
            if (ViewportWindow() != source)
            {
                if (reportMismatch) Partial("Область перекрыта другим окном. Вернитесь к странице.");
                return;
            }
            using (var frame = ScreenSelection.Snapshot(viewport, includeWidget))
            {
                switch (stitcher.Add(frame))
                {
                    case ScrollFrameResult.Appended:
                        Warning = null;
                        status.Text = heldMode ? "Кадр добавлен. Листайте дальше или отпустите кнопку." :
                            "Фрагмент добавлен. Продолжайте листать или нажмите «Готово».";
                        done.Text = "Готово";
                        break;
                    case ScrollFrameResult.Duplicate:
                        if (done.Text != "Готово")
                        {
                            Warning = null;
                            status.Text = "Вы вернулись к последнему кадру. Листайте небольшими шагами.";
                            done.Text = "Готово";
                        }
                        break;
                    case ScrollFrameResult.NoOverlap:
                        if (reportMismatch) Partial("Кадры не совпали. Прокрутите немного назад и попробуйте снова.");
                        break;
                    case ScrollFrameResult.Limit:
                        limited = true;
                        Partial("Достигнут предел размера. Можно сохранить собранную часть.");
                        break;
                }
            }
        }
        catch (Exception error)
        {
            if (!IsImageError(error)) throw;
            Partial("Экран недоступен. Можно сохранить собранную часть.");
        }
        finally { if (overlaps && !IsDisposed) Opacity = 1; }
    }

    void Partial(string message)
    {
        Warning = message;
        status.Text = message;
        done.Text = "Сохранить часть";
    }

    void Finish()
    {
        if (IsDisposed || Result != null) return;
        bool confirmedPartial = done.Text != "Готово";
        if (source != IntPtr.Zero && !limited) AppendFrame(true);
        if (heldMode && !stitcher.HasExtended && Warning == null)
            Warning = "Прокрутка не добавила новых строк. Сохранён исходный кадр.";
        if (!heldMode && !confirmedPartial && done.Text != "Готово") return;
        try { Result = stitcher.Finish(); }
        catch (Exception error)
        {
            if (!IsImageError(error)) throw;
            if (heldMode) { Failure = error; Close(); return; }
            status.Text = "Не удалось создать изображение. Закройте окно и выберите меньшую область.";
            limited = true;
            done.Enabled = false;
            return;
        }
        Close();
    }

    static bool IsImageError(Exception error)
    {
        return error is ExternalException || error is OutOfMemoryException || error is ArgumentException;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
            if (keyHook != IntPtr.Zero) { UnhookWindowsHookEx(keyHook); keyHook = IntPtr.Zero; }
            timer.Dispose();
            if (outline != null) outline.Dispose();
            stitcher.Dispose();
        }
        base.Dispose(disposing);
    }

    internal sealed class CaptureOutline : Form
    {
        internal CaptureOutline(Rectangle viewport, Color? color = null)
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = color ?? Color.DeepSkyBlue;
            Opacity = .99;
            SetViewport(viewport);
        }

        internal void SetViewport(Rectangle viewport)
        {
            const int border = 2;
            Bounds = Rectangle.Inflate(viewport, border, border);
            var frame = new Region(new Rectangle(Point.Empty, Bounds.Size));
            frame.Exclude(new Rectangle(border, border, viewport.Width, viewport.Height));
            var oldRegion = Region;
            Region = frame;
            if (oldRegion != null) oldRegion.Dispose();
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
    }
}
