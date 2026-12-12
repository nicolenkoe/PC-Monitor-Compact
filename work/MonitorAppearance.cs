using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class MonitorAppearance
{
    static readonly string SettingsPath = Path.Combine(LocalTranslation.Settings, "appearance-v1.txt");
    const int DefaultScale = 100, DefaultOpacity = 87, DefaultVisible = 0xEFFF;
    const int DefaultVoiceSpeed = 2, DefaultVoiceVolume = 100;
    const int BrightTheme = 5;
    static readonly string[] Names = { "Графит", "Полночь", "Лес", "Янтарь", "Слива", "Яркая тема" };
    const int MinimumScale = 10, MaximumScale = 300, ScaleStep = 5;
    static readonly string[] Shapes = { "Прямые углы", "Закруглённые углы", "Скошенные углы" };
    static readonly Color[] Backgrounds = {
        Color.FromArgb(22, 27, 38), Color.FromArgb(10, 28, 54),
        Color.FromArgb(17, 43, 36), Color.FromArgb(47, 33, 22), Color.FromArgb(43, 25, 52), Color.FromArgb(13, 18, 30)
    };
    static readonly Color[] Accents = {
        Color.WhiteSmoke, Color.LightSkyBlue, Color.PaleGreen, Color.PeachPuff, Color.Plum, Color.FromArgb(244, 249, 255)
    };
    readonly Form monitor;
    readonly Label[] rows;
    readonly System.Collections.Generic.List<MetricTextGuard> metricGuards = new System.Collections.Generic.List<MetricTextGuard>();
    internal Label PingLabel { get; private set; }
    internal Label GatewayPingLabel { get; private set; }
    internal const string DefaultPingTarget = "77.88.8.8";
    internal string PingTarget { get; private set; }
    internal string SecondPingTarget { get; private set; }
    internal Button VpnButton { get; private set; }
    internal string VpnExecutable { get; private set; }
    string vpnAdapter = "AmneziaVPN";
    static readonly Color[] DefaultVpnColors = { Color.FromArgb(95, 250, 81),
        Color.FromArgb(255, 0, 0), Color.FromArgb(255, 255, 0) };
    Color[] vpnColors = (Color[])DefaultVpnColors.Clone();
    int vpnState = 2;
    string lastDetectedVpnAdapter;
    internal string VpnDetails { get; private set; }
    readonly TranslatorButton[] buttons;
    readonly Dictionary<Tuple<string, float>, Font> fonts = new Dictionary<Tuple<string, float>, Font>();
    string widgetFontFamily;
    float widgetFontPoints = 8.25f;
    int widthPercent = 100, heightPercent = 100, layout;
    Size desiredSize;
    int theme;
    int scale = DefaultScale;
    int opacity = DefaultOpacity;
    int shape;
    int trayIcon;
    bool metricIcons;
    Size regionSize;
    int regionShape;
    bool compact;
    internal bool ScreenshotNoticeEnabled { get; private set; }
    internal bool SendCaptureAfterPaste { get; private set; }
    internal bool WidgetInScreenshots { get; private set; }
    internal bool WidgetInVideo { get; private set; }
    internal bool VideoSystemAudio { get; private set; }
    internal bool VideoMicAudio { get; private set; }
    internal string VideoMicrophone { get; private set; }
    internal string VideoAudioOutput { get; private set; }
    internal int VideoMicrophoneGain { get; private set; }
    internal bool SplitVideo { get; private set; }
    internal int VideoPartMegabytes { get; private set; }
    internal bool ActionsDuringVideo { get; private set; }
    internal bool TaskbarRevealEnabled { get; private set; }
    internal event Action<bool> TaskbarRevealChanged;
    internal int TrayIconIndex { get { return trayIcon; } }
    internal event Action<int> TrayIconChanged;
    internal int VoiceIndex { get; private set; }
    internal int VoiceSpeed { get; private set; }
    internal int VoiceVolume { get; private set; }
    internal bool KeepVoiceReady { get; private set; }
    internal Action<Form, int, int, int> PreviewVoice { get; set; }
    internal Action CaptureSettings { get; set; }
    internal Action<Action> Restart { get; set; }
    int visible = DefaultVisible;

    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect bounds);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out CaptureCoordinates.NativeRect bounds);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr region, out CaptureCoordinates.NativeRect bounds);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] static extern IntPtr CreatePolygonRgn(Point[] points, int count, int mode);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);

    internal MonitorAppearance(Form monitor)
    {
        this.monitor = monitor;
        ScreenshotNoticeEnabled = true;
        SendCaptureAfterPaste = true;
        WidgetInScreenshots = WidgetInVideo = ActionsDuringVideo = true;
        VideoSystemAudio = VideoMicAudio = true;
        VideoMicrophoneGain = 12;
        SplitVideo = true;
        VideoPartMegabytes = 32;
        TaskbarRevealEnabled = true;
        VoiceSpeed = DefaultVoiceSpeed;
        VoiceVolume = DefaultVoiceVolume;
        PingTarget = DefaultPingTarget;
        rows = monitor.Controls.OfType<Label>().OrderBy(label => label.Top).ThenBy(label => label.Left).ToArray();
        buttons = monitor.Controls.OfType<TranslatorButton>().ToArray();
        PingLabel = new PingValueLabel(GetFont) { Text = "—",
            ContextMenuStrip = monitor.ContextMenuStrip };
        monitor.Controls.Add(PingLabel);
        GatewayPingLabel = new PingValueLabel(GetFont) { Text = "—",
            ContextMenuStrip = monitor.ContextMenuStrip };
        monitor.Controls.Add(GatewayPingLabel);
        VpnButton = new VpnWindowButton { AccessibleName = "Показать или свернуть окно VPN", FlatStyle = FlatStyle.Flat,
            TabStop = false, Margin = Padding.Empty, Padding = Padding.Empty,
            ContextMenuStrip = monitor.ContextMenuStrip };
        VpnButton.FlatAppearance.BorderSize = 0;
        VpnButton.Paint += PaintVpn;
        monitor.Controls.Add(VpnButton);
        var vpnTimer = new Timer { Interval = 2000 };
        vpnTimer.Tick += (s, e) => { if (VpnButton.Visible) RefreshVpn(); };
        monitor.Disposed += (s, e) => vpnTimer.Dispose();
        monitor.Disposed += (s, e) => {
            foreach (Font font in fonts.Values) font.Dispose();
        };
        monitor.VisibleChanged += (s, e) => {
            if (monitor.Visible && monitor.IsHandleCreated)
                monitor.BeginInvoke((Action)ApplySize);
        };
        monitor.HandleDestroyed += (s, e) => regionSize = Size.Empty;
        try
        {
            if (File.Exists(SettingsPath))
            {
                string[] settings = File.ReadAllLines(SettingsPath);
                int value;
                if (settings.Length >= 3 && int.TryParse(settings[0], out value) && value >= 0 && value < Names.Length)
                {
                    theme = value;
                    bool.TryParse(settings[1], out compact);
                    if (int.TryParse(settings[2], out value))
                        visible = (value & DefaultVisible) | (settings.Length < 14 ? 0x600 : 0) |
                            (settings.Length < 18 ? 0x2000 : 0) | (settings.Length < 37 ? 0x4000 : 0) |
                            (settings.Length < 38 ? 0x8000 : 0);
                    if (settings.Length >= 4 && int.TryParse(settings[3], out value) && value >= MinimumScale && value <= MaximumScale && value % ScaleStep == 0)
                        scale = value;
                    bool enabled;
                    if (settings.Length >= 5 && bool.TryParse(settings[4], out enabled))
                        ScreenshotNoticeEnabled = enabled;
                    if (settings.Length >= 6 && int.TryParse(settings[5], out value))
                        opacity = Math.Max(25, Math.Min(100, value));
                    if (settings.Length >= 7 && bool.TryParse(settings[6], out enabled))
                        TaskbarRevealEnabled = enabled;
                    if (settings.Length >= 8 && int.TryParse(settings[7], out value) && value >= 0 && value < Shapes.Length)
                        shape = value;
                    if (settings.Length >= 9 && int.TryParse(settings[8], out value) && value >= 0 && value < TrayArtwork.Names.Length)
                        trayIcon = value;
                    if (settings.Length >= 10 && bool.TryParse(settings[9], out enabled))
                        metricIcons = enabled;
                    if (settings.Length >= 11 && int.TryParse(settings[10], out value) && value >= 0 && value < SileroVoice.Names.Length)
                        VoiceIndex = value;
                    if (settings.Length >= 12 && int.TryParse(settings[11], out value) && value >= 0 && value <= 4)
                        VoiceSpeed = value;
                    if (settings.Length >= 13 && int.TryParse(settings[12], out value) && value >= 0 && value <= 100)
                        VoiceVolume = value;
                    if (settings.Length >= 15) PingTarget = RestorePingTarget(settings[14]);
                    if (settings.Length >= 16 && bool.TryParse(settings[15], out enabled))
                        KeepVoiceReady = enabled;
                    if (settings.Length >= 19 && bool.TryParse(settings[18], out enabled))
                        SendCaptureAfterPaste = enabled;
                    if (settings.Length >= 20 && bool.TryParse(settings[19], out enabled))
                        WidgetInScreenshots = enabled;
                    if (settings.Length >= 21 && bool.TryParse(settings[20], out enabled))
                        WidgetInVideo = enabled;
                    if (settings.Length >= 22 && bool.TryParse(settings[21], out enabled))
                        ActionsDuringVideo = enabled;
                    if (settings.Length >= 23 && NetworkTraffic.ValidTarget(settings[22]))
                        SecondPingTarget = settings[22].Trim();
                    if (settings.Length >= 24) VpnExecutable = settings[23];
                    if (settings.Length >= 25) vpnAdapter = settings[24];
                    for (int i = 0; i < vpnColors.Length && settings.Length > 25 + i; i++)
                        if (int.TryParse(settings[25 + i], out value)) vpnColors[i] = Color.FromArgb(value);
                    if (settings.Length >= 29 && !string.IsNullOrWhiteSpace(settings[28])) widgetFontFamily = settings[28];
                    float points;
                    if (settings.Length >= 30 && float.TryParse(settings[29], NumberStyles.Float,
                        CultureInfo.InvariantCulture, out points) && points >= 6 && points <= 24)
                        widgetFontPoints = points;
                    if (settings.Length >= 31 && int.TryParse(settings[30], out value) && value >= 50 && value <= 200)
                        widthPercent = value;
                    if (settings.Length >= 32 && int.TryParse(settings[31], out value) && value >= 50 && value <= 200)
                        heightPercent = value;
                    if (settings.Length >= 33 && int.TryParse(settings[32], out value) && value >= 0 && value <= 2)
                        layout = value;
                    if (settings.Length >= 34 && bool.TryParse(settings[33], out enabled)) VideoSystemAudio = enabled;
                    if (settings.Length >= 35 && bool.TryParse(settings[34], out enabled)) VideoMicAudio = enabled;
                    if (settings.Length >= 36) VideoMicrophone = settings[35];
                    if (settings.Length >= 39) VideoAudioOutput = settings[38];
                    if (settings.Length >= 40 && int.TryParse(settings[39], out value))
                        VideoMicrophoneGain = Math.Max(-12, Math.Min(24, value));
                    if (settings.Length >= 41 && bool.TryParse(settings[40], out enabled)) SplitVideo = enabled;
                    if (settings.Length >= 42 && int.TryParse(settings[41], out value))
                        VideoPartMegabytes = Math.Max(4, Math.Min(512, value));
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        for (int i = 0; i < rows.Length; i += 2)
        {
            int metric = i / 2;
            Label label = rows[i];
            Label value = rows[i + 1];
            label.AutoSize = value.AutoSize = false;
            label.UseCompatibleTextRendering = value.UseCompatibleTextRendering = false;
            label.TextAlign = ContentAlignment.MiddleLeft;
            value.TextAlign = ContentAlignment.MiddleRight;
            label.AccessibleName = label.Text;
            label.Text = "";
            if (metric < 4)
            {
                value.TextChanged += (s, e) => label.Invalidate();
                value.ForeColorChanged += (s, e) => label.Invalidate();
                label.Paint += (s, e) => PaintMetric(e.Graphics, label, value, metric);
            }
            else
                label.Paint += (s, e) => PaintTrafficArrow(e.Graphics, label, metric == 4);
        }
        foreach (ToolStripItem item in monitor.ContextMenuStrip.Items.Cast<ToolStripItem>()
            .Where(item => item.Text.StartsWith("Непрозрачность (", StringComparison.Ordinal) ||
                item.Text.StartsWith("Непрозрачность ", StringComparison.Ordinal)).ToArray())
        {
            monitor.ContextMenuStrip.Items.Remove(item);
            item.Dispose();
        }
        ApplyOpacity();
        foreach (Label label in rows.Concat(new[] { PingLabel, GatewayPingLabel }))
            metricGuards.Add(new MetricTextGuard(label));
        Apply();
        RefreshVpn();
        vpnTimer.Start();
    }

    void PaintTrafficArrow(Graphics graphics, Label label, bool inbound)
    {
        int sharedWidth = Math.Min(rows[8].ClientSize.Width, rows[10].ClientSize.Width);
        float width = Math.Min(sharedWidth - 0.6f, label.Height * 0.5f);
        float height = Math.Min(label.Height * 0.67f, width * 2.2f);
        if (width <= 0 || height <= 0) return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float center = label.Width / 2f + (inbound ? 1f : -1f) * sharedWidth * 0.13f;
        float middle = label.Height / 2f;
        float tip = middle + (inbound ? height : -height) / 2f;
        float tail = middle - (inbound ? height : -height) / 2f;
        float shoulder = tip + (tail - tip) * 0.38f;
        using (var pen = new Pen(label.ForeColor, Math.Max(0.45f, width * 0.11f)) {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        })
        {
            graphics.DrawLine(pen, center, tail, center, tip);
            graphics.DrawLines(pen, new[] { new PointF(center - width * 0.35f, shoulder),
                new PointF(center, tip), new PointF(center + width * 0.35f, shoulder) });
        }
    }

    const TextFormatFlags MetricTextFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

    void PaintMetric(Graphics graphics, Label label, Label value, int metric)
    {
        Rectangle area = label.ClientRectangle;
        if (area.Width < 1 || area.Height < 1) return;
        string name = label.AccessibleName ?? "";
        string shown = value.Text;
        Font numberFont = value.Font;
        int gap = Math.Max(1, Pixels(2));
        int nameWidth = metricIcons ? Math.Max(1, Pixels(12)) : MetricWidth(graphics, name, label.Font);
        int valueWidth = MetricWidth(graphics, shown, value.Font);
        bool compactNamesFit = true;
        if (compact)
        {
            string widest = "100%";
            int maximumNameWidth = metricIcons ? nameWidth :
                Enumerable.Range(0, 4).Max(index => MetricWidth(graphics, rows[index * 2].AccessibleName, label.Font));
            if (maximumNameWidth + gap + MetricWidth(graphics, widest, numberFont) > area.Width)
            {
                widest = "100";
                if (shown.EndsWith("%", StringComparison.Ordinal))
                    shown = shown.Substring(0, shown.Length - 1);
                valueWidth = MetricWidth(graphics, shown, numberFont);
            }
            int labelBudget = area.Width - gap - MetricWidth(graphics, widest, numberFont);
            compactNamesFit = numberFont.Height <= area.Height + 1 && labelBudget >= 0;
            if (metricIcons)
                compactNamesFit &= labelBudget >= nameWidth;
            else
            {
                int prefix = compactNamesFit ? 3 : 0;
                while (prefix > 0 && Enumerable.Range(0, 4).Any(index => {
                    string title = rows[index * 2].AccessibleName ?? "";
                    return MetricWidth(graphics, title.Substring(0, Math.Min(prefix, title.Length)), label.Font) > labelBudget;
                })) prefix--;
                name = name.Substring(0, Math.Min(prefix, name.Length));
                nameWidth = MetricWidth(graphics, name, label.Font);
            }
        }
        if (nameWidth + gap + valueWidth > area.Width && shown.EndsWith("%", StringComparison.Ordinal))
        {
            shown = shown.Substring(0, shown.Length - 1);
            valueWidth = MetricWidth(graphics, shown, value.Font);
        }
        while ((valueWidth > area.Width || numberFont.Height > area.Height + 1) && numberFont.Size > 1)
        {
            name = "";
            numberFont = GetFont(Math.Max(1f, numberFont.Size - 0.5f));
            valueWidth = MetricWidth(graphics, shown, numberFont);
        }
        if (valueWidth > area.Width || numberFont.Height > area.Height + 1)
        {
            DrawScaledText(graphics, shown, numberFont, area, MetricColor(value.ForeColor, theme), true);
            return;
        }
        int remaining = Math.Max(0, area.Width - valueWidth - gap);
        if (metricIcons)
        {
            if (compactNamesFit && numberFont == value.Font && remaining >= nameWidth)
                MetricArtwork.Draw(graphics, new Rectangle(area.X, area.Y, nameWidth, area.Height), metric, Accents[theme]);
        }
        else
        {
            while (name.Length > 0 && MetricWidth(graphics, name, label.Font) > remaining)
                name = name.Substring(0, name.Length - 1);
            if (name.Length > 0)
                TextRenderer.DrawText(graphics, name, label.Font,
                    new Rectangle(area.X, area.Y, remaining, area.Height), label.ForeColor, MetricTextFlags);
        }
        TextRenderer.DrawText(graphics, shown, numberFont, area, MetricColor(value.ForeColor, theme),
            MetricTextFlags | TextFormatFlags.Right);
    }

    static Color MetricColor(Color original, int palette)
    {
        if (palette != BrightTheme) return original;
        if (original.ToArgb() == Color.MediumSeaGreen.ToArgb()) return DefaultVpnColors[0];
        if (original.ToArgb() == Color.Gold.ToArgb()) return DefaultVpnColors[2];
        if (original.ToArgb() == Color.Salmon.ToArgb()) return DefaultVpnColors[1];
        return original;
    }

    static int MetricWidth(Graphics graphics, string text, Font font)
    {
        return string.IsNullOrEmpty(text) ? 0 :
            TextRenderer.MeasureText(graphics, text, font, new Size(int.MaxValue, int.MaxValue), MetricTextFlags).Width;
    }

    sealed class PingValueLabel : Label
    {
        readonly Func<float, Font> getFont;

        internal PingValueLabel(Func<float, Font> getFont)
        {
            this.getFont = getFont;
            AutoSize = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle area = ClientRectangle;
            if (area.Width < 1 || area.Height < 1 || string.IsNullOrEmpty(Text)) return;
            Font drawingFont = Font;
            const TextFormatFlags flags = MetricTextFlags | TextFormatFlags.HorizontalCenter;
            while (true)
            {
                Size needed = TextRenderer.MeasureText(e.Graphics, Text, drawingFont,
                    new Size(int.MaxValue, int.MaxValue), flags);
                if (needed.Width <= area.Width && needed.Height <= area.Height)
                {
                    TextRenderer.DrawText(e.Graphics, Text, drawingFont, area, ForeColor, flags);
                    return;
                }
                if (drawingFont.Size <= 1f) break;
                drawingFont = getFont(Math.Max(1f, drawingFont.Size - 0.5f));
            }
            DrawScaledText(e.Graphics, Text, drawingFont, area, ForeColor, false);
        }
    }

    static void DrawScaledText(Graphics graphics, string text, Font font, Rectangle area, Color color, bool alignRight)
    {
        if (area.Width < 1 || area.Height < 1 || string.IsNullOrEmpty(text)) return;
        using (var brush = new SolidBrush(color))
        using (var format = new StringFormat(StringFormat.GenericTypographic))
        {
            format.FormatFlags |= StringFormatFlags.NoWrap;
            SizeF needed = graphics.MeasureString(text, font, PointF.Empty, format);
            float width = Math.Max(1f, needed.Width), height = Math.Max(1f, needed.Height);
            float xScale = Math.Min(1f, area.Width / width);
            float yScale = Math.Min(1f, area.Height / height);
            var state = graphics.Save();
            try
            {
                graphics.TranslateTransform(area.X + (area.Width - width * xScale) / (alignRight ? 1f : 2f),
                    area.Y + (area.Height - height * yScale) / 2);
                graphics.ScaleTransform(xScale, yScale);
                graphics.DrawString(text, font, brush, PointF.Empty, format);
            }
            finally { graphics.Restore(state); }
        }
    }

    void RefreshVpn()
    {
        int state = 2;
        string details = "Укажите имя сетевого адаптера в настройках VPN.";
        if (!string.IsNullOrWhiteSpace(vpnAdapter))
        {
            details = "Адаптер «" + vpnAdapter + "» не найден. Проверьте его имя в настройках VPN.";
            try
            {
                var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, vpnAdapter, StringComparison.OrdinalIgnoreCase));
                if (adapter != null)
                {
                    lastDetectedVpnAdapter = vpnAdapter;
                    if (adapter.OperationalStatus == OperationalStatus.Up) state = 0;
                    else if (adapter.OperationalStatus == OperationalStatus.Down ||
                        adapter.OperationalStatus == OperationalStatus.LowerLayerDown ||
                        adapter.OperationalStatus == OperationalStatus.NotPresent ||
                        adapter.OperationalStatus == OperationalStatus.Dormant) state = 1;
                    details = vpnAdapter + (state == 0 ? " — адаптер активен" : state == 1 ?
                        " — адаптер отключён" : " — состояние адаптера неизвестно");
                }
                else if (string.Equals(lastDetectedVpnAdapter, vpnAdapter, StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(vpnAdapter, "AmneziaVPN", StringComparison.OrdinalIgnoreCase) &&
                     (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AmneziaVPN", "AmneziaVPN.exe")) ||
                      File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "AmneziaVPN", "AmneziaVPN.exe")))))
                {
                    state = 1;
                    details = vpnAdapter + " — адаптер исчез из списка Windows. Откройте VPN-клиент, чтобы подключиться.";
                }
            }
            catch (NetworkInformationException) { details = "Windows не вернула список адаптеров. Проверьте сетевые подключения."; }
        }
        VpnDetails = details + "\r\nНажмите, чтобы показать или свернуть окно VPN-клиента.";
        if (vpnState == state) return;
        vpnState = state;
        VpnButton.Invalidate();
    }

    sealed class VpnWindowButton : Button
    {
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0021) // WM_MOUSEACTIVATE
            {
                message.Result = new IntPtr(3); // MA_NOACTIVATE preserves the foreground VPN window until Click.
                return;
            }
            base.WndProc(ref message);
        }
    }

    void PaintVpn(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(monitor.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float size = Math.Min(VpnButton.ClientSize.Width, VpnButton.ClientSize.Height);
        if (size <= 0) return;
        g.TranslateTransform((VpnButton.Width - size) / 2, (VpnButton.Height - size) / 2);
        g.ScaleTransform(size / 12, size / 12);
        using (var pen = new Pen(vpnColors[vpnState], 1.15f) { LineJoin = LineJoin.Round })
        {
            g.DrawPolygon(pen, new[] { new PointF(6, 1), new PointF(10.5f, 3), new PointF(10, 7.5f),
                new PointF(6, 11), new PointF(2, 7.5f), new PointF(1.5f, 3) });
            if (vpnState == 0) g.DrawLines(pen, new[] { new PointF(3.8f, 6), new PointF(5.3f, 7.5f), new PointF(8.3f, 4.5f) });
            else if (vpnState == 1) g.DrawLine(pen, 4, 6, 8, 6);
            else { g.DrawLine(pen, 6, 3.5f, 6, 6.5f); g.DrawLine(pen, 6, 8, 6, 8.5f); }
        }
    }

    void ApplyOpacity()
    {
        // Keep the widget layered even at the 100% setting, so plain screen captures omit it.
        monitor.Opacity = Math.Min(254.0 / 255, opacity / 100.0);
    }

    internal static string RestorePingTarget(string setting)
    {
        if (string.IsNullOrWhiteSpace(setting)) return DefaultPingTarget;
        var legacy = setting.Split(',').Select(item => item.Trim()).ToArray();
        if (legacy.Length == 2 && legacy[0] == "1.1.1.1" && legacy[1] == "8.8.8.8")
            return DefaultPingTarget;
        return legacy.FirstOrDefault(NetworkTraffic.ValidTarget) ?? DefaultPingTarget;
    }

    int Pixels(int value) { return (value * scale * widthPercent + 5000) / 10000; }
    int VerticalPixels(int value) { return (value * scale * heightPercent + 5000) / 10000; }

    static Region ShapeRegion(Size size, int shape, int cut)
    {
        if (shape == 0) return null;
        int w = size.Width, h = size.Height;
        cut = Math.Min(cut, Math.Min(w, h) / 2);
        if (cut < 1) return null;
        using (var path = new GraphicsPath())
        {
            if (shape == 1)
            {
                int diameter = cut * 2;
                path.AddArc(0, 0, diameter, diameter, 180, 90);
                path.AddArc(w - diameter, 0, diameter, diameter, 270, 90);
                path.AddArc(w - diameter, h - diameter, diameter, diameter, 0, 90);
                path.AddArc(0, h - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
            }
            else
                path.AddPolygon(new[] { new Point(cut, 0), new Point(w - cut, 0), new Point(w, cut),
                    new Point(w, h - cut), new Point(w - cut, h), new Point(cut, h),
                    new Point(0, h - cut), new Point(0, cut) });
            return new Region(path);
        }
    }

    bool maskCoversValues;

    internal void RepairMask()
    {
        if (maskCoversValues) return;
        maskCoversValues = true;
        regionSize = Size.Empty;
        ApplyShape();
    }

    internal void RestoreMask()
    {
        maskCoversValues = false;
        regionSize = Size.Empty;
        ApplyShape();
        if (!monitor.IsHandleCreated) return;
        var later = new System.Windows.Forms.Timer { Interval = 2000 };
        later.Tick += (s, e) => {
            later.Stop();
            later.Dispose();
            regionSize = Size.Empty;
            ApplyShape();
        };
        later.Start();
    }

    void ApplyShape()
    {
        if (!monitor.IsHandleCreated || desiredSize.IsEmpty) return;
        Size logical;
        using (new WidgetUiCoordinates())
        {
            CaptureCoordinates.NativeRect bounds;
            if (!GetClientRect(monitor.Handle, out bounds)) return;
            logical = bounds.Bounds.Size;
        }
        // While the window is scaled by Windows, the mask stays in logical pixels and
        // Windows enlarges it with the panel. After the window itself becomes per-monitor,
        // a logical mask is only the left half and hides the percentages.
        int dpi;
        Size region;
        Size physical = PhysicalSize(out dpi, out region);
        bool clipped = region.Width > 0 && physical.Width > region.Width + physical.Width / 5;
        if (dpi <= 96)
        {
            if (!clipped && regionSize == logical && regionShape == shape) return;
            using (new WidgetUiCoordinates())
                monitor.Region = ShapeRegion(logical, shape, Pixels(shape == 1 ? 8 : 5));
            regionSize = logical;
            regionShape = shape;
            return;
        }
        Size size = physical.Width >= logical.Width && physical.Height >= logical.Height ? physical : logical;
        if (regionSize == size && regionShape == shape) return;
        int cut = Pixels(shape == 1 ? 8 : 5);
        if (logical.Width > 0 && size.Width > logical.Width)
            cut = Math.Max(1, cut * size.Width / logical.Width);
        IntPtr handle = monitor.Handle;
        int shapeNow = shape;
        Size apply = size;
        int cutNow = cut;
        var thread = new System.Threading.Thread(() => {
            WidgetUiCoordinates.PushPerMonitor();
            SetWindowRgn(handle, WindowRegion(apply, shapeNow, cutNow), true);
        }) { IsBackground = true };
        thread.Start();
        regionSize = size;
        regionShape = shape;
    }

    Size PhysicalSize(out int dpi, out Size region)
    {
        Size seen = Size.Empty;
        Size box = Size.Empty;
        int found = 0;
        IntPtr handle = monitor.Handle;
        var reader = new System.Threading.Thread(() => {
            WidgetUiCoordinates.PushPerMonitor();
            CaptureCoordinates.NativeRect rect;
            if (GetWindowRect(handle, out rect)) seen = rect.Bounds.Size;
            found = (int)GetDpiForWindow(handle);
            IntPtr mask = CreateRectRgn(0, 0, 0, 0);
            if (GetWindowRgn(handle, mask) != 0)
            {
                CaptureCoordinates.NativeRect bounds;
                GetRgnBox(mask, out bounds);
                box = bounds.Bounds.Size;
            }
            DeleteObject(mask);
        }) { IsBackground = true };
        reader.Start();
        reader.Join(200);
        dpi = found;
        region = box;
        return seen;
    }

    static IntPtr WindowRegion(Size size, int shape, int cut)
    {
        if (shape == 0 || size.Width < 1 || size.Height < 1) return IntPtr.Zero;
        cut = Math.Min(Math.Max(cut, 0), Math.Min(size.Width, size.Height) / 2);
        if (cut < 1) return IntPtr.Zero;
        if (shape == 1)
            return CreateRoundRectRgn(0, 0, size.Width, size.Height, cut * 2, cut * 2);
        var points = new[] {
            new Point(cut, 0), new Point(size.Width - cut, 0), new Point(size.Width, cut),
            new Point(size.Width, size.Height - cut), new Point(size.Width - cut, size.Height),
            new Point(cut, size.Height), new Point(0, size.Height - cut), new Point(0, cut) };
        return CreatePolygonRgn(points, points.Length, 1);
    }

    void ApplySize()
    {
        if (monitor.IsDisposed) return;
        using (new WidgetUiCoordinates())
        {
            if (!monitor.IsHandleCreated)
                monitor.ClientSize = desiredSize;
            else
            {
                CaptureCoordinates.NativeRect bounds;
                if (!GetClientRect(monitor.Handle, out bounds) || bounds.Bounds.Size != desiredSize)
                {
                    CaptureCoordinates.NativeRect window;
                    bool located = GetWindowRect(monitor.Handle, out window);
                    Point previous = window.Bounds.Location;
                    Point location = previous;
                    if (located)
                    {
                        Rectangle work = Screen.FromHandle(monitor.Handle).WorkingArea;
                        location = MonitorPosition.KeepVisible(previous, desiredSize, new[] { work }, work);
                    }
                    uint flags = !located || location == previous ? 0x16u : 0x14u;
                    if (SetWindowPos(monitor.Handle, IntPtr.Zero, location.X, location.Y, desiredSize.Width, desiredSize.Height, flags))
                        regionSize = Size.Empty;
                }
            }
            ApplyShape();
        }
    }

    void Apply()
    {
        using (new WidgetUiCoordinates())
        {
        monitor.SuspendLayout();
        try
        {
            monitor.BackColor = Backgrounds[theme];
            float fontFactor = scale * widgetFontPoints / 825f;
            float fontSize = (compact ? 9f : 11f) * fontFactor;
            Font scaledFont = GetFont(fontSize);
            Font valueFont = GetFont((compact ? 11f : 12f) * fontFactor);
            int height = compact ? 14 : 18;
            const int widgetWidth = 65;
            int y = compact ? 1 : 2;
            int metricsBottom = VerticalPixels(y);
            int extraMetricHeight = 0;
            int metricsColumn = layout == 2 ? widgetWidth : 0;
            int actionsColumn = layout == 1 ? widgetWidth : 0;
            bool down = (visible & 0x200) != 0, up = (visible & 0x400) != 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Label label = rows[i];
                int row = i / 2;
                bool name = i % 2 == 0;
                bool showRow = (visible & (1 << (row < 4 ? row : row + 5))) != 0;
                label.Visible = showRow && (row < 4 ? name : !name || (!compact && (visible & 0x4000) != 0));
                int left = Pixels(metricsColumn + (name ? 2 : 29));
                int right = Pixels(metricsColumn + 63);
                if (row == 4 && name && layout != 0)
                {
                    metricsBottom = VerticalPixels(y) + extraMetricHeight;
                    extraMetricHeight = 0;
                    y = compact ? 1 : 2;
                }
                if (row >= 4)
                {
                    int start = row == 4 ? (name ? 28 : 1) : (name ? 32 : 37);
                    int end = row == 4 ? (name ? 32 : 28) : (name ? 37 : 64);
                    left = Pixels(actionsColumn + start);
                    right = Pixels(actionsColumn + end);
                }
                int rowTop = VerticalPixels(y) + extraMetricHeight;
                int naturalHeight = VerticalPixels(y + height) - VerticalPixels(y);
                int rowHeight = row < 4 ? Math.Max(4, naturalHeight) : naturalHeight;
                label.SetBounds(left, rowTop, right - left, rowHeight);
                label.Font = name ? scaledFont : valueFont;
                if (name)
                {
                    label.ForeColor = row >= 4 ? Color.FromArgb(200, 208, 219) : Accents[theme];
                    label.Invalidate();
                }
                if (!name && row < 4)
                {
                    rows[i - 1].Invalidate();
                    if (showRow)
                    {
                        extraMetricHeight += rowHeight - naturalHeight;
                        y += height;
                    }
                }
            }
            if (down || up)
            {
                rows[8].Invalidate();
                rows[10].Invalidate();
                y += height;
            }
            bool ping = (visible & 0x800) != 0;
            PingLabel.Visible = ping;
            PingLabel.Font = scaledFont;
            PingLabel.ForeColor = Accents[theme];
            PingLabel.SetBounds(Pixels(actionsColumn + 1), VerticalPixels(y) + extraMetricHeight, Pixels(actionsColumn + 28) - Pixels(actionsColumn + 1), VerticalPixels(y + height) - VerticalPixels(y));
            GatewayPingLabel.Visible = ping;
            GatewayPingLabel.Font = scaledFont;
            GatewayPingLabel.ForeColor = Accents[theme];
            GatewayPingLabel.SetBounds(Pixels(actionsColumn + 37), VerticalPixels(y) + extraMetricHeight, Pixels(actionsColumn + 64) - Pixels(actionsColumn + 37), VerticalPixels(y + height) - VerticalPixels(y));
            VpnButton.Visible = ping && (visible & 0x8000) != 0;
            VpnButton.SetBounds(Pixels(actionsColumn + 28), VerticalPixels(y) + extraMetricHeight, Pixels(actionsColumn + 37) - Pixels(actionsColumn + 28), VerticalPixels(y + height) - VerticalPixels(y));
            if (ping) y += height;
            y += compact ? 0 : 1;
            int buttonHeight = compact ? 19 : 22;
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Visible = (visible & ButtonBit(i)) != 0;
            }
            foreach (var group in new[] { 0, 1, 2, 3, 5, 4 }
                .Where(i => (visible & ButtonBit(i)) != 0).GroupBy(i => i < 3))
            {
                var row = group.ToArray();
                for (int column = 0; column < row.Length; column++)
                {
                    int left = Pixels(actionsColumn + 1 + column * (widgetWidth - 2) / row.Length);
                    int right = Pixels(actionsColumn + 1 + (column + 1) * (widgetWidth - 2) / row.Length);
                    var button = buttons[row[column]];
                    button.SetBounds(left, VerticalPixels(y) + extraMetricHeight, right - left, VerticalPixels(y + buttonHeight) - VerticalPixels(y));
                    button.ForeColor = Accents[theme];
                    button.Invalidate();
                }
                y += buttonHeight;
            }
            desiredSize = new Size(Pixels(layout == 0 ? widgetWidth : 2 * widgetWidth), Math.Max(VerticalPixels(18), Math.Max(metricsBottom, VerticalPixels(y + (compact ? 0 : 1)) + extraMetricHeight)));
            ApplySize();
        }
        finally { monitor.ResumeLayout(false); }
        }
    }

    static int ElementBit(int index) { return 1 << (index >= 12 ? index + 1 : index); }
    static int ButtonBit(int index) { return 1 << (index == 5 ? 13 : index + 4); }

    Font GetFont(float size)
    {
        Font font;
        // Controls can retain an equal Font instance, so keep these alive with the form.
        size = Math.Max(1f, (float)Math.Round(size * 4) / 4);
        string family = widgetFontFamily ?? monitor.Font.FontFamily.Name;
        var key = Tuple.Create(family, size);
        if (!fonts.TryGetValue(key, out font))
        {
            font = new Font(family, size, GraphicsUnit.Pixel);
            fonts.Add(key, font);
        }
        return font;
    }

    internal void Show()
    {
        using (new WidgetUiCoordinates()) ShowSettings();
    }

    void ShowSettings()
    {
        int originalTheme = theme, originalScale = scale, originalOpacity = opacity, originalVisible = visible;
        int originalShape = shape, originalTrayIcon = trayIcon;
        bool originalCompact = compact, originalNotice = ScreenshotNoticeEnabled, originalTaskbar = TaskbarRevealEnabled;
        bool originalMetricIcons = metricIcons;
        int originalVoice = VoiceIndex, originalSpeed = VoiceSpeed, originalVolume = VoiceVolume;
        bool originalKeepVoiceReady = KeepVoiceReady;
        string originalPingTarget = PingTarget;
        bool originalSystemAudio = VideoSystemAudio, originalMicAudio = VideoMicAudio;
        string originalMicrophone = VideoMicrophone, originalOutput = VideoAudioOutput;
        int originalMicrophoneGain = VideoMicrophoneGain, originalPartLimit = VideoPartMegabytes;
        bool originalSplitVideo = SplitVideo;
        string originalFontFamily = widgetFontFamily;
        float originalFontPoints = widgetFontPoints;
        int originalWidth = widthPercent, originalHeight = heightPercent, originalLayout = layout;
        Point originalPosition = monitor.Location;
        string selectedVpnExecutable = VpnExecutable, selectedVpnAdapter = vpnAdapter;
        Color[] selectedVpnColors = (Color[])vpnColors.Clone();
        using (var dialog = new Form {
            Text = "Настройки PC Monitor", ClientSize = new Size(365, 404),
            AutoScaleMode = AutoScaleMode.None, TopMost = true,
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, Font = new Font("Segoe UI", 13, GraphicsUnit.Pixel)
        })
        using (var hints = new ToolTip { AutoPopDelay = WidgetHints.VisibleMilliseconds })
        {
            var design = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(14, 33), Width = 155 };
            design.Items.AddRange(Names);
            design.SelectedIndex = theme;
            var preview = new Label { Location = new Point(185, 29), Size = new Size(140, 27),
                TextAlign = ContentAlignment.MiddleCenter };
            preview.Paint += (s, e) => {
                int width = preview.ClientSize.Width / 3;
                string[] examples = { "16%", "75%", "95%" };
                Color[] levels = { Color.MediumSeaGreen, Color.Gold, Color.Salmon };
                for (int i = 0; i < examples.Length; i++)
                    TextRenderer.DrawText(e.Graphics, examples[i], preview.Font,
                        new Rectangle(i * width, 0, width, preview.ClientSize.Height), MetricColor(levels[i], design.SelectedIndex),
                        MetricTextFlags | TextFormatFlags.HorizontalCenter);
            };
            EventHandler previewTheme = (s, e) => {
                preview.BackColor = Backgrounds[design.SelectedIndex];
                preview.ForeColor = design.SelectedIndex == BrightTheme ? DefaultVpnColors[0] : Accents[design.SelectedIndex];
                preview.Invalidate();
                theme = design.SelectedIndex;
                Apply();
            };
            design.SelectedIndexChanged += previewTheme;
            previewTheme(null, null);
            var zoomMinus = new RepeatButton { Text = "−", AccessibleName = "Уменьшить масштаб",
                Location = new Point(142, 67), Width = 25 };
            var zoomValue = new Label { Location = new Point(172, 70), Width = 45,
                Text = scale + "%", TextAlign = ContentAlignment.MiddleCenter };
            var zoomPlus = new RepeatButton { Text = "+", AccessibleName = "Увеличить масштаб",
                Location = new Point(220, 67), Width = 25 };
            Action<int> adjustScale = change => {
                int next = Math.Max(MinimumScale, Math.Min(MaximumScale, scale + change));
                if (next == scale) return;
                scale = next;
                zoomValue.Text = scale + "%";
                Apply();
            };
            zoomMinus.Click += (s, e) => adjustScale(-ScaleStep);
            zoomPlus.Click += (s, e) => adjustScale(ScaleStep);
            var minus = new RepeatButton { Text = "−", Location = new Point(142, 100), Width = 25 };
            var amount = new Label { Location = new Point(172, 103), Width = 45,
                Text = opacity + "%", TextAlign = ContentAlignment.MiddleCenter };
            var plus = new RepeatButton { Text = "+", Location = new Point(220, 100), Width = 25 };
            Action<int> adjust = change => {
                opacity = Math.Max(25, Math.Min(100, opacity + change));
                amount.Text = opacity + "%";
                ApplyOpacity();
            };
            minus.Click += (s, e) => adjust(-5);
            plus.Click += (s, e) => adjust(5);
            var smaller = new CheckBox { Text = "Ещё компактнее", Checked = compact,
                Location = new Point(14, 132), AutoSize = true };
            var elements = new CheckedListBox { Location = new Point(14, 183), Size = new Size(311, 205),
                CheckOnClick = true };
            foreach (string name in new[] { "CPU", "RAM", "DSK", "GPU" }.Concat(buttons.Take(5).Select(button => button.AccessibleName))
                .Concat(new[] { "↓ Входящая скорость сети", "↑ Исходящая скорость сети", "Пинг", buttons[5].AccessibleName, "Стрелки трафика", "Значок VPN" }))
                elements.Items.Add(name, (visible & ElementBit(elements.Items.Count)) != 0);
            var screenshotNotice = new CheckBox { Text = "Подсказка после скриншота", Checked = ScreenshotNoticeEnabled,
                Location = new Point(14, 403), AutoSize = true };
            var taskbar = new CheckBox { Text = "Поднимать панель задач у края экрана", Checked = TaskbarRevealEnabled,
                Location = new Point(14, 428), AutoSize = true };
            hints.SetToolTip(taskbar, "Если панель задач перекрыта, задержите указатель у её края экрана.\r\n" +
                "PC Monitor поднимет панель поверх окон. Без галочки действует обычное поведение Windows.");
            smaller.CheckedChanged += (s, e) => { compact = smaller.Checked; Apply(); };
            screenshotNotice.CheckedChanged += (s, e) => ScreenshotNoticeEnabled = screenshotNotice.Checked;
            taskbar.CheckedChanged += (s, e) => SetTaskbarReveal(taskbar.Checked);
            var formShape = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(142, 454), Width = 175 };
            formShape.Items.AddRange(Shapes);
            formShape.SelectedIndex = shape;
            formShape.SelectedIndexChanged += (s, e) => {
                shape = formShape.SelectedIndex;
                ApplyShape();
            };
            var iconPicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24, MaxDropDownItems = 10,
                Location = new Point(142, 483), Width = 175 };
            var glyphs = Enumerable.Range(0, TrayArtwork.Names.Length).Select(TrayArtwork.Draw).ToArray();
            dialog.Disposed += (s, e) => { foreach (Bitmap glyph in glyphs) glyph.Dispose(); };
            iconPicker.Items.AddRange(TrayArtwork.Names);
            iconPicker.SelectedIndex = trayIcon;
            iconPicker.DrawItem += (s, e) => {
                e.DrawBackground();
                if (e.Index < 0) return;
                e.Graphics.DrawImage(glyphs[e.Index], new Rectangle(e.Bounds.Left + 2, e.Bounds.Top + 2, 20, 20));
                TextRenderer.DrawText(e.Graphics, TrayArtwork.Names[e.Index], e.Font,
                    new Rectangle(e.Bounds.Left + 28, e.Bounds.Top, Math.Max(1, e.Bounds.Width - 28), e.Bounds.Height),
                    e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                e.DrawFocusRectangle();
            };
            iconPicker.SelectedIndexChanged += (s, e) => SetTrayIcon(iconPicker.SelectedIndex);
            var metricPicker = new CheckBox { Text = "Значки вместо подписей CPU, RAM, DSK и GPU",
                Checked = metricIcons, AutoSize = true, Location = new Point(14, 513) };
            metricPicker.CheckedChanged += (s, e) => { metricIcons = metricPicker.Checked; Apply(); };
            var widgetFont = new Button { Text = "Шрифт виджета…", Location = new Point(171, 130), Width = 154 };
            widgetFont.Click += (s, e) => ConfigureWidgetFont(dialog);
            var layoutPicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(105, 758), Width = 220, AccessibleName = "Раскладка виджета" };
            layoutPicker.Items.AddRange(new[] { "Вертикальная", "Показатели слева", "Показатели справа" });
            layoutPicker.SelectedIndex = layout;
            layoutPicker.SelectedIndexChanged += (s, e) => { layout = layoutPicker.SelectedIndex; Apply(); };
            var widthPicker = new NumericUpDown { Minimum = 50, Maximum = 200, Increment = 5, Value = widthPercent,
                Location = new Point(105, 787), Width = 60, AccessibleName = "Ширина в процентах" };
            var heightPicker = new NumericUpDown { Minimum = 50, Maximum = 200, Increment = 5, Value = heightPercent,
                Location = new Point(265, 787), Width = 60, AccessibleName = "Высота в процентах" };
            widthPicker.ValueChanged += (s, e) => { widthPercent = (int)widthPicker.Value; Apply(); };
            heightPicker.ValueChanged += (s, e) => { heightPercent = (int)heightPicker.Value; Apply(); };
            var voiceSettings = new Button { Text = "Голос и скорость…", Location = new Point(14, 540), Width = 145 };
            voiceSettings.Click += (s, e) => ConfigureVoice(dialog);
            var settingsScreenshot = new Button { Text = "Снимок настроек", Location = new Point(171, 540), Width = 154 };
            settingsScreenshot.Click += (s, e) => { if (CaptureSettings != null) CaptureSettings(); };
            elements.ItemCheck += (s, e) => {
                int bit = ElementBit(e.Index);
                visible = e.NewValue == CheckState.Checked ? visible | bit : visible & ~bit;
                Apply();
            };
            var reset = new Button { Text = "Сбросить настройки", Location = new Point(14, 566), Width = 145 };
            var targets = new TextBox { Text = PingTarget, Location = new Point(105, 598), Width = 220, MaxLength = 256 };
            var secondTarget = new TextBox { Text = SecondPingTarget ?? "", Location = new Point(105, 626), Width = 220,
                MaxLength = 256, AccessibleName = "Адрес второго пинга" };
            hints.SetToolTip(secondTarget, "Оставьте поле пустым, чтобы проверять шлюз Windows автоматически.");
            var sendCapture = new CheckBox { Text = "Отправлять снимок или видео после вставки",
                Checked = SendCaptureAfterPaste, Location = new Point(14, 655), AutoSize = true };
            hints.SetToolTip(sendCapture, "Нажимать Enter после вставки захвата PC Monitor в Codex или ChatGPT.");
            var widgetInScreenshots = new CheckBox { Text = "Показывать виджет на скриншотах",
                Checked = WidgetInScreenshots, Location = new Point(14, 681), AutoSize = true };
            var widgetInVideo = new CheckBox { Text = "Показывать виджет в видео",
                Checked = WidgetInVideo, Location = new Point(14, 705), AutoSize = true };
            var actionsDuringVideo = new CheckBox { Text = "Разрешать другие действия во время записи",
                Checked = ActionsDuringVideo, Location = new Point(14, 729), AutoSize = true };
            var vpnSettings = new Button { Text = "VPN и цвета…", Location = new Point(181, 566), Width = 144 };
            vpnSettings.Click += (s, e) => {
                using (var vpn = new Form { Text = "Настройки VPN", ClientSize = new Size(365, 186),
                    FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                    MinimizeBox = false, MaximizeBox = false })
                {
                    var exe = new TextBox { Text = selectedVpnExecutable ?? "", Bounds = new Rectangle(14, 33, 248, 24),
                        ReadOnly = true, AccessibleName = "Исполняемый файл VPN" };
                    var browse = new Button { Text = "Выбрать…", Bounds = new Rectangle(269, 32, 82, 25) };
                    browse.Click += (sender, args) => {
                        using (var picker = new OpenFileDialog { Filter = "VPN-клиент (*.exe)|*.exe", CheckFileExists = true })
                            if (picker.ShowDialog(vpn) == DialogResult.OK) exe.Text = picker.FileName;
                    };
                    var automatic = new Button { Text = "Amnezia по умолчанию", Bounds = new Rectangle(14, 62, 165, 25) };
                    var adapter = new TextBox { Text = selectedVpnAdapter, MaxLength = 256,
                        Bounds = new Rectangle(166, 94, 185, 24), AccessibleName = "Имя сетевого адаптера" };
                    automatic.Click += (sender, args) => { exe.Clear(); adapter.Text = "AmneziaVPN"; };
                    var colors = (Color[])selectedVpnColors.Clone();
                    string[] captions = { "Активен", "Отключён", "Неизвестно" };
                    for (int i = 0; i < colors.Length; i++)
                    {
                        int index = i;
                        var swatch = new Button { Text = captions[i], BackColor = colors[i], UseVisualStyleBackColor = false,
                            Bounds = new Rectangle(14 + i * 114, 126, 106, 23) };
                        swatch.Click += (sender, args) => {
                            using (var picker = new ColorDialog { Color = colors[index], FullOpen = true })
                                if (picker.ShowDialog(vpn) == DialogResult.OK)
                                    swatch.BackColor = colors[index] = picker.Color;
                        };
                        vpn.Controls.Add(swatch);
                    }
                    var ok = new Button { Text = "Готово", Bounds = new Rectangle(176, 156, 83, 24), DialogResult = DialogResult.OK };
                    var close = new Button { Text = "Отмена", Bounds = new Rectangle(268, 156, 83, 24), DialogResult = DialogResult.Cancel };
                    vpn.Controls.AddRange(new Control[] { exe, browse, automatic, adapter, ok, close,
                        new Label { Text = "VPN-клиент (пусто — AmneziaVPN)", Location = new Point(14, 12), AutoSize = true },
                        new Label { Text = "Имя адаптера Windows", Location = new Point(14, 97), AutoSize = true } });
                    vpn.AcceptButton = ok;
                    vpn.CancelButton = close;
                    if (vpn.ShowDialog(dialog) != DialogResult.OK) return;
                    selectedVpnExecutable = exe.Text;
                    selectedVpnAdapter = adapter.Text.Trim();
                    selectedVpnColors = colors;
                }
            };
            hints.SetToolTip(targets, "Адрес для замера слева на виджете.");
            targets.TextChanged += (s, e) => {
                if (NetworkTraffic.ValidTarget(targets.Text)) PingTarget = targets.Text.Trim();
            };
            hints.SetToolTip(reset, "Восстановить исходные настройки. Нажмите «Сохранить», чтобы применить сброс.");
            reset.Click += (s, e) => {
                design.SelectedIndex = 0;
                widgetFontFamily = null;
                widgetFontPoints = 8.25f;
                layoutPicker.SelectedIndex = 0;
                widthPicker.Value = heightPicker.Value = 100;
                adjustScale(DefaultScale - scale);
                Apply();
                adjust(DefaultOpacity - opacity);
                smaller.Checked = false;
                for (int i = 0; i < elements.Items.Count; i++)
                    elements.SetItemChecked(i, (DefaultVisible & ElementBit(i)) != 0);
                screenshotNotice.Checked = taskbar.Checked = true;
                sendCapture.Checked = true;
                widgetInScreenshots.Checked = widgetInVideo.Checked = actionsDuringVideo.Checked = true;
                formShape.SelectedIndex = iconPicker.SelectedIndex = 0;
                metricPicker.Checked = false;
                VoiceIndex = 0;
                VoiceSpeed = DefaultVoiceSpeed;
                VoiceVolume = DefaultVoiceVolume;
                KeepVoiceReady = false;
                targets.Text = DefaultPingTarget;
                secondTarget.Clear();
                VideoSystemAudio = VideoMicAudio = true;
                VideoMicrophoneGain = 12;
                SplitVideo = true;
                VideoPartMegabytes = 32;

                VideoMicrophone = VideoAudioOutput = null;
                selectedVpnExecutable = "";
                selectedVpnAdapter = "AmneziaVPN";
                selectedVpnColors = (Color[])DefaultVpnColors.Clone();
            };
            var videoAudio = new Button { Text = "Настройки записи видео…", Location = new Point(14, 818), Width = 160 };
            videoAudio.Click += (s, e) => ConfigureVideoAudio(dialog);
            const int footer = 366;
            var version = new LinkLabel { Text = LocalUpdate.VersionLabel, Location = new Point(14, footer + 4), AutoSize = true };
            version.LinkClicked += (s, e) => { if (Restart != null) LocalUpdate.Check(dialog, Restart); };
            var save = new Button { Text = "Сохранить", Location = new Point(124, footer), Width = 95 };
            var cancel = new Button { Text = "Отмена", Location = new Point(230, footer), Width = 95,
                DialogResult = DialogResult.Cancel };
            TabControl tabs = null;
            save.Click += (s, e) => {
                if (!NetworkTraffic.ValidTarget(targets.Text))
                {
                    MessageBox.Show(dialog, "Введите один внешний IP-адрес или доменное имя.", "Пинг");
                    tabs.SelectedIndex = 2;
                    targets.Focus();
                    return;
                }
                string second = secondTarget.Text.Trim();
                if (second.Length != 0 && !NetworkTraffic.ValidTarget(second))
                {
                    MessageBox.Show(dialog, "Введите IP-адрес или имя хоста без пути и порта. Пустое поле оставляет шлюз Windows.", "Второй пинг");
                    tabs.SelectedIndex = 2;
                    secondTarget.Focus();
                    return;
                }
                try
                {
                    int checkedVisibility = elements.CheckedIndices.Cast<int>()
                        .Aggregate(0, (mask, index) => mask | ElementBit(index));
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                    File.WriteAllLines(SettingsPath, new[] {
                        theme.ToString(), compact.ToString(), checkedVisibility.ToString(),
                        scale.ToString(), ScreenshotNoticeEnabled.ToString(), opacity.ToString(), TaskbarRevealEnabled.ToString(),
                        shape.ToString(), trayIcon.ToString(), metricIcons.ToString(),
                        VoiceIndex.ToString(), VoiceSpeed.ToString(), VoiceVolume.ToString(), "network-v1", PingTarget,
                        KeepVoiceReady.ToString(), "scroll-button-v1", "video-button-v1", sendCapture.Checked.ToString(),
                        widgetInScreenshots.Checked.ToString(), widgetInVideo.Checked.ToString(), actionsDuringVideo.Checked.ToString(), second,
                        selectedVpnExecutable ?? "", selectedVpnAdapter
                    }.Concat(selectedVpnColors.Select(color => color.ToArgb().ToString())).Concat(new[] {
                        widgetFontFamily ?? "", widgetFontPoints.ToString(CultureInfo.InvariantCulture),
                        widthPercent.ToString(), heightPercent.ToString(), layout.ToString(),
                        VideoSystemAudio.ToString(), VideoMicAudio.ToString(), VideoMicrophone ?? "", "traffic-arrows-v1", "vpn-icon-v1",
                        VideoAudioOutput ?? "", VideoMicrophoneGain.ToString(), SplitVideo.ToString(), VideoPartMegabytes.ToString()
                    }));
                    SendCaptureAfterPaste = sendCapture.Checked;
                    WidgetInScreenshots = widgetInScreenshots.Checked;
                    WidgetInVideo = widgetInVideo.Checked;
                    ActionsDuringVideo = actionsDuringVideo.Checked;
                    SecondPingTarget = second.Length == 0 ? null : second;
                    VpnExecutable = selectedVpnExecutable;
                    vpnAdapter = selectedVpnAdapter;
                    vpnColors = selectedVpnColors;
                    RefreshVpn();
                    VpnButton.Invalidate();
                    visible = checkedVisibility;
                    Apply();
                    monitor.Invalidate(true);
                    if (KeepVoiceReady != originalKeepVoiceReady) SileroVoice.SetKeepReady(KeepVoiceReady);
                    dialog.DialogResult = DialogResult.OK;
                }
                catch (Exception error) { MessageBox.Show(dialog, error.Message, "Настройки"); }
            };
            tabs = new TabControl { Bounds = new Rectangle(8, 8, 349, 350) };
            var appearancePage = new TabPage("Виджет");
            var elementsPage = new TabPage("Элементы");
            var toolsPage = new TabPage("Сеть и запись");
            tabs.TabPages.AddRange(new[] { appearancePage, elementsPage, toolsPage });

            Action<Control, Control, int, int> place = (page, control, x, y) => {
                control.Location = new Point(x, y);
                page.Controls.Add(control);
            };
            Action<Control, string, int, int> title = (page, text, x, y) =>
                place(page, new Label { Text = text, AutoSize = true }, x, y);

            title(appearancePage, "Оформление", 12, 12);
            place(appearancePage, design, 12, 33);
            place(appearancePage, preview, 180, 31);
            title(appearancePage, "Масштаб виджета", 12, 70);
            place(appearancePage, zoomMinus, 142, 67);
            place(appearancePage, zoomValue, 172, 70);
            place(appearancePage, zoomPlus, 220, 67);
            title(appearancePage, "Непрозрачность", 12, 103);
            place(appearancePage, minus, 142, 100);
            place(appearancePage, amount, 172, 103);
            place(appearancePage, plus, 220, 100);
            place(appearancePage, smaller, 12, 131);
            place(appearancePage, widgetFont, 174, 129);
            title(appearancePage, "Форма виджета", 12, 165);
            place(appearancePage, formShape, 142, 162);
            title(appearancePage, "Значок у часов", 12, 194);
            place(appearancePage, iconPicker, 142, 190);
            title(appearancePage, "Раскладка", 12, 224);
            place(appearancePage, layoutPicker, 106, 221);
            title(appearancePage, "Ширина, %", 12, 253);
            place(appearancePage, widthPicker, 106, 250);
            title(appearancePage, "Высота, %", 180, 253);
            place(appearancePage, heightPicker, 267, 250);
            place(appearancePage, taskbar, 12, 278);
            place(appearancePage, reset, 12, 300);

            title(elementsPage, "Показывать на мониторе", 12, 12);
            elements.Height = 241;
            place(elementsPage, elements, 12, 36);
            place(elementsPage, metricPicker, 12, 287);

            title(toolsPage, "Адрес пинга", 12, 16);
            place(toolsPage, targets, 106, 13);
            title(toolsPage, "Второй пинг", 12, 44);
            place(toolsPage, secondTarget, 106, 41);
            place(toolsPage, vpnSettings, 12, 72);
            place(toolsPage, screenshotNotice, 12, 107);
            place(toolsPage, widgetInScreenshots, 12, 131);
            place(toolsPage, widgetInVideo, 12, 155);
            place(toolsPage, actionsDuringVideo, 12, 179);
            place(toolsPage, sendCapture, 12, 203);
            place(toolsPage, voiceSettings, 12, 232);
            place(toolsPage, videoAudio, 164, 232);
            place(toolsPage, settingsScreenshot, 12, 263);
