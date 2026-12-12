using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class MonitorAppearance
{
    static readonly string SettingsPath = Path.Combine(LocalTranslation.Settings, "appearance-v1.txt");
    const int DefaultScale = 100, DefaultOpacity = 87, DefaultVisible = 0x3FFF;
    const int DefaultVoiceSpeed = 2, DefaultVoiceVolume = 100;
    static readonly string[] Names = { "Графит", "Полночь", "Лес", "Янтарь", "Слива" };
    static readonly int[] Scales = { 75, 85, 100, 125, 150 };
    static readonly string[] Shapes = { "Прямые углы", "Закруглённые углы", "Скошенные углы" };
    static readonly Color[] Backgrounds = {
        Color.FromArgb(22, 27, 38), Color.FromArgb(10, 28, 54),
        Color.FromArgb(17, 43, 36), Color.FromArgb(47, 33, 22), Color.FromArgb(43, 25, 52)
    };
    static readonly Color[] Accents = {
        Color.WhiteSmoke, Color.LightSkyBlue, Color.PaleGreen, Color.PeachPuff, Color.Plum
    };
    readonly Form monitor;
    readonly Label[] rows;
    internal Label PingLabel { get; private set; }
    internal Label GatewayPingLabel { get; private set; }
    internal const string DefaultPingTarget = "77.88.8.8";
    internal string PingTarget { get; private set; }
    readonly TranslatorButton[] buttons;
    readonly Dictionary<float, Font> fonts = new Dictionary<float, Font>();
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

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);

    internal MonitorAppearance(Form monitor)
    {
        this.monitor = monitor;
        ScreenshotNoticeEnabled = true;
        TaskbarRevealEnabled = true;
        VoiceSpeed = DefaultVoiceSpeed;
        VoiceVolume = DefaultVoiceVolume;
        PingTarget = DefaultPingTarget;
        rows = monitor.Controls.OfType<Label>().OrderBy(label => label.Top).ThenBy(label => label.Left).ToArray();
        buttons = monitor.Controls.OfType<TranslatorButton>().ToArray();
        PingLabel = new Label { Text = "—", TextAlign = ContentAlignment.MiddleCenter,
            ContextMenuStrip = monitor.ContextMenuStrip };
        monitor.Controls.Add(PingLabel);
        GatewayPingLabel = new Label { Text = "—", TextAlign = ContentAlignment.MiddleCenter,
            ContextMenuStrip = monitor.ContextMenuStrip };
        monitor.Controls.Add(GatewayPingLabel);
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
                        visible = (value & 0x3FFF) | (settings.Length < 14 ? 0x600 : 0) |
                            (settings.Length < 17 ? 0x1000 : 0) | (settings.Length < 18 ? 0x2000 : 0);
                    if (settings.Length >= 4 && int.TryParse(settings[3], out value) && Scales.Contains(value))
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
            label.Paint += (s, e) => {
                if (metricIcons) MetricArtwork.Draw(e.Graphics, label.ClientRectangle, metric, Accents[theme]);
                else TextRenderer.DrawText(e.Graphics, label.AccessibleName, label.Font,
                    label.ClientRectangle, label.ForeColor, TextFormatFlags.NoPadding |
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
        }
        foreach (ToolStripItem item in monitor.ContextMenuStrip.Items.Cast<ToolStripItem>()
            .Where(item => item.Text.StartsWith("Непрозрачность (", StringComparison.Ordinal) ||
                item.Text.StartsWith("Непрозрачность ", StringComparison.Ordinal)).ToArray())
        {
            monitor.ContextMenuStrip.Items.Remove(item);
            item.Dispose();
        }
        monitor.Opacity = opacity / 100.0;
        Apply();
    }

    internal static string RestorePingTarget(string setting)
    {
        if (string.IsNullOrWhiteSpace(setting)) return DefaultPingTarget;
        var legacy = setting.Split(',').Select(item => item.Trim()).ToArray();
        if (legacy.Length == 2 && legacy[0] == "1.1.1.1" && legacy[1] == "8.8.8.8")
            return DefaultPingTarget;
        return legacy.FirstOrDefault(NetworkTraffic.ValidTarget) ?? DefaultPingTarget;
    }

    int Pixels(int value) { return (value * scale + 50) / 100; }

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

    void ApplyShape()
    {
        if (!monitor.IsHandleCreated || desiredSize.IsEmpty) return;
        using (new WidgetUiCoordinates())
        {
            Size size = monitor.Size;
            if (regionSize == size && regionShape == shape) return;
            monitor.Region = ShapeRegion(size, shape, Pixels(shape == 1 ? 8 : 5));
            regionSize = size;
            regionShape = shape;
        }
    }

    void ApplySize()
    {
        if (monitor.IsDisposed) return;
        if (monitor.ClientSize != desiredSize)
        {
            using (new WidgetUiCoordinates())
            {
                if (monitor.IsHandleCreated)
                    SetWindowPos(monitor.Handle, IntPtr.Zero, 0, 0, desiredSize.Width, desiredSize.Height, 0x16);
                else monitor.ClientSize = desiredSize;
            }
        }
        ApplyShape();
    }

    void Apply()
    {
        monitor.SuspendLayout();
        try
        {
            monitor.BackColor = Backgrounds[theme];
            float fontSize = (compact ? 9f : 11f) * scale / 100f;
            Font scaledFont = GetFont(fontSize);
            Font valueFont = GetFont((compact ? 11f : 12f) * scale / 100f);
            int height = compact ? 14 : 18;
            int y = compact ? 1 : 2;
            bool down = (visible & 0x200) != 0, up = (visible & 0x400) != 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Label label = rows[i];
                int row = i / 2;
                bool name = i % 2 == 0;
                bool showRow = (visible & (1 << (row < 4 ? row : row + 5))) != 0;
                label.Visible = showRow && !(compact && row >= 4 && name);
                int left = Pixels(name ? 2 : 29);
                int right = Pixels(name ? 29 : 63);
                if (row >= 4)
                {
                    int column = row == 5 && (down || compact) ? 34 : 2;
                    left = Pixels(name || compact ? column : column + 8);
                    right = Pixels(name ? column + 8 : row == 4 && (up || compact) ? 32 : 63);
                }
                label.SetBounds(left, Pixels(y), right - left, Pixels(height));
                label.Font = name ? scaledFont : valueFont;
                if (name)
                {
                    label.ForeColor = row == 4 ? Color.LightSkyBlue :
                        row == 5 ? Color.Plum : Accents[theme];
                    label.Invalidate();
                }
                if (i % 2 == 1 && row < 4 && showRow) y += height;
            }
            if (down || up) y += height;
            bool ping = (visible & 0x800) != 0;
            PingLabel.Visible = ping;
            PingLabel.Font = scaledFont;
            PingLabel.ForeColor = Accents[theme];
            PingLabel.SetBounds(Pixels(1), Pixels(y), Pixels(31), Pixels(height));
            GatewayPingLabel.Visible = ping;
            GatewayPingLabel.Font = scaledFont;
            GatewayPingLabel.ForeColor = Accents[theme];
            GatewayPingLabel.SetBounds(Pixels(33), Pixels(y), Pixels(31), Pixels(height));
            if (ping) y += height;
            y += compact ? 0 : 1;
            const int widgetWidth = 65;
            int buttonHeight = compact ? 19 : 22;
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Visible = (visible & ButtonBit(i)) != 0;
            }
            foreach (var group in new[] { 0, 1, 2, 3, 6, 5, 4 }
                .Where(i => (visible & ButtonBit(i)) != 0).GroupBy(i => i < 3))
            {
                var row = group.ToArray();
                for (int column = 0; column < row.Length; column++)
                {
                    int left = Pixels(1 + column * (widgetWidth - 2) / row.Length);
                    int right = Pixels(1 + (column + 1) * (widgetWidth - 2) / row.Length);
                    var button = buttons[row[column]];
                    button.SetBounds(left, Pixels(y), right - left, Pixels(buttonHeight));
                    button.ForeColor = Accents[theme];
                    button.Invalidate();
                }
                y += buttonHeight;
            }
            desiredSize = new Size(Pixels(widgetWidth), Pixels(Math.Max(18, y + (compact ? 0 : 1))));
            ApplySize();
        }
        finally { monitor.ResumeLayout(false); }
    }

    static int ButtonBit(int index) { return 1 << (index >= 5 ? index + 7 : index + 4); }

    Font GetFont(float size)
    {
        Font font;
        // Controls can retain an equal Font instance, so keep these alive with the form.
        if (!fonts.TryGetValue(size, out font))
        {
            font = new Font(monitor.Font.FontFamily, size, GraphicsUnit.Pixel);
            fonts.Add(size, font);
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
        using (var dialog = new Form {
            Text = "Настройки PC Monitor", ClientSize = new Size(345,
                Math.Min(630, Math.Max(220, Screen.FromControl(monitor).WorkingArea.Height - 55))),
            AutoScaleMode = AutoScaleMode.None, AutoScroll = true, TopMost = true,
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, Font = new Font("Segoe UI", 13, GraphicsUnit.Pixel)
        })
        using (var hints = new ToolTip { AutoPopDelay = WidgetHints.VisibleMilliseconds })
        {
            var design = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(14, 33), Width = 155 };
            design.Items.AddRange(Names);
            design.SelectedIndex = theme;
            var preview = new Label { Location = new Point(185, 29), Size = new Size(140, 27),
                Text = "CPU 16%", TextAlign = ContentAlignment.MiddleCenter };
            EventHandler previewTheme = (s, e) => {
                preview.BackColor = Backgrounds[design.SelectedIndex];
                preview.ForeColor = Accents[design.SelectedIndex];
                theme = design.SelectedIndex;
                Apply();
            };
            design.SelectedIndexChanged += previewTheme;
            previewTheme(null, null);
            var zoom = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(142, 67), Width = 84 };
            zoom.Items.AddRange(Scales.Select(value => (object)(value + "%")).ToArray());
            zoom.SelectedIndex = Array.IndexOf(Scales, scale);
            var minus = new RepeatButton { Text = "−", Location = new Point(142, 100), Width = 25 };
            var amount = new Label { Location = new Point(172, 103), Width = 45,
                Text = opacity + "%", TextAlign = ContentAlignment.MiddleCenter };
            var plus = new RepeatButton { Text = "+", Location = new Point(220, 100), Width = 25 };
            Action<int> adjust = change => {
                opacity = Math.Max(25, Math.Min(100, opacity + change));
                amount.Text = opacity + "%";
                monitor.Opacity = opacity / 100.0;
            };
            minus.Click += (s, e) => adjust(-5);
            plus.Click += (s, e) => adjust(5);
            var smaller = new CheckBox { Text = "Ещё компактнее", Checked = compact,
                Location = new Point(14, 132), AutoSize = true };
            var elements = new CheckedListBox { Location = new Point(14, 183), Size = new Size(311, 205),
                CheckOnClick = true };
            foreach (string name in new[] { "CPU", "RAM", "DSK", "GPU" }.Concat(buttons.Take(5).Select(button => button.AccessibleName))
                .Concat(new[] { "↓ Входящая скорость сети", "↑ Исходящая скорость сети", "Пинг", buttons[5].AccessibleName, buttons[6].AccessibleName }))
                elements.Items.Add(name, (visible & (1 << elements.Items.Count)) != 0);
            var screenshotNotice = new CheckBox { Text = "Подсказка после скриншота", Checked = ScreenshotNoticeEnabled,
                Location = new Point(14, 403), AutoSize = true };
            var taskbar = new CheckBox { Text = "Поднимать панель задач у края экрана", Checked = TaskbarRevealEnabled,
                Location = new Point(14, 428), AutoSize = true };
            hints.SetToolTip(taskbar, "Если панель задач перекрыта, задержите указатель у её края экрана.\r\n" +
                "PC Monitor поднимет панель поверх окон. Без галочки действует обычное поведение Windows.");
            zoom.SelectedIndexChanged += (s, e) => { scale = Scales[zoom.SelectedIndex]; Apply(); };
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
            var voiceSettings = new Button { Text = "Голос и скорость…", Location = new Point(14, 540), Width = 145 };
            voiceSettings.Click += (s, e) => ConfigureVoice(dialog);
            var settingsScreenshot = new Button { Text = "Снимок настроек", Location = new Point(171, 540), Width = 154 };
            settingsScreenshot.Click += (s, e) => { if (CaptureSettings != null) CaptureSettings(); };
            elements.ItemCheck += (s, e) => {
                int bit = 1 << e.Index;
                visible = e.NewValue == CheckState.Checked ? visible | bit : visible & ~bit;
                Apply();
            };
            var reset = new Button { Text = "Сбросить настройки", Location = new Point(14, 566), Width = 145 };
            var targets = new TextBox { Text = PingTarget, Location = new Point(105, 598), Width = 220, MaxLength = 256 };
            hints.SetToolTip(targets, "Слева — внешний адрес. Справа — автоматически найденный шлюз Windows.");
            targets.TextChanged += (s, e) => {
                if (NetworkTraffic.ValidTarget(targets.Text)) PingTarget = targets.Text.Trim();
            };
            hints.SetToolTip(reset, "Восстановить исходные настройки. Нажмите «Сохранить», чтобы применить сброс.");
            reset.Click += (s, e) => {
                design.SelectedIndex = 0;
                zoom.SelectedIndex = Array.IndexOf(Scales, DefaultScale);
                adjust(DefaultOpacity - opacity);
                smaller.Checked = false;
                for (int i = 0; i < elements.Items.Count; i++)
                    elements.SetItemChecked(i, (DefaultVisible & (1 << i)) != 0);
                screenshotNotice.Checked = taskbar.Checked = true;
                formShape.SelectedIndex = iconPicker.SelectedIndex = 0;
                metricPicker.Checked = false;
                VoiceIndex = 0;
                VoiceSpeed = DefaultVoiceSpeed;
                VoiceVolume = DefaultVoiceVolume;
                KeepVoiceReady = false;
                targets.Text = DefaultPingTarget;
            };
            var version = new LinkLabel { Text = LocalUpdate.VersionLabel, Location = new Point(14, 633), AutoSize = true };
            version.LinkClicked += (s, e) => { if (Restart != null) LocalUpdate.Check(dialog, Restart); };
            var save = new Button { Text = "Сохранить", Location = new Point(124, 629), Width = 95 };
            var cancel = new Button { Text = "Отмена", Location = new Point(230, 629), Width = 95,
                DialogResult = DialogResult.Cancel };
            save.Click += (s, e) => {
                if (!NetworkTraffic.ValidTarget(targets.Text))
                {
                    MessageBox.Show(dialog, "Введите один внешний IP-адрес или доменное имя.", "Пинг");
                    targets.Focus();
                    return;
                }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                    File.WriteAllLines(SettingsPath, new[] {
                        theme.ToString(), compact.ToString(), visible.ToString(),
                        scale.ToString(), ScreenshotNoticeEnabled.ToString(), opacity.ToString(), TaskbarRevealEnabled.ToString(),
                        shape.ToString(), trayIcon.ToString(), metricIcons.ToString(),
                        VoiceIndex.ToString(), VoiceSpeed.ToString(), VoiceVolume.ToString(), "network-v1", PingTarget,
                        KeepVoiceReady.ToString(), "scroll-button-v1", "video-button-v1"
                    });
                    if (KeepVoiceReady != originalKeepVoiceReady) SileroVoice.SetKeepReady(KeepVoiceReady);
                    dialog.DialogResult = DialogResult.OK;
                }
                catch (Exception error) { MessageBox.Show(dialog, error.Message, "Настройки"); }
            };
            dialog.Controls.AddRange(new Control[] {
                new Label { Text = "Оформление", Location = new Point(14, 12), AutoSize = true },
                design, preview, zoom, smaller,
                new Label { Text = "Масштаб виджета", Location = new Point(14, 70), AutoSize = true },
                new Label { Text = "Непрозрачность", Location = new Point(14, 103), AutoSize = true },
                minus, amount, plus,
                new Label { Text = "Показывать на мониторе", Location = new Point(14, 162), AutoSize = true },
                elements, screenshotNotice, taskbar,
                new Label { Text = "Форма виджета", Location = new Point(14, 457), AutoSize = true }, formShape,
                new Label { Text = "Значок у часов", Location = new Point(14, 488), AutoSize = true }, iconPicker,
                metricPicker, voiceSettings, settingsScreenshot, reset, targets,
                new Label { Text = "Адрес пинга", Location = new Point(14, 601), AutoSize = true }, version, save, cancel
            });
            dialog.AcceptButton = save;
            dialog.CancelButton = cancel;
            if (dialog.ShowDialog() != DialogResult.OK && !monitor.IsDisposed)
            {
                theme = originalTheme;
                scale = originalScale;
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
                SetTrayIcon(originalTrayIcon);
                ScreenshotNoticeEnabled = originalNotice;
                SetTaskbarReveal(originalTaskbar);
                monitor.Opacity = opacity / 100.0;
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
            if (dialog.ShowDialog(owner) == DialogResult.OK)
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
}
