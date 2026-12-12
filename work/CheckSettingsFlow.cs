using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class CheckSettingsFlow
{
    const BindingFlags Internal = BindingFlags.Static | BindingFlags.NonPublic;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, StringBuilder command, IntPtr processSecurity,
        IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string directory,
        ref Startup startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle, uint exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle, out uint exitCode);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        internal int Size;
        internal string Reserved, Desktop, Title;
        internal uint X, Y, XSize, YSize, Columns, Rows, Fill, Flags;
        internal ushort Show, ReservedSize;
        internal IntPtr ReservedBytes, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { internal IntPtr Process, Thread; internal int ProcessId, ThreadId; }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rectangle edges);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    delegate bool WindowVisitor(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int length);

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(args[1]);
            string report = Path.Combine(args[1], "result.txt");
            if (args.Length == 2) return Launch(args, report);
            using (var output = new StreamWriter(report))
            {
                Console.SetOut(output);
                try { return Run(args); }
                catch (Exception error) { output.WriteLine(error); return 1; }
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static int Launch(string[] args, string report)
    {
        string desktopName = "PCMonitorTest" + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktop(desktopName, IntPtr.Zero, IntPtr.Zero, 0, 0x01ff, IntPtr.Zero);
        if (desktop == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            string runner = Assembly.GetExecutingAssembly().Location;
            var command = new StringBuilder("\"" + runner + "\" \"" + args[0] + "\" \"" + args[1] + "\" --child");
            var startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Desktop = "WinSta0\\" + desktopName };
            ProcessInfo child;
            if (!CreateProcess(runner, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000,
                IntPtr.Zero, null, ref startup, out child))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (WaitForSingleObject(child.Process, 40000) != 0)
                {
                    TerminateProcess(child.Process, 1);
                    throw new TimeoutException("Settings test did not complete on the isolated desktop.");
                }
                uint exit;
                GetExitCodeProcess(child.Process, out exit);
                if (File.Exists(report)) Console.WriteLine(File.ReadAllText(report));
                return (int)exit;
            }
            finally { CloseHandle(child.Thread); CloseHandle(child.Process); }
        }
        finally { CloseDesktop(desktop); }
    }

    static int Run(string[] args)
    {
        var executable = Assembly.LoadFrom(args[0]);
        var outer = executable.GetManifestResourceStream("ScreenTranslator.dll");
        var bytes = new MemoryStream();
        outer.CopyTo(bytes);
        var helper = Assembly.Load(bytes.ToArray());
        string configuration = args[1];
        Directory.CreateDirectory(configuration);
        string appearanceFile = Path.Combine(configuration, "appearance-v1.txt");
        string hotkeyFile = Path.Combine(configuration, "hotkeys-v1.txt");
        File.WriteAllLines(appearanceFile, new[] { "0", "False", "511", "100", "True", "87" });
        helper.GetType("LocalTranslation", true).GetField("Settings", Internal).SetValue(null, configuration);
        helper.GetType("MonitorAppearance", true).GetField("SettingsPath", Internal).SetValue(null, appearanceFile);
        helper.GetType("ScreenTranslator", true).GetField("HotkeyFile", Internal).SetValue(null, hotkeyFile);
        // The bootstrap loads its own copy of the helper. Apply the same isolation there before it constructs the UI.
        AppDomain.CurrentDomain.AssemblyLoad += (s, e) => {
            if (e.LoadedAssembly.GetName().Name != "ScreenTranslator") return;
            e.LoadedAssembly.GetType("LocalTranslation", true).GetField("Settings", Internal).SetValue(null, configuration);
            e.LoadedAssembly.GetType("MonitorAppearance", true).GetField("SettingsPath", Internal).SetValue(null, appearanceFile);
            e.LoadedAssembly.GetType("ScreenTranslator", true).GetField("HotkeyFile", Internal).SetValue(null, hotkeyFile);
        };
        using (var form = Open(executable))
        {
            string[] original = File.ReadAllLines(appearanceFile);
            OpenSettings(form, dialog => {
                var choices = dialog.Controls.OfType<ComboBox>().ToArray();
                for (int i = 0; i < 5; i++)
                {
                    choices[0].SelectedIndex = i;
                    choices[1].SelectedIndex = i;
                    if (form.ClientSize.Width != (65 * new[] { 75, 85, 100, 125, 150 }[i] + 50) / 100)
                        throw new Exception("Zoom was not previewed live.");
                    PaintControls(dialog);
                }
                if (choices[2].Items.Count != 3 || choices[3].Items.Count != 10)
                    throw new Exception("Widget shapes or tray icons are missing.");
                choices[2].SelectedIndex = 1;
                if (form.Region == null || form.Region.IsVisible(0, 0) || !form.Region.IsVisible(form.Width / 2, 1))
                    throw new Exception("Rounded shape was not previewed live.");
                choices[2].SelectedIndex = 2;
                var metricToggle = dialog.Controls.OfType<CheckBox>().Single(box => box.Text.StartsWith("Значки вместо"));
                foreach (int zoomIndex in Enumerable.Range(0, choices[1].Items.Count))
                {
                    choices[1].SelectedIndex = zoomIndex;
                    var metricRows = form.Controls.OfType<Label>().OrderBy(label => label.Top)
                        .ThenBy(label => label.Left).Take(8).ToArray();
                    var valueLabels = metricRows.Where((label, index) => index % 2 == 1).ToArray();
                    var bounds = valueLabels.Select(label => label.Bounds).ToArray();
                    var fonts = valueLabels.Select(label => label.Font.Size).ToArray();
                    for (int shape = 0; shape < choices[2].Items.Count; shape++)
                    {
                        choices[2].SelectedIndex = shape;
                        metricToggle.Checked = !metricToggle.Checked;
                        for (int i = 0; i < valueLabels.Length; i++)
                        {
                            var value = valueLabels[i];
                            value.Text = new[] { "5%", "69%", "2%", "100%" }[i];
                            if (value.Bounds != bounds[i] || value.Font.Size != fonts[i] ||
                                value.TextAlign != ContentAlignment.MiddleRight ||
                                value.Top != metricRows[i * 2].Top || value.Right != valueLabels[0].Right)
                                throw new Exception("Metric column shifted with the shape, icon toggle or value.");
                        }
                    }
                }
                for (int i = 0; i < 10; i++) choices[3].SelectedIndex = i;
                for (int i = 0; i < 30; i++) Button(dialog, "−").PerformClick();
                if (Math.Abs(form.Opacity - .25) > .001) throw new Exception("Minus limit failed.");
                for (int i = 0; i < 30; i++) Button(dialog, "+").PerformClick();
                if (Math.Abs(form.Opacity - 1) > .001) throw new Exception("Plus limit failed.");
                Hold(Button(dialog, "−"), 540);
                double reduced = form.Opacity;
                if (reduced > .90 || reduced < .65) throw new Exception("Holding minus did not repeat.");
                Pump(170);
                if (Math.Abs(form.Opacity - reduced) > .001) throw new Exception("Minus repeated after release.");
                Hold(Button(dialog, "+"), 540);
                double increased = form.Opacity;
                if (increased < reduced + .10) throw new Exception("Holding plus did not repeat.");
                Pump(170);
                if (Math.Abs(form.Opacity - increased) > .001) throw new Exception("Plus repeated after release.");
                Button(dialog, "Отмена").PerformClick();
            });
            if (!File.ReadAllLines(appearanceFile).SequenceEqual(original) || Math.Abs(form.Opacity - .87) > .001 ||
                form.ClientSize.Width != 65 || form.BackColor != Color.FromArgb(22, 27, 38) || form.Region != null)
                throw new Exception("Cancel did not undo the opacity preview.");
            OpenSettings(form, dialog => {
                var version = dialog.Controls.OfType<LinkLabel>().Single();
                if (!version.Text.StartsWith("Версия ")) throw new Exception("Version link is missing.");
                using (var cancelUpdate = new Timer { Interval = 30 })
                {
                    bool found = false;
                    cancelUpdate.Tick += (s, e) => {
                        found |= CloseNativeDialog("Обновление PC Monitor");
                    };
                    cancelUpdate.Start();
                    typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(version, new object[] { new LinkLabelLinkClickedEventArgs(version.Links[0]) });
                    if (!found) throw new Exception("Version click did not open the update check.");
                }
                Button(dialog, "Отмена").PerformClick();
            });
            OpenSettings(form, dialog => {
                var choices = dialog.Controls.OfType<ComboBox>().ToArray();
                choices[0].SelectedIndex = 1;
                choices[1].SelectedIndex = 0;
                choices[2].SelectedIndex = 2;
                choices[3].SelectedIndex = 9;
                WithDialog("Голос переводчика", Button(dialog, "Голос и скорость…").PerformClick, speech => {
                    var speechChoices = speech.Controls.OfType<ComboBox>().ToArray();
                    if (speechChoices[0].Items.Count != 5 || speechChoices[0].SelectedIndex != 0 ||
                        !speechChoices[0].SelectedItem.ToString().StartsWith("Baya"))
                        throw new Exception("Silero voices or default Baya are missing.");
                    speechChoices[0].SelectedIndex = 1;
                    speechChoices[1].SelectedIndex = 4;
                    speech.Controls.OfType<TrackBar>().Single().Value = 65;
                    Button(speech, "Применить").PerformClick();
                });
                var toggles = dialog.Controls.OfType<CheckBox>().ToArray();
                if (!toggles.Any(toggle => toggle.Text == "Поднимать панель задач у края экрана" && toggle.Checked))
                    throw new Exception("Taskbar checkbox is missing or disabled by default.");
                foreach (var toggle in toggles)
                    typeof(CheckBox).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(toggle, new object[] { EventArgs.Empty });
                var elements = dialog.Controls.OfType<CheckedListBox>().Single();
                for (int i = 0; i < elements.Items.Count; i++) elements.SetItemChecked(i, false);
                    if (form.Controls.Cast<Control>().Any(control => control.Visible) || form.ClientSize.Width != 49)
                    throw new Exception("Hidden controls did not disappear live.");
                if (File.ReadAllLines(appearanceFile)[0] != "0")
                    throw new Exception("Preview wrote to disk before Save.");
                Button(dialog, "−").PerformClick();
                Button(dialog, "Сохранить").PerformClick();
            });
            var saved = File.ReadAllLines(appearanceFile);
            if (!saved.Take(6).SequenceEqual(new[] { "1", "True", "0", "75", "False", "82" }) ||
                saved.Length != 17 || saved[6] != "False" || saved[7] != "2" || saved[8] != "9" ||
                saved[9] != "True" || saved[10] != "1" || saved[11] != "4" || saved[12] != "65" ||
                saved[13] != "network-v1")
                throw new Exception("Save did not persist every visible setting.");
            if (form.Controls.Cast<Control>().Any(control => control.Visible) || form.ClientSize.Width != 49)
                throw new Exception("Hidden controls did not collapse.");
            OpenSettings(form, dialog => {
                Button(dialog, "Сбросить настройки").PerformClick();
                if (form.ClientSize.Width != 65 || form.Region != null || Math.Abs(form.Opacity - .87) > .001 ||
                    !File.ReadAllLines(appearanceFile).SequenceEqual(saved))
                    throw new Exception("Reset did not preview defaults without changing the saved file.");
                Button(dialog, "Отмена").PerformClick();
            });
            if (form.ClientSize.Width != 49 || Math.Abs(form.Opacity - .82) > .001)
                throw new Exception("Cancel did not undo the reset.");
            OpenSettings(form, dialog => {
                Button(dialog, "+").PerformClick();
                dialog.Controls.OfType<ComboBox>().First().SelectedIndex = 4;
                dialog.Controls.OfType<ComboBox>().Last().SelectedIndex = 4;
                PostMessage(dialog.Handle, 0x10, IntPtr.Zero, IntPtr.Zero);
            });
            if (Math.Abs(form.Opacity - .82) > .001 || form.ClientSize.Width != 49)
                throw new Exception("Closing with X did not undo preview.");
            OpenSettings(form, dialog => {
                dialog.Controls.OfType<CheckedListBox>().Single().SetItemChecked(0, true);
                typeof(Form).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(dialog, new object[] { Keys.Escape });
            });
            if (form.Controls.Cast<Control>().Any(control => control.Visible))
                throw new Exception("Escape did not undo the preview.");
            form.Close();
        }
        using (var form = Open(executable))
        {
            OpenSettings(form, dialog => {
                var choices = dialog.Controls.OfType<ComboBox>().ToArray();
                if (choices[0].SelectedIndex != 1 || choices[1].SelectedIndex != 0 ||
                    choices[2].SelectedIndex != 2 || choices[3].SelectedIndex != 9 ||
                    dialog.Controls.OfType<CheckedListBox>().Single().CheckedItems.Count != 0 ||
                    dialog.Controls.OfType<CheckBox>().Count(control => control.Checked) != 2)
                    throw new Exception("Saved selections did not survive re-opening the app.");
                var elements = dialog.Controls.OfType<CheckedListBox>().Single();
                for (int i = 0; i < elements.Items.Count; i++) elements.SetItemChecked(i, true);
                Button(dialog, "Сохранить").PerformClick();
            });
            var menu = form.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Single(x => x.Text == "Перевод с экрана");
            var item = menu.DropDownItems.OfType<ToolStripMenuItem>().Single(x => x.Text.StartsWith("Горячие клавиши"));
            WithDialog("Горячие клавиши", item.PerformClick, dialog => {
                var fields = dialog.Controls.OfType<TextBox>().ToArray();
                if (fields.Length != 5) throw new Exception("Hotkey settings are incomplete.");
                var keyDown = typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                for (int i = 0; i < fields.Length; i++)
                    keyDown.Invoke(fields[i], new object[] { new KeyEventArgs(Keys.Control | Keys.Shift | (Keys)((int)Keys.F6 + i)) });
                Button(dialog, "Сохранить").PerformClick();
            });
            if (File.ReadAllLines(hotkeyFile).Length != 5) throw new Exception("Hotkeys were not saved.");
            WithDialog("Горячие клавиши", item.PerformClick, dialog => Button(dialog, "Отмена").PerformClick());
            CheckMenu(form);
            CheckTaskbarGeometry(form);
            CheckPosition(form, configuration);
            CheckHoverHint(form);
            OpenSettings(form, dialog => {
                Button(dialog, "Сбросить настройки").PerformClick();
                Button(dialog, "Сохранить").PerformClick();
            });
            if (!File.ReadAllLines(appearanceFile).SequenceEqual(new[] {
                "0", "False", "6143", "100", "True", "87", "True", "0", "0", "False", "0", "2", "100", "network-v1",
                "1.1.1.1, 8.8.8.8", "False", "scroll-button-v1"
            })) throw new Exception("Save did not persist every default.");
            var network = form.Controls.OfType<Label>().Where(label => label.AccessibleName == "↓" ||
                label.AccessibleName == "↑").ToArray();
            if (network.Length != 2 || network.Any(label => !label.Visible || label.Top != network[0].Top))
                throw new Exception("Network readings are not on the same row.");
            OpenSettings(form, dialog => {
                var compact = dialog.Controls.OfType<CheckBox>().Single(box => box.Text == "Ещё компактнее");
                compact.Checked = true;
                var readings = form.Controls.OfType<Label>().Where(label => label.GetType().Name == "NetworkValueLabel")
                    .OrderBy(label => label.Left).ToArray();
                if (network.Any(label => label.Visible) || readings.Length != 2 ||
                    readings.Any(label => !label.Visible || label.Top != readings[0].Top) ||
                    readings[0].Right > readings[1].Left)
                    throw new Exception("Compact mode did not hide only the network arrows.");
                Button(dialog, "Отмена").PerformClick();
            });
            if (network.Any(label => !label.Visible)) throw new Exception("Cancel did not restore the network arrows.");
            var footer = form.Controls.OfType<Button>().ToArray();
            if (footer.Length != 6 || footer.Take(3).Any(button => button.Top != footer[0].Top) ||
                footer.Skip(3).Any(button => button.Top != footer[3].Top) || footer[0].Bottom > footer[3].Top)
                throw new Exception("Translation and screenshot buttons are not on their intended rows.");
            if (!(footer[3].Left < footer[5].Left && footer[5].Left < footer[4].Left))
                throw new Exception("The experimental button is not between the camera and paste.");
            form.ContextMenuStrip.Items.OfType<ToolStripMenuItem>()
                .Single(menuItem => menuItem.Text == "Свернуть к часам").PerformClick();
            if (form.Visible || form.IsDisposed) throw new Exception("Minimize to tray did not hide the widget.");
            form.Close();
        }
        CheckUpgrade(args[0]);
        Console.WriteLine("Passed actual dialogs: themes, scale, opacity controls, all visibility options, notification, Save, Cancel, X, version and five hotkeys.");
        return 0;
    }

    static void CheckHoverHint(Form form)
    {
        var cpu = form.Controls.OfType<Label>().Single(label => label.AccessibleName == "CPU");
        typeof(Control).GetMethod("OnMouseEnter", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(cpu, new object[] { EventArgs.Empty });
        Pump(420);
        var hint = Application.OpenForms.Cast<Form>().FirstOrDefault(candidate => candidate.GetType().Name == "HintPopup");
        if (hint == null || !hint.Visible || hint.Controls[0].Text != "Загрузка процессора")
            throw new Exception("CPU hover hint did not appear.");
        Pump(1100);
        if (!hint.Visible || hint.Opacity < .9) throw new Exception("Hover hint faded before 1.5 seconds.");
        Pump(750);
        if (hint.Visible) throw new Exception("Hover hint did not fade out.");
        Console.WriteLine("Passed hover hint visibility and timeout.");
    }

    static void CheckPosition(Form form, string root)
    {
        var helper = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "ScreenTranslator");
        var position = helper.GetType("MonitorPosition", true);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string file = Path.Combine(root, "placement-test.txt");
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        var point = new Point(area.Left + 100, area.Top + 120);
        var first = Activator.CreateInstance(position, flags, null, new object[] { form, file }, null);
        form.Location = point;
        position.GetMethod("Save", flags).Invoke(first, null);
        form.Location = Point.Empty;
        Activator.CreateInstance(position, flags, null, new object[] { form, file }, null);
        if (form.Location != point) throw new Exception("Widget position did not survive re-opening.");
        File.WriteAllLines(file, new[] { "-30000", "-30000" });
        Activator.CreateInstance(position, flags, null, new object[] { form, file }, null);
        if (!area.Contains(form.Bounds)) throw new Exception("Widget was not rescued from a missing monitor.");
        Console.WriteLine("Passed saved widget position and off-screen recovery.");
    }

    static void CheckUpgrade(string current)
    {
        string previous = Path.GetFullPath(@"outputs\PC-Monitor-Compact-v1.12.exe");
        using (var old = Process.Start(new ProcessStartInfo(previous) { UseShellExecute = false }))
        {
            Process fresh = null;
            try
            {
                if (!WaitForMonitor(old)) throw new Exception("Previous build did not show a widget.");
                fresh = Process.Start(new ProcessStartInfo(current) { UseShellExecute = false });
                if (!old.WaitForExit(7000) || !WaitForMonitor(fresh))
                    throw new Exception("Starting the new build did not replace the old one.");
                using (var duplicate = Process.Start(new ProcessStartInfo(current) { UseShellExecute = false }))
                {
                    if (!duplicate.WaitForExit(5000) || fresh.HasExited || FindMonitor(fresh.Id) == IntPtr.Zero)
                    {
                        CloseMonitor(duplicate);
                        throw new Exception("Starting a duplicate did not keep precisely one running build.");
                    }
                }
                Console.WriteLine("Passed launching newer executable and suppressing a same-version duplicate.");
                using (var restarted = Process.Start(new ProcessStartInfo(current, "--wait-for-restart " + fresh.Id) {
                    UseShellExecute = false
                }))
                {
                    try
                    {
                        if (restarted.WaitForExit(350) || FindMonitor(restarted.Id) != IntPtr.Zero)
                            throw new Exception("Restart must wait for the still-running copy.");
                        CloseMonitor(fresh);
                        if (!WaitForMonitor(restarted))
                            throw new Exception("Same-version restart did not open a new widget.");
                    }
                    finally { CloseMonitor(restarted); }
                }
                Console.WriteLine("Passed same-version restart after the previous instance exits.");
            }
            finally
            {
                CloseMonitor(old);
                if (fresh != null) { CloseMonitor(fresh); fresh.Dispose(); }
            }
        }
    }

    static IntPtr FindMonitor(int id)
    {
        IntPtr found = IntPtr.Zero;
        var title = new StringBuilder(64);
        EnumWindows((window, data) => {
            int process;
            GetWindowThreadProcessId(window, out process);
            if (process != id) return true;
            title.Clear();
            GetWindowText(window, title, title.Capacity);
            if (title.ToString() != "PC Monitor Compact") return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    static bool WaitForMonitor(Process process)
    {
        for (int attempt = 0; attempt < 50 && !process.HasExited; attempt++)
        {
            if (FindMonitor(process.Id) != IntPtr.Zero) return true;
            System.Threading.Thread.Sleep(100);
        }
        return false;
    }

    static void CloseMonitor(Process process)
    {
        if (process.HasExited) return;
        IntPtr window = FindMonitor(process.Id);
        if (window != IntPtr.Zero) PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
        if (!process.WaitForExit(2000)) process.Kill();
    }

    static void CheckMenu(Form form)
    {
        var menu = form.ContextMenuStrip;
        using (var guard = new MenuInspection(menu))
        {
            menu.Show(form, new Point(2, 2));
            Pump(100);
            if (!menu.Visible || !guard.HasHook) throw new Exception("Outside-click listener did not start.");
            guard.ClickInside(menu);
            if (!menu.Visible) throw new Exception("Click inside closed the menu.");
            var submenu = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Перевод с экрана");
            submenu.ShowDropDown();
            Pump(100);
            guard.ClickInside(submenu.DropDown);
            if (!menu.Visible || !submenu.DropDown.Visible) throw new Exception("Click inside submenu closed it.");
            guard.Click(new Point(-30000, -30000));
            if (menu.Visible || guard.HasHook) throw new Exception("Outside click did not close the menu or release its listener.");
        }
        Console.WriteLine("Passed menu and submenu bounds, outside-click close and listener cleanup.");
    }

    sealed class MenuInspection : IDisposable
    {
        readonly object listener;
        readonly Type coordinates;
        readonly Type type;
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        internal MenuInspection(ContextMenuStrip menu)
        {
            var helper = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "ScreenTranslator");
            type = helper.GetType("MenuOutsideClick", true);
            coordinates = helper.GetType("CaptureCoordinates", true);
            listener = Activator.CreateInstance(type, Instance, null, new object[] { menu }, null);
        }
        internal bool HasHook { get { return (IntPtr)type.GetField("hook", Instance).GetValue(listener) != IntPtr.Zero; } }
        internal void ClickInside(ToolStrip menu)
        {
            Rectangle edges;
            using ((IDisposable)Activator.CreateInstance(coordinates, true))
                if (!GetWindowRect(menu.Handle, out edges)) throw new Exception("Popup has no bounds.");
            Click(new Point(edges.X + 3, edges.Y + 3));
        }
        internal void Click(Point point)
        {
            type.GetMethod("CheckClick", Instance).Invoke(listener, new object[] { point });
            Pump(100);
        }
        public void Dispose() { ((IDisposable)listener).Dispose(); }
    }

    static void CheckTaskbarGeometry(Form form)
    {
        var helper = AppDomain.CurrentDomain.GetAssemblies().Last(a => a.GetName().Name == "ScreenTranslator");
        var type = helper.GetType("TaskbarEdgeReveal", true);
        var edgeAt = type.GetMethod("EdgeAt", Internal);
        var edgeOf = type.GetMethod("EdgeOf", Internal);
        var dock = type.GetMethod("Docked", Internal);
        foreach (var screen in new[] { new Rectangle(0, 0, 3440, 1440), new Rectangle(-1920, -180, 1920, 1080) })
        {
            foreach (int edge in new[] { 0, 1, 2, 3 })
            {
                var middle = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
                var cursor = edge == 0 ? new Point(screen.Left, middle.Y) :
                    edge == 1 ? new Point(middle.X, screen.Top) :
                    edge == 2 ? new Point(screen.Right - 1, middle.Y) : new Point(middle.X, screen.Bottom - 1);
                var hidden = edge == 0 ? new Rectangle(screen.Left - 47, screen.Top, 48, screen.Height) :
                    edge == 1 ? new Rectangle(screen.Left, screen.Top - 47, screen.Width, 48) :
                    edge == 2 ? new Rectangle(screen.Right - 1, screen.Top, 48, screen.Height) :
                    new Rectangle(screen.Left, screen.Bottom - 1, screen.Width, 48);
                var visible = (Rectangle)dock.Invoke(null, new object[] { hidden, screen, edge });
                if ((int)edgeAt.Invoke(null, new object[] { cursor, screen }) != edge ||
                    (int)edgeOf.Invoke(null, new object[] { hidden, screen }) != edge ||
                    !screen.Contains(visible) || !visible.Contains(cursor) || visible.Size != hidden.Size)
                    throw new Exception("Taskbar edge geometry is wrong.");
            }
        }
        Console.WriteLine("Passed taskbar reveal geometry on four edges and two monitor origins.");
    }

    static Form Open(Assembly executable)
    {
        var form = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow", true), true);
        form.Show();
        Application.DoEvents();
        return form;
    }

    static Button Button(Form dialog, string name)
    {
        return dialog.Controls.OfType<Button>().Single(control => control.Text == name);
    }

    static void OpenSettings(Form main, Action<Form> exercise)
    {
        var item = main.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Single(x => x.Text == "Настройки…");
        WithDialog("Настройки PC Monitor", item.PerformClick, exercise);
    }

    static void WithDialog(string title, Action open, Action<Form> exercise)
    {
        Exception failure = null;
        using (var driver = new Timer { Interval = 40 })
        using (var watchdog = new Timer { Interval = 3500 })
        {
            driver.Tick += (s, e) => {
                var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(form => form.Text == title);
                if (dialog == null) return;
                driver.Stop();
                try { exercise(dialog); }
                catch (Exception error) { failure = error; if (!dialog.IsDisposed) dialog.Close(); }
            };
            watchdog.Tick += (s, e) => {
                watchdog.Stop();
                failure = new Exception("A settings dialog did not finish: " + title);
                CloseNativeDialog("Обновление PC Monitor");
                CloseNativeDialog("Настройки");
                CloseNativeDialog("");
                CloseNativeDialog(title);
            };
            driver.Start();
            watchdog.Start();
            open();
            if (failure != null) throw failure;
        }
    }

    static bool CloseNativeDialog(string title)
    {
        bool found = false;
        EnumThreadWindows(GetCurrentThreadId(), (window, data) => {
            var buffer = new System.Text.StringBuilder(256);
            GetWindowText(window, buffer, buffer.Capacity);
            if (buffer.ToString() == title)
            {
                found = true;
                if (title == "Обновление PC Monitor")
                    PostMessage(window, 0x111, new IntPtr(2), IntPtr.Zero);
                else PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static void PaintControls(Form dialog)
    {
        using (var bitmap = new Bitmap(dialog.Width, dialog.Height))
            dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, dialog.Size));
    }

    static void Hold(Button button, int milliseconds)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var mouse = new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0);
        button.GetType().GetMethod("OnMouseDown", flags).Invoke(button, new object[] { mouse });
        Pump(milliseconds);
        button.GetType().GetMethod("OnMouseUp", flags).Invoke(button, new object[] { mouse });
    }

    static void Pump(int milliseconds)
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (time.ElapsedMilliseconds < milliseconds)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
        }
    }
}