#if PERSONAL_CURSOR_WFP
            title(toolsPage, "Защита Cursor через AmneziaVPN\r\nПроверка фильтров WFP ещё не подключена.", 12, 290);
#endif
            dialog.Controls.AddRange(new Control[] { tabs, version, save, cancel });
            dialog.AcceptButton = save;
            dialog.CancelButton = cancel;
            if (SettingsWheel.Show(dialog) != DialogResult.OK && !monitor.IsDisposed)
            {
                theme = originalTheme;
                scale = originalScale;
                widgetFontFamily = originalFontFamily;
                widgetFontPoints = originalFontPoints;
                widthPercent = originalWidth;
                heightPercent = originalHeight;
                layout = originalLayout;
                opacity = originalOpacity;
                visible = originalVisible;
                compact = originalCompact;
                shape = originalShape;
                metricIcons = originalMetricIcons;
                VoiceIndex = originalVoice;
                VoiceSpeed = originalSpeed;
                VoiceVolume = originalVolume;
                KeepVoiceReady = originalKeepVoiceReady;
                PingTarget = originalPingTarget;
                VideoSystemAudio = originalSystemAudio;
                VideoMicAudio = originalMicAudio;
                VideoMicrophone = originalMicrophone;
                VideoAudioOutput = originalOutput;
                VideoMicrophoneGain = originalMicrophoneGain;
                SplitVideo = originalSplitVideo;
                VideoPartMegabytes = originalPartLimit;
                SetTrayIcon(originalTrayIcon);
                ScreenshotNoticeEnabled = originalNotice;
                SetTaskbarReveal(originalTaskbar);
                ApplyOpacity();
                Apply();
                monitor.Location = originalPosition;
            }
        }
    }

    sealed class SettingsWheel : IMessageFilter
    {
        const int MouseWheel = 0x020A;
        readonly Form settings;

        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        SettingsWheel(Form settings) { this.settings = settings; }

        internal static DialogResult Show(Form settings, IWin32Window owner = null)
        {
            var filter = new SettingsWheel(settings);
            Application.AddMessageFilter(filter);
            try { return settings.ShowDialog(owner); }
            finally { Application.RemoveMessageFilter(filter); }
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (message.Msg != MouseWheel || Form.ActiveForm != settings) return false;
            Control target = ValueControl(Control.FromChildHandle(message.HWnd));
            Control hovered = ValueControl(Control.FromChildHandle(WindowFromPoint(Cursor.Position)));
            var targetList = target as ComboBox;
            var hoveredList = hovered as ComboBox;
            if ((targetList != null && targetList.DroppedDown) || (hoveredList != null && hoveredList.DroppedDown))
                return false;
            if (target == null && hovered == null) return false;
            if (settings.AutoScroll)
                SendMessage(settings.Handle, message.Msg, message.WParam, message.LParam);
            return true;
        }

        Control ValueControl(Control control)
        {
            if (control == null || control.FindForm() != settings) return null;
            while (control != settings)
            {
                if (control is ComboBox || control is NumericUpDown || control is TrackBar) return control;
                control = control.Parent;
            }
            return null;
        }
    }

    static ComboBox AudioDevicePicker(bool microphone, string selectedId, int y, out bool enumerationFailed)
    {
        var devices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
            Bounds = new Rectangle(14, y, 337, 25), AccessibleName = microphone ? "Устройство микрофона" : "Устройство воспроизведения",
            DisplayMember = "Value" };
        var choices = new List<KeyValuePair<string, string>> {
            new KeyValuePair<string, string>("", microphone ? "Микрофон по умолчанию в Windows" : "Выход по умолчанию в Windows")
        };
        enumerationFailed = false;
        try { choices.AddRange(VideoAudio.Devices(microphone)); }
        catch (Exception) { enumerationFailed = true; }
        int selected = choices.FindIndex(item => item.Key == (selectedId ?? ""));
        if (selected < 0)
        {
            selected = choices.Count;
            choices.Add(new KeyValuePair<string, string>(selectedId, "Ранее выбранное устройство недоступно"));
        }
        devices.Items.AddRange(choices.Cast<object>().ToArray());
        devices.SelectedIndex = selected;
        return devices;
    }

    void ConfigureVideoAudio(Form owner)
    {
        using (var dialog = new Form { Text = "Настройки записи видео", ClientSize = new Size(365, 294),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false })
        {
            var system = new CheckBox { Text = "Звук компьютера", Location = new Point(14, 12),
                Checked = VideoSystemAudio, AutoSize = true };
            var mic = new CheckBox { Text = "Микрофон", Location = new Point(14, 75),
                Checked = VideoMicAudio, AutoSize = true };
            bool outputError, microphoneError;
            var output = AudioDevicePicker(false, VideoAudioOutput, 39, out outputError);
            var devices = AudioDevicePicker(true, VideoMicrophone, 102, out microphoneError);
            var gain = new NumericUpDown { Minimum = -12, Maximum = 24, Increment = 3,
                Value = VideoMicrophoneGain, Bounds = new Rectangle(166, 137, 64, 24),
                AccessibleName = "Усиление микрофона в дБ" };
            Action updateControls = () => { output.Enabled = system.Checked; devices.Enabled = gain.Enabled = mic.Checked; };
            system.CheckedChanged += (s, e) => updateControls();
            mic.CheckedChanged += (s, e) => updateControls();
            updateControls();
            var split = new CheckBox { Text = "Делить запись на части", Location = new Point(14, 201),
                Checked = SplitVideo, AutoSize = true };
            int part = VideoPartMegabytes;
            var smallerPart = new RepeatButton { Text = "−", Bounds = new Rectangle(211, 199, 25, 25),
                AccessibleName = "Уменьшить лимит записи" };
            var partLabel = new Label { Text = part + " МБ", Bounds = new Rectangle(240, 202, 76, 19),
                TextAlign = ContentAlignment.MiddleCenter };
            var largerPart = new RepeatButton { Text = "+", Bounds = new Rectangle(323, 199, 25, 25),
                AccessibleName = "Увеличить лимит записи" };
            Action<int> adjust = change => {
                part = Math.Max(4, Math.Min(512, part + change));
                partLabel.Text = part + " МБ";
            };
            smallerPart.Click += (s, e) => adjust(-1);
            largerPart.Click += (s, e) => adjust(1);
            Action enableLimit = () => smallerPart.Enabled = largerPart.Enabled = split.Checked;
            split.CheckedChanged += (s, e) => enableLimit();
            enableLimit();
            var ok = new Button { Text = "Готово", Bounds = new Rectangle(174, 255, 82, 27), DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Отмена", Bounds = new Rectangle(269, 255, 82, 27), DialogResult = DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[] { system, output, mic, devices, gain, split, smallerPart, partLabel, largerPart, ok, cancel,
                new Label { Text = "Усиление микрофона, дБ", Location = new Point(14, 141), AutoSize = true } });
            if (outputError || microphoneError)
                dialog.Controls.Add(new Label { Text = "Не удалось получить список устройств. Проверьте звук в Windows.",
                    Location = new Point(14, 167), Width = 337, Height = 22 });
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            if (SettingsWheel.Show(dialog, owner) != DialogResult.OK) return;
            VideoSystemAudio = system.Checked;
            VideoMicAudio = mic.Checked;
            VideoMicrophone = ((KeyValuePair<string, string>)devices.SelectedItem).Key;
            VideoAudioOutput = ((KeyValuePair<string, string>)output.SelectedItem).Key;
            VideoMicrophoneGain = (int)gain.Value;
            SplitVideo = split.Checked;
            VideoPartMegabytes = part;
        }
    }

    void ConfigureWidgetFont(Form owner)
    {
        string previousFamily = widgetFontFamily;
        float previousPoints = widgetFontPoints;
        using (var dialog = new Form { Text = "Шрифт виджета", ClientSize = new Size(365, 136),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false })
        {
            var family = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                Bounds = new Rectangle(106, 13, 245, 24), AccessibleName = "Гарнитура" };
            var names = new List<string>();
            foreach (FontFamily item in FontFamily.Families)
                using (item)
                    if (item.IsStyleAvailable(FontStyle.Regular) && !item.Name.StartsWith("@", StringComparison.Ordinal))
                        names.Add(item.Name);
            string defaultFamily = monitor.Font.FontFamily.Name;
            family.Items.AddRange(names.Concat(new[] { defaultFamily }).Distinct()
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray());
            family.SelectedItem = previousFamily ?? defaultFamily;
            if (family.SelectedIndex < 0) family.SelectedItem = defaultFamily;
            var size = new NumericUpDown { Minimum = 6, Maximum = 24, DecimalPlaces = 2,
                Increment = 0.25m, Value = (decimal)previousPoints, Bounds = new Rectangle(106, 49, 80, 24),
                AccessibleName = "Размер шрифта в пунктах" };
            Action preview = () => {
                string selected = (string)family.SelectedItem;
                widgetFontFamily = selected == defaultFamily ? null : selected;
                widgetFontPoints = (float)size.Value;
                Apply();
            };
            family.SelectedIndexChanged += (s, e) => preview();
            size.ValueChanged += (s, e) => preview();
            size.TextChanged += (s, e) => {
                decimal typed;
                if (decimal.TryParse(size.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out typed) &&
                    typed >= size.Minimum && typed <= size.Maximum)
                {
                    widgetFontPoints = (float)typed;
                    Apply();
                }
            };
            var resetFont = new Button { Text = "По умолчанию", Bounds = new Rectangle(14, 93, 125, 29) };
            resetFont.Click += (s, e) => {
                family.SelectedItem = defaultFamily;
                size.Value = 8.25m;
                preview();
            };
            var ok = new Button { Text = "Готово", Bounds = new Rectangle(174, 93, 82, 29),
                DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Отмена", Bounds = new Rectangle(269, 93, 82, 29),
                DialogResult = DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[] { family, size, resetFont, ok, cancel,
                new Label { Text = "Гарнитура", Location = new Point(14, 16), AutoSize = true },
                new Label { Text = "Размер, пт", Location = new Point(14, 52), AutoSize = true } });
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            if (SettingsWheel.Show(dialog, owner) == DialogResult.OK) preview();
            else
            {
                widgetFontFamily = previousFamily;
                widgetFontPoints = previousPoints;
                Apply();
            }
        }
    }

    void ConfigureVoice(Form owner)
    {
        using (var dialog = new Form {
            Text = "Голос переводчика", ClientSize = new Size(360, 270), TopMost = true,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false
        })
        {
            var voice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(121, 12), Width = 220 };
            voice.Items.AddRange(SileroVoice.Names);
            voice.SelectedIndex = VoiceIndex;
            var speed = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(121, 46), Width = 220 };
            speed.Items.AddRange(new[] { "Очень медленно", "Медленно", "Обычная", "Быстро", "Очень быстро" });
            speed.SelectedIndex = VoiceSpeed;
            var volume = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 25,
                Value = VoiceVolume, Location = new Point(115, 77), Width = 180 };
            var volumeLabel = new Label { Text = VoiceVolume + "%", Location = new Point(300, 85), AutoSize = true };
            volume.ValueChanged += (s, e) => volumeLabel.Text = volume.Value + "%";
            var sample = new Button { Text = "Проверить голос", Location = new Point(12, 125), Width = 150 };
            sample.Click += (s, e) => {
                if (PreviewVoice != null) PreviewVoice(dialog, voice.SelectedIndex, speed.SelectedIndex, volume.Value);
            };
            var import = new Button { Text = "Модель из файла…", Location = new Point(12, 160), Width = 150 };
            import.Click += async (s, e) => {
                try { await SileroVoice.Import(dialog); }
                catch (Exception error) { if (!dialog.IsDisposed) MessageBox.Show(dialog, error.Message, "Голос"); }
            };
            var export = new Button { Text = "Сохранить копию модели…", Location = new Point(172, 160), Width = 172 };
            export.Click += (s, e) => {
                try { SileroVoice.Export(dialog); }
                catch (Exception error) { MessageBox.Show(dialog, error.Message, "Голос"); }
            };
            var accept = new Button { Text = "Применить", DialogResult = DialogResult.OK,
                Location = new Point(146, 229), Width = 95 };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel,
                Location = new Point(249, 229), Width = 95 };
            var ready = new CheckBox { Text = "Держать голос готовым (занимает память)", Checked = KeepVoiceReady,
                Location = new Point(12, 193), AutoSize = true };
            dialog.Controls.AddRange(new Control[] {
                new Label { Text = "Голос", Location = new Point(12, 15), AutoSize = true }, voice,
                new Label { Text = "Скорость", Location = new Point(12, 49), AutoSize = true }, speed,
                new Label { Text = "Громкость", Location = new Point(12, 85), AutoSize = true }, volume, volumeLabel,
                sample, import, export, ready, accept, cancel
            });
            dialog.AcceptButton = accept;
            dialog.CancelButton = cancel;
            dialog.Shown += (s, e) => SileroVoice.WarmIfReady();
            if (SettingsWheel.Show(dialog, owner) == DialogResult.OK)
            {
                VoiceIndex = voice.SelectedIndex;
                VoiceSpeed = speed.SelectedIndex;
                VoiceVolume = volume.Value;
                KeepVoiceReady = ready.Checked;
            }
        }
    }

    void SetTrayIcon(int index)
    {
        if (trayIcon == index) return;
        trayIcon = index;
        if (TrayIconChanged != null) TrayIconChanged(index);
    }

    void SetTaskbarReveal(bool enabled)
    {
        if (TaskbarRevealEnabled == enabled) return;
        TaskbarRevealEnabled = enabled;
        if (TaskbarRevealChanged != null) TaskbarRevealChanged(enabled);
    }

    // Label.OnTextChanged calls AdjustSize even when AutoSize is false. While the UI
    // thread is temporarily per-monitor aware, that writes the logical size as physical
    // pixels and the numbers shrink. Layout changes happen in the unaware context.
    sealed class MetricTextGuard : NativeWindow
    {
        readonly Control control;

        internal MetricTextGuard(Control control)
        {
            this.control = control;
            control.HandleCreated += (s, e) => Attach();
            control.HandleDestroyed += (s, e) => { if (Handle != IntPtr.Zero) ReleaseHandle(); };
            if (control.IsHandleCreated) Attach();
        }

        void Attach()
        {
            if (Handle != IntPtr.Zero) ReleaseHandle();
            if (control.IsHandleCreated) AssignHandle(control.Handle);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WindowPosition
        {
            internal IntPtr Window, After;
            internal int X, Y, Width, Height;
            internal uint Flags;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0046 && !WidgetUiCoordinates.AllowMove &&
                (WidgetUiCoordinates.Holds > 0 || !WidgetUiCoordinates.ThreadIsUnaware))
            {
                var position = (WindowPosition)Marshal.PtrToStructure(message.LParam, typeof(WindowPosition));
                position.Flags |= 0x0001; // SWP_NOSIZE
                Marshal.StructureToPtr(position, message.LParam, false);
            }
            base.WndProc(ref message);
        }
    }
}
