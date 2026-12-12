using System;
using System.Drawing;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using Thread = System.Threading.Thread;
using ApartmentState = System.Threading.ApartmentState;
using System.Threading.Tasks;
using System.Windows.Forms;


public sealed class ScreenTranslator : NativeWindow
{
    const int HotkeyBase = 430;
    const int ScreenshotMode = 3, ScrollScreenshotMode = 4, HeldScrollScreenshotMode = 5;
    const string HeldScrollLabel = "Длинный снимок колёсиком";
    static readonly string HotkeyFile = Path.Combine(LocalTranslation.Settings, "hotkeys-v1.txt");
    static readonly string[] Actions = { "Активное окно", "Область экрана", "Озвучить выделенный текст или перевод",
        "Скриншот области", "Вставить" };
    readonly Form monitor;
    readonly MonitorAppearance appearance;
    readonly MonitorPosition position;
    readonly WidgetHints hints;
    readonly string screenshotFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        "PC Monitor Compact");
    readonly string videoFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        "PC Monitor Compact");
    readonly Action<string> copyScreenshot = ScreenshotClipboard.Copy;
    readonly uint ownProcess = (uint)Process.GetCurrentProcess().Id;
    Keys[] hotkeys = { Keys.Alt | Keys.T, Keys.Alt | Keys.R, Keys.Alt | Keys.S,
        Keys.Alt | Keys.Shift | Keys.R, Keys.Alt | Keys.Shift | Keys.V };
    string lastTranslation;
    string lastCapturedMedia;
    bool busy;
    readonly WidgetGeometryTrace geometryTrace;
    bool videoOperation;
    readonly TranslatorButton[] actionButtons = new TranslatorButton[7];
    RegionVideo activeRecording;
    bool speaking;
    bool readingSelection;
    int stableWidget;
    Rectangle heldBounds;
    bool restoringHold;
    bool shortcutsActive;
    IntPtr targetWindow;
    IntPtr pasteTarget;
    IntPtr foregroundHook;
    WinEventCallback foregroundChanged;
    TranslationResult output;
    int translationRequest;
    TranslationOverlay overlay;
    ScreenshotNotice notice;

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);
    [StructLayout(LayoutKind.Sequential)]
    struct LastInputInfo { internal uint Size, Time; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, System.Text.StringBuilder buffer, int length);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    delegate void WinEventCallback(IntPtr hook, uint message, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr library,
        WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect bounds);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out CaptureCoordinates.NativeRect bounds, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetWindowInt(IntPtr window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

    static System.Reflection.Assembly ResolveAudioLibrary(object sender, ResolveEventArgs args)
    {
        if (new System.Reflection.AssemblyName(args.Name).Name != "NAudio") return null;
        using (var stream = typeof(ScreenTranslator).Assembly.GetManifestResourceStream("NAudio.dll"))
        using (var data = new MemoryStream())
        {
            stream.CopyTo(data);
            return System.Reflection.Assembly.Load(data.ToArray());
        }
    }

    public static void Install(Form monitor)
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveAudioLibrary;
        FirstRunSetup.Ensure();
        using (new WidgetUiCoordinates())
            if (!SingleMonitorInstance.Start(monitor, () => new ScreenTranslator(monitor)))
                Environment.Exit(0);
    }

    ScreenTranslator(Form monitor)
    {
        this.monitor = monitor;
        WidgetUiCoordinates.UiThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
        monitor.TopMost = true;
        LoadHotkeys();
        int top = monitor.ClientSize.Height;
        monitor.ClientSize = new Size(monitor.ClientSize.Width, top + 45);
        var actions = new ToolStripMenuItem("Перевод с экрана");
        actions.DropDownItems.Add("Активное окно", null, (s, e) => Capture(0));
        actions.DropDownItems.Add("Область экрана", null, (s, e) => Capture(1));
        actions.DropDownItems.Add("Весь экран", null, (s, e) => Capture(2));
        actions.DropDownItems.Add("Горячие клавиши…", null, (s, e) => ConfigureHotkeys());
        monitor.ContextMenuStrip.Items.Insert(0, actions);
        var screenshots = new ToolStripMenuItem("Скриншоты");
        screenshots.DropDownItems.Add(Actions[3], null, (s, e) => RunAction(3));
        screenshots.DropDownItems.Add("Записать видео области", null, (s, e) => RunAction(6));
        screenshots.DropDownItems.Add(HeldScrollLabel + " (тест-тест)", null, (s, e) => RunAction(5));
        screenshots.DropDownItems.Add("Скриншот с прокруткой (тест-тест)…", null, (s, e) => Capture(ScrollScreenshotMode));
        screenshots.DropDownItems.Add(Actions[4], null, (s, e) => RunAction(4));
        monitor.ContextMenuStrip.Items.Insert(1, screenshots);
        monitor.ContextMenuStrip.Items.Insert(2, new ToolStripMenuItem("Папка со скриншотами", null,
            (sender, args) => OpenCaptureFolder(screenshotFolder, "Изображения")));
        monitor.ContextMenuStrip.Items.Insert(3, new ToolStripMenuItem("Папка с видео", null,
            (sender, args) => OpenCaptureFolder(videoFolder, "Видео", true)));
        monitor.ContextMenuStrip.Opening += (s, e) => RememberWindow();

        var traffic = new NetworkTraffic(monitor);
        hints = new WidgetHints(monitor);
        string[] metricTitles = { "Загрузка процессора", "Использование оперативной памяти",
            "Активность диска", "Загрузка видеокарты" };
        var metricLabels = monitor.Controls.OfType<Label>().OrderBy(label => label.Top).ThenBy(label => label.Left).ToArray();
        for (int i = 0; i < metricTitles.Length && i * 2 + 1 < metricLabels.Length; i++)
            hints.AddMetricHistory(metricLabels[i * 2], metricLabels[i * 2 + 1], metricTitles[i]);
        traffic.AttachHints(hints);
        string[] buttonHints = { "Перевести активное окно", "Перевести выделенную область",
            Actions[2], "Сделать скриншот области", "Вставить содержимое буфера обмена (скриншот, видео области, текст и т. д.)",
            "Длинный снимок: удерживайте кнопку мыши и прокручивайте", "Записать видео области" };
        string[] labels = { "Активное окно", "▣", "\U0001F50A", "Скриншот", "Вставить", HeldScrollLabel, "Записать видео области" };
        for (int i = 0; i < labels.Length; i++)
        {
            if (i == 5) continue;
            int action = i;
            var button = new TranslatorButton(i) {
                Text = labels[i], AccessibleName = i < Actions.Length ? Actions[i] : labels[i], TabStop = false,
                BeforeMouseActivation = RememberWindow,
                Location = i < 3 ? new Point(i * 21 + 1, top) : new Point((i - 3) * 32 + 1, top + 22),
                Size = new Size(i < 3 ? 21 : 31, 22),
                FlatStyle = FlatStyle.Flat, ForeColor = Color.White, Margin = Padding.Empty,
                Padding = Padding.Empty, ContextMenuStrip = monitor.ContextMenuStrip
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (s, e) => RunAction(action);
            monitor.Controls.Add(button);
            actionButtons[i] = button;
            hints.Add(button, buttonHints[i]);
        }
        appearance = new MonitorAppearance(monitor);
        geometryTrace = WidgetGeometryTrace.Start(monitor);
        if (appearance.KeepVoiceReady) SileroVoice.SetKeepReady(true);
        traffic.ConfigurePing(appearance.PingLabel, appearance.GatewayPingLabel,
            () => appearance.PingTarget, () => appearance.SecondPingTarget);
        hints.AddLive(appearance.PingLabel, () => traffic.ExternalPingDetails(appearance.PingTarget));
        hints.AddLive(appearance.GatewayPingLabel, () => traffic.SecondPingDetails(appearance.SecondPingTarget));
        appearance.VpnButton.Click += (s, e) => OpenVpn();
        hints.AddLive(appearance.VpnButton, () => appearance.VpnDetails);
        appearance.CaptureSettings = () => Capture(ScreenshotMode);
        appearance.PreviewVoice = (dialog, speaker, speed, volume) => PlaySpeech(
            "Здравствуйте! Это пробное озвучивание перевода. Проверим, хорошо ли слышно голос.",
            dialog, speaker, speed, volume);
        position = new MonitorPosition(monitor, Path.Combine(LocalTranslation.Settings, "window-position-v1.txt"));
        MouseEventHandler rememberPosition = (s, e) => { if (e.Button == MouseButtons.Left) position.Save(); };
        monitor.MouseUp += rememberPosition;
        foreach (var label in monitor.Controls.OfType<Label>()) label.MouseUp += rememberPosition;
        var taskbarReveal = new TaskbarEdgeReveal(monitor);
        appearance.TaskbarRevealChanged += enabled => taskbarReveal.Enabled = enabled;
        taskbarReveal.Enabled = appearance.TaskbarRevealEnabled;
        WindowsStartup.Install(monitor);
        appearance.Restart = launch => {
            Unregister();
            try { launch(); }
            catch { shortcutsActive = Register(hotkeys); throw; }
            monitor.Close();
        };
        LocalUpdate.ScheduleDaily(monitor, appearance.Restart);
        var menuItems = monitor.ContextMenuStrip.Items;
        int startupIndex = menuItems.Cast<ToolStripItem>().ToList().FindIndex(item => item.Text == "Автозагрузка");
        if (startupIndex >= 0)
            menuItems.Insert(startupIndex + 1,
                new ToolStripMenuItem(LocalUpdate.VersionLabel, null, (s, e) => LocalUpdate.Check(monitor, appearance.Restart)));
        monitor.ContextMenuStrip.Items.Insert(0, new ToolStripMenuItem("Настройки…", null, (s, e) => appearance.Show()));
        monitor.ContextMenuStrip.Items.Insert(1, new ToolStripMenuItem("Свернуть к часам", null, (s, e) => monitor.Hide()));
        new MenuOutsideClick(monitor.ContextMenuStrip);
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Вернуть виджет", null, (s, e) => RestoreWidget());
        var hideWidget = trayMenu.Items.Add("Свернуть к часам", null, (s, e) => monitor.Hide());
        for (int i = 0; i < buttonHints.Length; i++)
        {
            int action = i;
            trayMenu.Items.Add(buttonHints[i], null, (s, e) => {
                trayMenu.Close();
                monitor.BeginInvoke((Action)(() => RunAction(action)));
            });
        }
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Настройки…", null, (s, e) => appearance.Show());
        trayMenu.Items.Add("Значки панели задач Windows…", null, (s, e) => {
            try { Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true }); }
            catch (Exception error) { ShowError(error.Message); }
        });
        trayMenu.Items.Add("Выход", null, (s, e) => monitor.Close());
        new MenuOutsideClick(trayMenu);
        trayMenu.Opening += (s, e) => {
            RememberWindow();
            hideWidget.Enabled = monitor.Visible;
        };
        Icon trayIcon = TrayArtwork.CreateIcon(appearance.TrayIconIndex);
        var tray = new NotifyIcon {
            Icon = trayIcon, Text = "PC Monitor Compact", ContextMenuStrip = trayMenu, Visible = true
        };
        appearance.TrayIconChanged += index => {
            var old = trayIcon;
            trayIcon = TrayArtwork.CreateIcon(index);
            tray.Icon = trayIcon;
            old.Dispose();
        };
        tray.MouseClick += (s, e) => {
            if (e.Button != MouseButtons.Left) return;
            if (trayMenu.Visible) trayMenu.Close();
            else trayMenu.Show(Cursor.Position);
        };
        monitor.HandleCreated += (s, e) => Attach();
        monitor.HandleDestroyed += (s, e) => Detach();
        monitor.FormClosed += (s, e) => {
            if (overlay != null) CloseOverlayOnShutdown();
            traffic.Dispose();
            tray.Dispose();
            trayIcon.Dispose();
            trayMenu.Dispose();
            taskbarReveal.Dispose();
            if (output != null && !output.IsDisposed) output.Close();
            if (notice != null && !notice.IsDisposed) notice.Close();
        };
        if (monitor.IsHandleCreated) Attach();
    }

    void RestoreWidget()
    {
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        monitor.Location = new Point(area.Left + Math.Max(0, (area.Width - monitor.Width) / 2),
            area.Top + Math.Max(0, (area.Height - monitor.Height) / 2));
        if (!monitor.Visible) monitor.Show();
        position.Save();
    }

    void Attach()
    {
        AssignHandle(monitor.Handle);
        const int extendedStyle = -20;
        SetWindowLong(Handle, extendedStyle, GetWindowLong(Handle, extendedStyle) | 0x08000000); // WS_EX_NOACTIVATE
        KeepOnTop();
        monitor.LocationChanged += (s, e) => KeepOnTop();
        foregroundChanged = (hook, message, window, objectId, childId, thread, time) => RememberPasteTarget(window);
        foregroundHook = SetWinEventHook(3, 3, IntPtr.Zero, foregroundChanged, 0, 0, 2);
        RememberWindow();
        shortcutsActive = Register(hotkeys);
    }

    void KeepOnTop()
    {
        if (monitor.IsDisposed || !monitor.IsHandleCreated || !monitor.Visible) return;
        monitor.TopMost = true;
        SetWindowPos(monitor.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
    }

    IDisposable StepAside(bool include)
    {
        if (include || !monitor.Visible) return new Aside(() => { });
        monitor.Hide();
        return new Aside(() => {
            if (monitor.IsDisposed) return;
            if (!monitor.Visible) monitor.Show();
            KeepOnTop();
        });
    }

    sealed class Aside : IDisposable
    {
        readonly Action restore;
        internal Aside(Action restore) { this.restore = restore; }
        public void Dispose() { if (restore != null) restore(); }
    }

    void Detach()
    {
        if (Handle == IntPtr.Zero) return;
        Unregister();
        if (foregroundHook != IntPtr.Zero) UnhookWinEvent(foregroundHook);
        foregroundHook = IntPtr.Zero;
        ReleaseHandle();
    }

    protected override void WndProc(ref Message message)
    {
        if (WidgetUiCoordinates.Block(ref message, stableWidget > 0)) return;
        if (message.Msg == 0x0021) // WM_MOUSEACTIVATE
        {
            RememberWindow();
            message.Result = new IntPtr(3); // MA_NOACTIVATE
            return;
        }
        if (message.Msg == 0x0232) // WM_EXITSIZEMOVE
        {
            base.WndProc(ref message);
            KeepOnTop();
            return;
        }
        if (message.Msg == 0x0312) // WM_HOTKEY
        {
            int action = message.WParam.ToInt32() - HotkeyBase;
            if (action >= 0 && action < Actions.Length)
            {
                RunAction(action);
                return;
            }
        }
        base.WndProc(ref message);
    }

    sealed class StableWidget : IDisposable
    {
        readonly ScreenTranslator translator;
        readonly WidgetWindowBounds bounds;

        internal StableWidget(ScreenTranslator translator)
        {
            this.translator = translator;
            translator.stableWidget++;
            WidgetUiCoordinates.Holds++;
            bounds = new WidgetWindowBounds(translator.monitor);
            translator.heldBounds = bounds.Original;
        }

        public void Dispose()
        {
            translator.heldBounds = Rectangle.Empty;
            bounds.Dispose();
            WidgetUiCoordinates.Holds--;
            translator.stableWidget--;
        }
    }

    void RestoreHeldBounds()
    {
        if (heldBounds.IsEmpty || restoringHold || WidgetUiCoordinates.AllowMove || WidgetUiCoordinates.Holds <= 0)
            return;
        restoringHold = true;
        try
        {
            WidgetUiCoordinates.ReassertUnaware();
            CaptureCoordinates.NativeRect now;
            if (!GetWindowRect(monitor.Handle, out now) || now.Bounds == heldBounds) return;
            Rectangle back = heldBounds;
            WidgetUiCoordinates.Permit(() => SetWindowPos(monitor.Handle, IntPtr.Zero, back.X, back.Y,
                back.Width, back.Height, 0x0014));
        }
        finally { restoringHold = false; }
    }

    void OpenCaptureFolder(string folder, string windowsFolder, bool selectLast = false)
    {
        try
        {
            if (!Path.IsPathRooted(folder))
            {
                ShowError("Windows не указала путь к папке «" + windowsFolder +
                    "». Проверьте её расположение в Проводнике и повторите.");
                return;
            }
            Directory.CreateDirectory(folder);
            try
            {
                if (selectLast ? LastVideoRecording.OpenSelected(folder) : LastVideoRecording.OpenScreenshot(folder))
                    return;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            using (Process.Start(new ProcessStartInfo(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                "\"" + folder + "\"") { UseShellExecute = false })) { }
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception)) throw;
            ShowError("Не удалось открыть «" + windowsFolder + " → PC Monitor Compact». Проверьте доступ к папке в Проводнике и повторите.");
        }
    }

    void OpenVpn()
    {
        string executable = appearance.VpnExecutable;
        if (string.IsNullOrWhiteSpace(executable))
            executable = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.LocalApplicationData }
                .Select(folder => Path.Combine(Environment.GetFolderPath(folder), "AmneziaVPN", "AmneziaVPN.exe"))
                .FirstOrDefault(File.Exists);
        if (!File.Exists(executable))
        {
            ShowError("VPN-клиент не найден. В настройках «VPN и цвета…» выберите его EXE-файл.");
            return;
        }
        try
        {
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
            {
                using (process)
                {
                    IntPtr window = process.MainWindowHandle;
                    if (window == IntPtr.Zero ||
                        !string.Equals(process.MainModule.FileName, executable, StringComparison.OrdinalIgnoreCase)) continue;
                    IntPtr foreground = GetForegroundWindow();
                    if (!IsIconic(window) && (foreground == window || GetAncestor(foreground, 3) == window))
                    {
                        if (!ShowWindowAsync(window, 6)) ShowError("Не удалось свернуть окно VPN. Сверните его кнопкой в заголовке.");
                        return;
                    }
                    if (IsIconic(window)) ShowWindowAsync(window, 9);
                    if (SetForegroundWindow(window)) return;
                    if (IsWindowVisible(window))
                    {
                        ShowError("Windows не вывела VPN на передний план. Выберите его окно на панели задач.");
                        return;
                    }
                }
            }
        }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
        try
        {
            using (Process.Start(new ProcessStartInfo(executable) {
                WorkingDirectory = Path.GetDirectoryName(executable), UseShellExecute = true })) { }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ShowError("Не удалось открыть VPN-клиент. Запустите его из меню «Пуск» или выберите другой EXE в настройках.");
        }
    }

    void RunAction(int action)
    {
        if (videoOperation && action != 6 &&
            (activeRecording == null || !appearance.ActionsDuringVideo))
        {
            if (activeRecording != null)
                hints.ShowMessage("Сначала остановите запись или включите в настройках другие действия во время записи.");
            return;
        }
        if (action == 2) SpeakSelection();
        else if (action == 3) Capture(ScreenshotMode);
        else if (action == 4) PasteClipboard();
        else if (action == 5) Capture(HeldScrollScreenshotMode);
        else if (action == 6)
        {
            if (activeRecording != null) activeRecording.RequestStop();
            else RecordVideo();
        }
        else Capture(action);
    }

    async void PasteClipboard()
    {
        if (busy) return;
        IntPtr destination = GetForegroundWindow();
        uint foregroundProcess;
        GetWindowThreadProcessId(destination, out foregroundProcess);
        bool restore = destination == IntPtr.Zero || foregroundProcess == ownProcess;
        if (restore) destination = pasteTarget;
        if (!IsPasteTarget(destination))
        {
            ShowError("Щёлкните по полю ввода, затем нажмите кнопку «Вставить» на мониторе.");
            return;
        }
        busy = true;
        try
        {
            if (restore)
            {
                if (!SetForegroundWindow(destination))
                {
                    ShowError("Щёлкните по полю ввода и нажмите Ctrl+V.");
                    return;
                }
                await Task.Delay(50);
            }
            // Give the user time to release the shortcut modifiers before sending Ctrl+V.
            for (int attempt = 0; attempt < 20 && GetForegroundWindow() == destination &&
                Control.ModifierKeys != Keys.None; attempt++)
                await Task.Delay(50);
            uint clipboard = GetClipboardSequenceNumber();
            bool autoSend = appearance.SendCaptureAfterPaste && IsCaptureOnClipboard() && IsChatApp(destination);
            if (GetForegroundWindow() != destination || Control.ModifierKeys != Keys.None || !PasteInput.Send())
                ShowError("Щёлкните по полю ввода и нажмите Ctrl+V.");
            else if (autoSend)
                await SendPastedCapture(destination, clipboard);
        }
        catch (Exception error) { ShowError(error.Message); }
        finally { busy = false; }
    }

    bool IsCaptureOnClipboard()
    {
        if (lastCapturedMedia == null) return false;
        try
        {
            var files = Clipboard.GetFileDropList();
            return files.Count == 1 && string.Equals(files[0], lastCapturedMedia, StringComparison.OrdinalIgnoreCase);
        }
        catch (ExternalException) { return false; }
    }

    static bool IsChatApp(IntPtr window)
    {
        uint id;
        if (GetWindowThreadProcessId(window, out id) == 0) return false;
        try
        {
            using (var process = Process.GetProcessById((int)id))
                return string.Equals(process.ProcessName, "Codex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(process.ProcessName, "ChatGPT", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    static async Task SendPastedCapture(IntPtr destination, uint clipboard)
    {
        var input = new LastInputInfo { Size = (uint)Marshal.SizeOf(typeof(LastInputInfo)) };
        if (!GetLastInputInfo(ref input)) return;
        uint lastInput = input.Time;
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 10000)
        {
            await Task.Delay(350);
            if (GetForegroundWindow() != destination || GetClipboardSequenceNumber() != clipboard ||
                !GetLastInputInfo(ref input) || input.Time != lastInput || Control.ModifierKeys != Keys.None) return;
            var ready = StaThread.Run(() => ChatSendReady(destination));
            if (await Task.WhenAny(ready, Task.Delay(750)) != ready) return;
            if (!await ready) continue;
            if (GetForegroundWindow() == destination && GetClipboardSequenceNumber() == clipboard &&
                GetLastInputInfo(ref input) && input.Time == lastInput && Control.ModifierKeys == Keys.None)
                PasteInput.Enter();
            return;
        }
    }

    static bool ChatSendReady(IntPtr destination)
    {
        string answer = OutsideQuery.Ask("send " + destination.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture), 750);
        return answer == "1";
    }

    async void RecordVideo()
    {
        if (busy || videoOperation) return;
        videoOperation = true;
        bool includeWidget = appearance.WidgetInVideo;
        bool systemAudio = appearance.VideoSystemAudio, micAudio = appearance.VideoMicAudio;
        string microphone = appearance.VideoMicrophone, outputDevice = appearance.VideoAudioOutput, audioWarning = "";
        int microphoneGain = appearance.VideoMicrophoneGain;
        int maximumMb = appearance.SplitVideo ? appearance.VideoPartMegabytes : 0;
        string[] recordedFiles = null;
        var indicator = actionButtons[6];
        if (indicator != null) indicator.SetCaptureActive(true);
        using (StepAside(includeWidget))
        try
        {
            RegionVideo.RequireEncoder();
            if (notice != null) notice.Close();
            hints.Dismiss();
            var completion = new TaskCompletionSource<string>();
            var worker = new Thread(() => {
                string path = null;
                string intermediate = null;
                bool saved = false, keepIntermediate = false;
                try
                {
                    using (new CaptureCoordinates())
                    {
                        Rectangle selected;
                        using (var selection = new ScreenSelection(CaptureCoordinates.VirtualScreen, includeWidget) {
                            SelectionHint = "Выделите область для записи видео."
                        })
                        {
                            if (selection.ShowDialog() != DialogResult.OK)
                            {
                                completion.SetResult(null);
                                return;
                            }
                            selected = selection.SelectedScreenBounds;
                        }
                        Directory.CreateDirectory(videoFolder);
                        path = Path.Combine(videoFolder, DateTime.Now.ToString("'Запись 'yyyy-MM-dd HH-mm-ss-fff") +
                            "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".mp4");
                        intermediate = path + ".avi";
                        using (var audio = new VideoAudio())
                        {
                            int frames;
                            using (var recording = new RegionVideo(selected, intermediate, includeWidget))
                            {
                                recording.Shown += (s, e) => {
                                    if (recording.Failure != null || recording.IsDisposed) return;
                                    audio.Start(path, systemAudio, micAudio, microphone, outputDevice);
                                    PublishRecording(recording);
                                };
                                recording.FormClosed += (s, e) => PublishRecording(null);
                                recording.ShowDialog();
                                audio.Finish();
                                if (recording.Failure != null) throw recording.Failure;
                                frames = recording.Finish();
                            }
                            if (frames > 0)
                            {
                                try { RegionVideo.EncodeMp4(intermediate, path, audio.Files, microphoneGain); }
                                catch (Exception error)
                                {
                                    keepIntermediate = audio.KeepFiles = true;
                                    throw new InvalidOperationException("MP4 не сохранился. Исходная запись оставлена в папке «Видео → PC Monitor Compact». Проверьте ffmpeg.exe и свободное место.", error);
                                }
                                saved = true;
                                audioWarning = audio.Warning;
                                try { recordedFiles = RegionVideo.SplitAtSize(path, frames, maximumMb); }
                                catch (Exception)
                                {
                                    recordedFiles = new[] { path };
                                    audioWarning += " Не удалось разделить видео. Целый файл сохранён. Проверьте свободное место или увеличьте лимит.";
                                }
                            }
                        }
                    }
                    if (!saved && path != null) File.Delete(path);
                    completion.SetResult(saved ? recordedFiles[0] : null);
                }
                catch (Exception error)
                {
                    if (!saved && path != null)
                        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    completion.SetException(error);
                }
                finally
                {
                    if (intermediate != null && !keepIntermediate)
                        try { File.Delete(intermediate); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            string video = await completion.Task;
            if (video != null)
            {
                try { LastVideoRecording.Save(recordedFiles); }
                catch (IOException) { audioWarning += " Не удалось запомнить список файлов последней записи."; }
                catch (UnauthorizedAccessException) { audioWarning += " Не удалось запомнить список файлов последней записи."; }
                try { ScreenshotClipboard.CopyFile(video); lastCapturedMedia = video; }
                catch (ExternalException) { ShowError("Видео сохранено. Буфер обмена занят."); return; }
                hints.ShowMessage((recordedFiles.Length == 1 ?
                    "Видео сохранено и скопировано в буфер." :
                    "Видео сохранено частями. Первая в буфере, все части в меню «Папка с видео».") + " " + audioWarning);
            }
        }
        catch (Exception error) { ShowError(error.Message); }
        finally
        {
            SetRecording(null);
            videoOperation = false;
        }
    }

    void PublishRecording(RegionVideo recording)
    {
        try { monitor.BeginInvoke((Action)(() => SetRecording(recording))); }
        catch (InvalidOperationException) { }
    }

    void SetRecording(RegionVideo recording)
    {
        activeRecording = recording;
        var button = actionButtons[6];
        if (button == null || button.IsDisposed) return;
        button.SetCaptureActive(recording != null);
        button.AccessibleName = recording == null ? "Записать видео области" : "Остановить запись видео";
    }

    void RememberWindow()
    {
        IntPtr active = GetForegroundWindow();
        RememberPasteTarget(active);
        if (active != IntPtr.Zero) active = GetAncestor(active, 2);
        if (CanCapture(active)) targetWindow = active;
    }

    void RememberPasteTarget(IntPtr window)
    {
        if (IsPasteTarget(window)) pasteTarget = window;
    }

    bool IsPasteTarget(IntPtr window)
    {
        if (window == IntPtr.Zero || window == GetShellWindow() || window == GetDesktopWindow() ||
            IsIconic(window)) return false;
        var name = new System.Text.StringBuilder(128);
        GetClassName(window, name, name.Capacity);
        string windowClass = name.ToString();
        if (windowClass == "Shell_TrayWnd" || windowClass == "Shell_SecondaryTrayWnd" ||
            windowClass == "NotifyIconOverflowWindow" || windowClass == "TopLevelWindowForOverflowXamlIsland") return false;
        uint process;
        return GetWindowThreadProcessId(window, out process) != 0 && process != ownProcess;
    }

    bool CanCapture(IntPtr window)
    {
        if (!IsPasteTarget(window) || !IsWindowVisible(window)) return false;
        int cloaked;
        return DwmGetWindowInt(window, 14, out cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    Rectangle WindowBounds(IntPtr window, Rectangle screen)
    {
        if (!CanCapture(window)) return Rectangle.Empty;
        CaptureCoordinates.NativeRect bounds;
        if (DwmGetWindowAttribute(window, 9, out bounds, Marshal.SizeOf(typeof(CaptureCoordinates.NativeRect))) != 0 ||
            bounds.Bounds.IsEmpty)
        {
            if (!GetWindowRect(window, out bounds)) return Rectangle.Empty;
        }
        return Rectangle.Intersect(screen, bounds.Bounds);
    }

    Bitmap CaptureWindow(IntPtr target, Rectangle dialog)
    {
        using (new CaptureCoordinates())
        {
            DwmFlush();
            Rectangle screen = CaptureCoordinates.VirtualScreen;
            Rectangle bounds = WindowBounds(target, screen);
            if (bounds.Width < 4 || bounds.Height < 4)
                throw new InvalidOperationException("Не удалось определить активное окно. Щёлкните по нему и повторите перевод.");
            bool bionic = IsBionicWindow(target);
            Rectangle panel = Rectangle.Intersect(bounds, dialog);
            if (panel.Width < 40 || panel.Height < 40) panel = Rectangle.Empty;
            if (!bionic)
                return ScreenSelection.Snapshot(panel.IsEmpty ? bounds : panel);
            using (var image = ScreenSelection.Snapshot(bounds))
            {
                Rectangle crop = BionicDialogBounds.FindWelcomeText(image);
                if (crop.IsEmpty && !panel.IsEmpty)
                {
                    crop = panel;
                    crop.Offset(-bounds.X, -bounds.Y);
                }
                if (crop.IsEmpty) crop = new Rectangle(Point.Empty, image.Size);
                return image.Clone(crop, image.PixelFormat);
            }
        }
    }

    Task<Tuple<Bitmap, string, Rectangle>> CaptureScreen(int mode, IntPtr target, Rectangle dialog, bool includeWidget)
    {
        bool allowScrolling = mode == ScrollScreenshotMode;
        bool heldScroll = mode == HeldScrollScreenshotMode;
        var completion = new TaskCompletionSource<Tuple<Bitmap, string, Rectangle>>();
        var selectionThread = new Thread(() => {
            try
            {
                if (mode == 0)
                {
                    completion.SetResult(Tuple.Create(CaptureWindow(target, dialog), (string)null, Rectangle.Empty));
                    return;
                }
                Bitmap image = null;
                string warning = null;
                Rectangle bounds = Rectangle.Empty;
                using (new CaptureCoordinates())
                {
                    DwmFlush();
                    if (mode == 2)
                    {
                        completion.SetResult(Tuple.Create(ScreenSelection.Snapshot(CaptureCoordinates.VirtualScreen, includeWidget), (string)null, Rectangle.Empty));
                        return;
                    }
                    int firstWheel;
                    Point wheelPoint;
                    using (var selection = new ScreenSelection(CaptureCoordinates.VirtualScreen, includeWidget) {
                        ScrollWhileDragging = heldScroll,
                        SelectionHint = heldScroll ? "Выделите область и прокрутите колёсико, удерживая кнопку мыши." :
                            allowScrolling ? "Выделите область, затем прокрутите её колёсиком." : null
                    })
                    {
                        if (selection.ShowDialog() == DialogResult.OK)
                            image = selection.CopySelection();
                        bounds = selection.SelectedScreenBounds;
                        firstWheel = selection.FirstWheel;
                        wheelPoint = selection.WheelPoint;
                    }
                    if ((allowScrolling || firstWheel != 0) && image != null)
                    {
                        using (var firstFrame = image)
                        using (var scrolling = new ScrollScreenshotSession(bounds, firstFrame, firstWheel, wheelPoint, includeWidget))
                        {
                            Application.Run(scrolling);
                            if (scrolling.Failure != null) throw scrolling.Failure;
                            image = scrolling.Result;
                            warning = scrolling.Warning;
                        }
                    }
                    else if (heldScroll && image != null)
                        warning = "Колёсико не было зарегистрировано во время выделения. Сохранён один кадр.";
                }
                completion.SetResult(Tuple.Create(image, warning, bounds));
            }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        selectionThread.SetApartmentState(ApartmentState.STA);
        selectionThread.Start();
        return completion.Task;
    }

    static bool IsBionicWindow(IntPtr window)
    {
        uint id;
        if (GetWindowThreadProcessId(window, out id) == 0) return false;
        try
        {
            using (var process = Process.GetProcessById((int)id))
                return string.Equals(process.ProcessName, "Bionic", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    async void Capture(int mode)
    {
        if (busy) return;
        RememberWindow();
        busy = true;
        TranslatorButton indicator = mode == ScreenshotMode ? actionButtons[3] :
            mode == ScrollScreenshotMode || mode == HeldScrollScreenshotMode ? actionButtons[5] : null;
        if (indicator != null) indicator.SetCaptureActive(true);
        long operationStarted = Stopwatch.GetTimestamp();
        bool ownsCapture = true;
        TranslationResult result = null;
        bool overlayOnly = mode == 1;
        int request = translationRequest;
        Func<bool> isCurrent = () => !monitor.IsDisposed && request == translationRequest &&
            (result == null || !result.IsDisposed);
        try
        {
            bool screenshot = mode == ScreenshotMode || mode == ScrollScreenshotMode || mode == HeldScrollScreenshotMode;
            if (!screenshot)
            {
                request = ++translationRequest;
                if (output != null) output.Close();
                if (overlay != null)
                {
                    var previous = overlay;
                    overlay = null;
                    await previous.CloseFromWidget();
                }
            }
            if (notice != null) notice.Close();
            hints.Dismiss();
            if (geometryTrace != null) geometryTrace.Mark("capture begin " + mode);
            WidgetUiCoordinates.ReassertUnaware();
            IntPtr activeWindow = targetWindow;
            if (mode == 0 && geometryTrace != null) geometryTrace.Mark("active window accessibility before");
            Rectangle dialog = mode == 0 ? await DialogCapture.FindWithin(activeWindow) : Rectangle.Empty;
            if (mode == 0 && geometryTrace != null) geometryTrace.Mark("active window accessibility after");
            var captured = await CaptureScreen(mode, activeWindow, dialog, screenshot && appearance.WidgetInScreenshots);
            WidgetUiCoordinates.ReassertUnaware();
            if (geometryTrace != null) geometryTrace.Mark("capture returned " + mode);
            Bitmap image = captured.Item1;
            string captureWarning = captured.Item2;
            if (image == null) return;
            using (image)
            {
                if (screenshot)
                {
                    string lastScreenshot = ScreenshotClipboard.Save(image, screenshotFolder);
                    try { LastVideoRecording.SaveScreenshot(lastScreenshot); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    try
                    {
                        copyScreenshot(lastScreenshot);
                        lastCapturedMedia = lastScreenshot;
                        if (!string.IsNullOrEmpty(captureWarning))
                            ShowError("Сохранена собранная часть. " + captureWarning);
                        else if (appearance.ScreenshotNoticeEnabled)
                        {
                            using (new StableWidget(this))
                            using (new WidgetUiCoordinates())
                            {
                                notice = new ScreenshotNotice("Изображения → PC Monitor Compact");
                                notice.FormClosed += (s, e) => notice = null;
                                notice.Show();
                            }
                        }
                    }
                    catch (ExternalException)
                    {
                        ShowError("Снимок сохранён. Буфер обмена занят, попробуйте нажать «Вставить» ещё раз.");
                    }
                    return;
                }
                if (!overlayOnly)
                using (new StableWidget(this))
                using (new WidgetUiCoordinates())
                {
                    result = new TranslationResult(Speak, () => new StableWidget(this));
                    output = result;
                    result.FormClosed += (s, e) => { if (output == result) output = null; };
                    result.Display("Распознавание текста…");
                    result.Show();
                    if (geometryTrace != null) geometryTrace.Mark("translation shown " + mode);
                    result.FormClosed += (s, e) => { if (geometryTrace != null) geometryTrace.Mark("translation closed " + mode); };
                }
                // Only screen capture owns the widget lock. Recognition and model installation
                // can finish in the background if the user requests a fresh selection.
                ownsCapture = false;
                busy = false;
                long ocrStarted = Stopwatch.GetTimestamp();
                LocalTranslation.OcrLine[] layout = mode == 1
                    ? await Task.Run(() => LocalTranslation.RecognizeLayout(image)) : null;
                string recognized = layout == null ? await Task.Run(() => LocalTranslation.Recognize(image))
                    : string.Join("\n", layout.Select(line => line.Text));
                if (!isCurrent()) return;
                if (geometryTrace != null) geometryTrace.Timing("ocr", ocrStarted, "characters=" + (recognized == null ? 0 : recognized.Length));
                if (string.IsNullOrWhiteSpace(recognized))
                {
                    const string message = "Текст не найден. Выберите область с более крупным и контрастным текстом.";
                    if (overlayOnly) ShowError(message);
                    else result.Display(message);
                    return;
                }
                var mixed = MixedTranslation.Create(recognized);
                string detectionText = mixed == null ? recognized : mixed.DetectionText;
                if (string.IsNullOrEmpty(detectionText))
                {
                    if (overlayOnly) ShowError("Текст уже на русском. Выберите область с иностранным текстом.");
                    else ShowTranslation(result, mixed.Text);
                    return;
                }
                if (!LocalTranslation.IsReady)
                {
                    FirstRunSetup.Ensure();
                    if (result != null && result.IsDisposed) return;
                }
                if (!LocalTranslation.IsReady)
                {
                    if (!FirstRunSetup.HasPython(LocalTranslation.Settings))
                    {
                        const string missingPython = "Python не установлен. Закройте программу и откройте её снова, затем нажмите «Установить».";
                        if (overlayOnly) ShowError(missingPython);
                        else result.Display(missingPython);
                        return;
                    }
                    if (await CapturePrompt.Ask(overlayOnly ? monitor : result,
                        "Перевод ещё не установлен. Нажмите «Да», и программа установит его сама.",
                        "Установить перевод", MessageBoxButtons.YesNo) != DialogResult.Yes)
                    {
                        if (result != null) result.Close();
                        return;
                    }
                    if (!isCurrent()) return;
                    if (result != null) result.Display("Установка компонентов перевода. Можно закрыть это окно и выбрать другую область.");
                    await Task.Run(() => LocalTranslation.Setup());
                    if (!isCurrent()) return;
                }
                long languageStarted = Stopwatch.GetTimestamp();
                string code = LocalTranslation.DefaultSourceLanguage(detectionText);
                if (code == null)
                {
                    if (result != null) result.Display("Определение языка…");
                    code = await Task.Run(() => LocalTranslation.DetectLanguage(detectionText));
                    if (!isCurrent()) return;
                }
                if (geometryTrace != null) geometryTrace.Timing("language", languageStarted, "code=" + code + " mixed=" + (mixed != null));
                var supported = (mixed == null ? new[] { "en", "ru" } : new[] { "en" })
                    .Concat(LocalTranslation.SupportedLanguages).ToArray();
                if (!supported.Contains(code))
                {
                    code = await ChooseLanguage(result, supported, code);
                    if (!isCurrent() || code == null) { if (result != null) result.Close(); return; }
                }
                if (code != "en" && code != "ru" && !LocalTranslation.HasLanguage(code))
                {
                    string downloadSize = code == "de" ? " (около 150 МБ)" : "";
                    if (await CapturePrompt.Ask(result, "Определён язык: " + LanguageName(code) +
                        ". Скачать модель для перевода на русский" + downloadSize + "? После установки она работает без интернета.",
                        "Языковая модель", MessageBoxButtons.YesNo) != DialogResult.Yes)
                    {
                        if (result != null) result.Close();
                        return;
                    }
                    if (!isCurrent()) return;
                    if (result != null) result.Display("Загрузка модели: " + LanguageName(code) +
                        "… Можно закрыть это окно и выбрать другую область.");
                    await Task.Run(() => LocalTranslation.InstallLanguage(code));
                    if (!isCurrent()) return;
                }
                if (result != null) result.Display("Перевод…");
                long translationStarted = Stopwatch.GetTimestamp();
                string translation = code == "ru" ? recognized : await Task.Run(() => mixed == null
                    ? (layout == null ? LocalTranslation.TranslateLanguage(recognized, code)
                        : string.Join("\n", LocalTranslation.TranslateFragments(layout.Select(line => line.Text).ToArray(), code)))
                    : mixed.Translate(parts => LocalTranslation.TranslateFragments(parts, code)));
                if (!isCurrent()) return;
                if (geometryTrace != null) geometryTrace.Timing("translate", translationStarted, "characters=" + (translation == null ? 0 : translation.Length));
                if (overlayOnly)
                {
                    if (string.IsNullOrWhiteSpace(translation))
                    {
                        ShowError("Перевод пуст. Попробуйте выделить целую фразу.");
                        return;
                    }
                    string[] lines = translation.Split('\n');
                    if (lines.Length != layout.Length)
                    {
                        ShowError("Не удалось сопоставить перевод со строками на экране. Выделите меньший блок и повторите.");
                        return;
                    }
                    var shown = await TranslationOverlay.Start(captured.Item3, image, layout, lines);
                    if (!isCurrent())
                    {
                        if (shown != null) await shown.CloseFromWidget();
                        return;
                    }
                    if (shown == null)
                    {
                        ShowError("Нет строк для наложения. Выберите другую область с иностранным текстом.");
                        return;
                    }
                    overlay = shown;
                    lastTranslation = translation;
                    SileroVoice.WarmIfReady();
                    return;
                }
                ShowTranslation(result, translation);
            }
        }
        catch (Exception error)
        {
            if (geometryTrace != null) geometryTrace.Error("capture mode=" + mode, error);
            if (isCurrent())
            {
                if (result == null) ShowError(error.Message);
                else result.Display(error.Message);
            }
        }
        finally
        {
            if (indicator != null && !indicator.IsDisposed) indicator.SetCaptureActive(false);
            if (geometryTrace != null) geometryTrace.Timing("capture total", operationStarted, "mode=" + mode);
            if (ownsCapture) busy = false;
        }
    }

    async void CloseOverlayOnShutdown()
    {
        await overlay.CloseFromWidget();
    }

    void ShowTranslation(TranslationResult result, string translation)
    {
        if (string.IsNullOrWhiteSpace(translation))
        {
            result.Display("Текст не найден. Попробуйте выбрать область с более крупным текстом.");
            return;
        }
        lastTranslation = translation;
        result.Display(translation, true);
        SileroVoice.WarmIfReady();
    }

    static string LanguageName(string code)
    {
        try { return CultureInfo.GetCultureInfo(code).DisplayName; }
        catch (CultureNotFoundException) { return code; }
    }

    static async Task<string> ChooseLanguage(Form owner, string[] codes, string detected)
    {
        using (var dialog = new Form {
            Text = "Язык исходного текста", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(335, 130), FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false
        })
        {
            var prompt = new Label { Location = new Point(12, 12), Size = new Size(310, 38),
                Text = detected == "und" || detected == "zxx" ? "Язык не удалось определить. Выберите его вручную." :
                    "Для языка «" + LanguageName(detected) + "» модели пока нет." };
            var choice = new ComboBox { Location = new Point(12, 55), Width = 310,
                DropDownStyle = ComboBoxStyle.DropDownList };
            choice.Items.AddRange(codes.Select(code => (object)LanguageName(code)).ToArray());
            var confirm = new Button { Text = "Перевести", DialogResult = DialogResult.OK,
                Location = new Point(123, 92), Width = 94, Enabled = false };
            choice.SelectedIndexChanged += (s, e) => confirm.Enabled = true;
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel,
                Location = new Point(228, 92), Width = 94 };
            dialog.Controls.AddRange(new Control[] { prompt, choice, confirm, cancel });
            dialog.AcceptButton = confirm;
            dialog.CancelButton = cancel;
            return await CapturePrompt.Show(dialog, owner) == DialogResult.OK && choice.SelectedIndex >= 0 ?
                codes[choice.SelectedIndex] : null;
        }
    }

    async void SpeakSelection()
    {
        if (speaking || readingSelection) return;
        if (geometryTrace != null) geometryTrace.Mark("speech selection begin");
        await SpeakSelectionCore();
        if (geometryTrace != null) geometryTrace.Mark("speech selection returned");
    }

    async Task SpeakSelectionCore()
    {
        IntPtr active = GetForegroundWindow();
        uint process;
        GetWindowThreadProcessId(active, out process);
        if (process == ownProcess && IsPasteTarget(pasteTarget) && SetForegroundWindow(pasteTarget))
        {
            active = GetForegroundWindow();
            GetWindowThreadProcessId(active, out process);
        }
        if (process != 0 && process != ownProcess)
        {
            string selected;
            readingSelection = true;
            try
            {
                if (geometryTrace != null) geometryTrace.Mark("selected text lookup before");
                selected = await SelectedText.Read((int)process);
                if (geometryTrace != null) geometryTrace.Mark("selected text lookup after");
                if (string.IsNullOrWhiteSpace(selected) && !monitor.IsDisposed)
                    selected = await SelectedText.CopyFrom(active, (int)process);
            }
            finally { readingSelection = false; }
            WidgetUiCoordinates.ReassertUnaware();
            if (!string.IsNullOrWhiteSpace(selected))
            {
                if (!monitor.IsDisposed)
                    PlaySpeech(selected, null, appearance.VoiceIndex, appearance.VoiceSpeed, appearance.VoiceVolume);
                return;
            }
        }
        if (!monitor.IsDisposed) Speak();
    }

    internal void Speak()
    {
        string text = lastTranslation;
        if (string.IsNullOrWhiteSpace(text))
        {
            hints.ShowMessage("Выделенный текст недоступен. Проверьте, копируется ли он по Ctrl+C.");
            return;
        }
        PlaySpeech(text, output != null && !output.IsDisposed ? output : null,
            appearance.VoiceIndex, appearance.VoiceSpeed, appearance.VoiceVolume);
    }

    async void PlaySpeech(string text, Form owner, int voice, int speed, int volume)
    {
        if (speaking) return;
        speaking = true;
        if (geometryTrace != null) geometryTrace.Mark("speech playback begin");
        long speechStarted = Stopwatch.GetTimestamp();
        string failure = null;
        try
        {
            if (!await SileroVoice.EnsureReady(owner)) return;
            await SileroVoice.Play(text, voice, speed, volume);
        }
        catch (Exception error)
        {
            failure = error.Message;
            if (geometryTrace != null) geometryTrace.Error("speech", error);
        }
        finally
        {
            speaking = false;
            if (geometryTrace != null) geometryTrace.Timing("speech", speechStarted,
                "characters=" + text.Length + " voice=" + voice + " speed=" + speed + " volume=" + volume);
        }
        if (failure != null && !monitor.IsDisposed)
            await CapturePrompt.Ask(owner ?? monitor, failure + "\r\n\r\nПопробуйте озвучить более короткий фрагмент или проверьте голос в настройках.",
                "Озвучивание Silero", MessageBoxButtons.OK);
    }

    void ShowError(string message)
    {
        if (!monitor.IsDisposed)
            hints.ShowMessage(message);
    }

    void LoadHotkeys()
    {
        try
        {
            if (!File.Exists(HotkeyFile)) return;
            var saved = File.ReadAllLines(HotkeyFile).Select(line => (Keys)int.Parse(line)).ToArray();
            if (saved.Length == 3) saved = saved.Concat(hotkeys.Skip(3)).ToArray();
            if (saved.Length == Actions.Length && saved.All(ValidHotkey) && saved.Distinct().Count() == saved.Length)
                hotkeys = saved;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (FormatException) { }
        catch (OverflowException) { }
    }

    static bool ValidHotkey(Keys key)
    {
        Keys code = key & Keys.KeyCode;
        return (key & (Keys.Alt | Keys.Control)) != 0 &&
            ((code >= Keys.A && code <= Keys.Z) || (code >= Keys.D0 && code <= Keys.D9) ||
             (code >= Keys.F1 && code <= Keys.F12));
    }

    bool Register(Keys[] keys)
    {
        bool all = true;
        for (int i = 0; i < keys.Length; i++)
        {
            Keys key = keys[i];
            uint mods = 0x4000;
            if ((key & Keys.Alt) != 0) mods |= 1;
            if ((key & Keys.Control) != 0) mods |= 2;
            if ((key & Keys.Shift) != 0) mods |= 4;
            all &= RegisterHotKey(Handle, HotkeyBase + i, mods, (uint)(key & Keys.KeyCode));
        }
        return all;
    }

    void Unregister()
    {
        for (int i = 0; i < Actions.Length; i++) UnregisterHotKey(Handle, HotkeyBase + i);
    }

    void ConfigureHotkeys()
    {
        using (var dialog = new Form {
            Text = "Горячие клавиши", ClientSize = new Size(400, 240), TopMost = true,
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false
        })
        {
            var changed = (Keys[])hotkeys.Clone();
            for (int i = 0; i < Actions.Length; i++)
            {
                int index = i;
                var name = new Label { Text = Actions[i], AutoSize = true, Location = new Point(12, 14 + i * 30) };
                var input = new TextBox { ReadOnly = true, Location = new Point(210, 10 + i * 30), Width = 176,
                    Text = new KeysConverter().ConvertToString(changed[i]) };
                input.KeyDown += (s, e) => {
                    if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Escape) return;
                    e.SuppressKeyPress = true;
                    if (!ValidHotkey(e.KeyData)) return;
                    changed[index] = e.KeyData;
                    input.Text = new KeysConverter().ConvertToString(e.KeyData);
                };
                dialog.Controls.Add(name);
                dialog.Controls.Add(input);
            }
            dialog.Controls.Add(new Label {
                Text = shortcutsActive ? "Выберите поле и нажмите новое сочетание." :
                    "Некоторые сочетания заняты. Выберите другие клавиши.",
                AutoSize = true, Location = new Point(12, 168)
            });
            var save = new Button { Text = "Сохранить", Location = new Point(175, 200), Width = 100 };
            var cancel = new Button { Text = "Отмена", Location = new Point(286, 200), Width = 100,
                DialogResult = DialogResult.Cancel };
            save.Click += (s, e) => {
                if (changed.Distinct().Count() != changed.Length)
                {
                    MessageBox.Show(dialog, "Укажите разные сочетания для каждого действия.");
                    return;
                }
                Unregister();
                if (!Register(changed))
                {
                    Unregister();
                    shortcutsActive = Register(hotkeys);
                    MessageBox.Show(dialog, "Одно из сочетаний уже занято. Выберите другое.");
                    return;
                }
                try
                {
                    Directory.CreateDirectory(LocalTranslation.Settings);
                    File.WriteAllLines(HotkeyFile, changed.Select(key => ((int)key).ToString()));
                    hotkeys = changed;
                    shortcutsActive = true;
                    dialog.DialogResult = DialogResult.OK;
                }
                catch (Exception error)
                {
                    Unregister();
                    shortcutsActive = Register(hotkeys);
                    MessageBox.Show(dialog, error.Message);
                }
            };
            dialog.Controls.Add(save);
            dialog.Controls.Add(cancel);
            dialog.AcceptButton = save;
            dialog.CancelButton = cancel;
            dialog.ShowDialog();
        }
    }
}
