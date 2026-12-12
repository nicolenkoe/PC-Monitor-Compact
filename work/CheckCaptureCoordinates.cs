using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class CheckCaptureCoordinates
{
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rectangle edges);
    delegate bool WindowVisitor(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int length);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int process);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    static IntPtr FindSelection(string caption = "Выделите необходимую область")
    {
        IntPtr found = IntPtr.Zero;
        using (var current = System.Diagnostics.Process.GetCurrentProcess())
            EnumWindows((handle, data) => {
                int process;
                GetWindowThreadProcessId(handle, out process);
                if (process != current.Id) return true;
                var name = new StringBuilder(80);
                GetWindowText(handle, name, name.Capacity);
                if (name.ToString() != caption) return true;
                found = handle;
                return false;
            }, IntPtr.Zero);
        return found;
    }

    static void CheckSelectionButtons(Form form, NativeWindow translator, string testFolder)
    {
        var buttons = form.Controls.OfType<Button>().ToArray();
        foreach (string name in new[] { "Область экрана", "Скриншот области", "Область экрана", "Скриншот области" })
        {
            Rectangle bounds;
            GetWindowRect(form.Handle, out bounds);
            var children = form.Controls.Cast<Control>().Select(control => control.Bounds).ToArray();
            buttons.Single(button => button.AccessibleName == name).PerformClick();
            PumpUntil(() => FindSelection() != IntPtr.Zero);
            PostMessage(FindSelection(), 0x10, IntPtr.Zero, IntPtr.Zero);
            PumpUntil(() => FindSelection() == IntPtr.Zero);
            for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
            Rectangle after;
            if (!GetWindowRect(form.Handle, out after) || bounds != after ||
                !children.SequenceEqual(form.Controls.Cast<Control>().Select(control => control.Bounds)))
                throw new Exception("Cancelling selection changed the widget bounds or layout.");
        }
        Console.WriteLine("Both area buttons open the selection again after cancellation.");

        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = translator.GetType();
        type.GetField("screenshotFolder", Instance).SetValue(translator, testFolder);
        string copied = null;
        type.GetField("copyScreenshot", Instance).SetValue(translator, (Action<string>)(path => copied = path));
        buttons.Single(button => button.AccessibleName == "Скриншот области").PerformClick();
        int selectionDpi = CompleteSelection();
        PumpUntil(() => copied != null);
        const string scrolling = "Скриншот с прокруткой";
        if (FindSelection(scrolling) != IntPtr.Zero || !File.Exists(copied) ||
            Path.GetDirectoryName(copied) != testFolder ||
            (string)type.GetField("lastScreenshot", Instance).GetValue(translator) != copied)
            throw new Exception("The camera did not save and queue the screenshot immediately.");
        using (var png = new Bitmap(copied))
        {
            double scale = (double)selectionDpi / GetDpiForWindow(form.Handle);
            if (png.Size != new Size((int)Math.Round(180 * scale), (int)Math.Round(110 * scale)))
                throw new Exception("Unexpected saved crop dimensions: " + png.Size);
        }
        Console.WriteLine("The camera immediately saves the selected PNG and sends its path to the clipboard writer.");
        copied = null;
        buttons.Single(button => button.AccessibleName == "Длинный снимок колёсиком").PerformClick();
        CompleteSelection();
        PumpUntil(() => copied != null);
        if (FindSelection(scrolling) != IntPtr.Zero || !File.Exists(copied))
            throw new Exception("The experimental camera did not save immediately without a wheel gesture.");
        Console.WriteLine("The experimental camera without wheel input also saves immediately.");

        var menu = form.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Скриншоты");
        menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text.StartsWith(scrolling)).PerformClick();
        CompleteSelection();
        PumpUntil(() => FindSelection(scrolling) != IntPtr.Zero);
        PostMessage(FindSelection(scrolling), 0x10, IntPtr.Zero, IntPtr.Zero);
        PumpUntil(() => FindSelection(scrolling) == IntPtr.Zero);
        Console.WriteLine("Only the explicit scrolling menu opens the scrolling controls.");
    }

    static int CompleteSelection()
    {
        PumpUntil(() => FindSelection() != IntPtr.Zero);
        IntPtr selection = FindSelection();
        int dpi = (int)GetDpiForWindow(selection);
        IntPtr start = new IntPtr((100 << 16) | 100);
        IntPtr end = new IntPtr((210 << 16) | 280);
        PostMessage(selection, 0x0201, new IntPtr(1), start);
        PostMessage(selection, 0x0200, new IntPtr(1), end);
        PostMessage(selection, 0x0202, IntPtr.Zero, end);
        return dpi;
    }

    static void PumpUntil(Func<bool> condition)
    {
        for (int i = 0; i < 150; i++)
        {
            Application.DoEvents();
            if (condition()) return;
            System.Threading.Thread.Sleep(20);
        }
        throw new Exception("The screen selection did not open or close.");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static int Run(string[] args)
    {
        var executable = Assembly.LoadFrom(args[0]);
        using (var form = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow", true), true))
        {
            form.CreateControl();
            Size expected = form.ClientSize;
            Console.WriteLine("Before handle: {0} / {1}", form.Size, form.ClientSize);
            var paste = form.Controls.OfType<Button>().Single(button => button.Text == "Вставить");
            Console.WriteLine("After handle: {0} / {1} (DPI {2})", form.Size, form.ClientSize, GetDpiForWindow(form.Handle));
            form.Location = new Point(-10000, -10000);
            form.Show();
            Application.DoEvents();
            if (form.ClientSize != expected)
                throw new Exception("Windows widened the shown monitor.");
            Console.WriteLine("Shown monitor: {0}; no right-side gap.", form.ClientSize);
            if (SendMessage(paste.Handle, 0x0021, form.Handle, IntPtr.Zero).ToInt32() != 3)
                throw new Exception("Clicking Paste can activate the monitor.");
            Console.WriteLine("Paste button returns MA_NOACTIVATE.");
            var helper = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ScreenTranslator");
            var coordinates = helper.GetType("CaptureCoordinates", true);
            var guardType = helper.GetType("WidgetWindowBounds", true);
            var translation = form.Controls.OfType<Button>().Single(button => button.AccessibleName == "Активное окно");
            using (var icon = new Bitmap(translation.Width, translation.Height))
                translation.DrawToBitmap(icon, new Rectangle(Point.Empty, translation.Size));
            Rectangle before, after;
            using ((IDisposable)Activator.CreateInstance(coordinates, true))
            {
                if (!GetWindowRect(form.Handle, out before)) throw new Exception("Missing original window bounds.");
                using ((IDisposable)Activator.CreateInstance(guardType, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { form }, null))
                    SetWindowPos(form.Handle, IntPtr.Zero, -8000, -8000, 40, 60, 0x14);
                if (!GetWindowRect(form.Handle, out after) || after != before)
                    throw new Exception("Capture did not restore the physical widget position and dimensions.");
            }
            var appearanceType = helper.GetType("MonitorAppearance", true);
            const BindingFlags appearanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            var translator = NativeWindow.FromHandle(form.Handle);
            if (translator == null || translator.GetType().Name != "ScreenTranslator")
                throw new Exception("Translation controller is missing.");
            object appearance = translator.GetType().GetField("appearance", appearanceFlags).GetValue(translator);
            foreach (int shape in new[] { 1, 2 })
            {
                appearanceType.GetField("shape", appearanceFlags).SetValue(appearance, shape);
                appearanceType.GetMethod("Apply", appearanceFlags).Invoke(appearance, null);
                Rectangle physical;
                using ((IDisposable)Activator.CreateInstance(coordinates, true))
                    if (!GetWindowRect(form.Handle, out physical)) throw new Exception("Missing shaped window bounds.");
                int w = physical.Width - physical.X, h = physical.Height - physical.Y;
                if (form.Region == null || !form.Region.IsVisible(w - 3, h / 2) ||
                    !form.Region.IsVisible(w / 2, h - 3) || form.Region.IsVisible(0, 0))
                    throw new Exception("Rounded or chamfered region clips the metrics or footer.");
            }
            Console.WriteLine("Passed rounded and chamfered bounds at the real desktop scale.");
            Console.WriteLine("Passed rendering the translation icon and restoring physical widget bounds.");
            IntPtr initialContext = GetThreadDpiAwarenessContext();
            using ((IDisposable)Activator.CreateInstance(coordinates, true))
            {
                var screen = (Rectangle)coordinates.GetProperty("VirtualScreen",
                    BindingFlags.Static | BindingFlags.NonPublic).GetValue(null, null);
                var selectionType = helper.GetType("ScreenSelection", true);
                var source = new Bitmap(screen.Width, screen.Height);
                source.SetResolution(96, 96);
                source.SetPixel(250, 140, Color.Red);
                source.SetPixel(275, 160, Color.Red);
                var instructionPixel = new Point(screen.Width / 2 - 60, 25);
                source.SetPixel(instructionPixel.X, instructionPixel.Y, Color.Magenta);
                using (var selection = (Form)Activator.CreateInstance(selectionType, BindingFlags.Instance |
                    BindingFlags.NonPublic, null, new object[] { screen, source }, null))
                {
                    if (selection.Bounds != screen || selection.ClientSize != screen.Size)
                        throw new Exception("Capture overlay does not match the physical desktop.");
                    var handle = selection.Handle;
                    if (selection.Bounds != screen || selection.ClientSize != screen.Size)
                        throw new Exception("Native capture overlay does not match the physical desktop.");
                    var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    using (var preview = new Bitmap(screen.Width, screen.Height))
                    {
                        using (var graphics = Graphics.FromImage(preview))
                        using (var painting = new PaintEventArgs(graphics, screen))
                            selectionType.GetMethod("OnPaint", flags).Invoke(selection, new object[] { painting });
                        if (preview.GetPixel(instructionPixel.X, instructionPixel.Y).ToArgb() == Color.Magenta.ToArgb())
                            throw new Exception("Selection instruction was not drawn over the frozen image.");
                    }
                    selectionType.GetMethod("OnMouseDown", flags).Invoke(selection,
                        new object[] { new MouseEventArgs(MouseButtons.Left, 1, 250, 140, 0) });
                    selectionType.GetMethod("OnMouseUp", flags).Invoke(selection,
                        new object[] { new MouseEventArgs(MouseButtons.Left, 1, 340, 210, 0) });
                    using (var crop = (Bitmap)selectionType.GetMethod("CopySelection", flags).Invoke(selection, null))
                    {
                        if (crop.Size != new Size(90, 70) || crop.GetPixel(0, 0).ToArgb() != Color.Red.ToArgb())
                            throw new Exception("Selection displaced or scaled.");
                    }
                    selectionType.GetMethod("OnMouseDown", flags).Invoke(selection,
                        new object[] { new MouseEventArgs(MouseButtons.Left, 1, instructionPixel.X, instructionPixel.Y, 0) });
                    selectionType.GetMethod("OnMouseUp", flags).Invoke(selection,
                        new object[] { new MouseEventArgs(MouseButtons.Left, 1, instructionPixel.X + 20, instructionPixel.Y + 20, 0) });
                    using (var rapid = (Bitmap)selectionType.GetMethod("CopySelection", flags).Invoke(selection, null))
                        if (rapid.GetPixel(0, 0).ToArgb() != Color.Magenta.ToArgb())
                            throw new Exception("Selection instruction leaked into the screenshot.");
                    selectionType.GetMethod("OnMouseDown", flags).Invoke(selection,
                        new object[] { new MouseEventArgs(MouseButtons.Left, 1, 250, 140, 0) });
                    selectionType.GetMethod("OnMouseUp", flags).Invoke(selection,
                        new object[] { new MouseEventArgs(MouseButtons.Left, 1, 340, 210, 0) });
                    foreach (int dpi in new[] { 96, 120, 144, 192 })
                    using (var rendered = new Bitmap(screen.Width, screen.Height))
                    {
                        rendered.SetResolution(dpi, dpi);
                        using (var graphics = Graphics.FromImage(rendered))
                        using (var painting = new PaintEventArgs(graphics, screen))
                            selectionType.GetMethod("OnPaint", flags).Invoke(selection, new object[] { painting });
                        if (rendered.GetPixel(275, 160).ToArgb() != Color.Red.ToArgb())
                            throw new Exception("Screenshot shifted at DPI " + dpi);
                        Console.WriteLine("Screenshot rendering and position match at {0}%.", dpi * 100 / 96);
                    }
                    Console.WriteLine("Desktop {0}, overlay DPI {1}; selected pixels match the cursor.", screen,
                        GetDpiForWindow(handle));
                }
            }
            if (!AreDpiAwarenessContextsEqual(initialContext, GetThreadDpiAwarenessContext()))
                throw new Exception("Monitor UI context changed.");
            var boundsBeforeSpeech = form.Bounds;
            var childrenBeforeSpeech = form.Controls.Cast<Control>().Select(control => control.Bounds).ToArray();
            translator.GetType().GetMethod("Speak", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(translator, null);
            Application.DoEvents();
            if (!form.Visible || form.Bounds != boundsBeforeSpeech ||
                !childrenBeforeSpeech.SequenceEqual(form.Controls.Cast<Control>().Select(control => control.Bounds)))
                throw new Exception("Speech feedback resized, moved or hid the widget.");
            var speechHint = Application.OpenForms.Cast<Form>().SingleOrDefault(window => window.GetType().Name == "HintPopup");
            if (speechHint == null || !speechHint.Visible)
                throw new Exception("Speech feedback did not appear without a modal dialog.");
            Console.WriteLine("Missing speech input shows a non-modal hint without changing the widget.");
            paste.PerformClick();
            Application.DoEvents();
            if (!form.Visible || form.Bounds != boundsBeforeSpeech ||
                !childrenBeforeSpeech.SequenceEqual(form.Controls.Cast<Control>().Select(control => control.Bounds)) ||
                !speechHint.Visible || !speechHint.Controls[0].Text.Contains("Сначала сделайте скриншот"))
                throw new Exception("Pasting without a screenshot changed the widget or failed to explain the error.");
            try
            {
                translator.GetType().GetMethod("CaptureWindow", appearanceFlags)
                    .Invoke(translator, new object[] { 0, IntPtr.Zero, Rectangle.Empty });
                throw new Exception("Missing active window led to a capture.");
            }
            catch (TargetInvocationException error)
            {
                if (!(error.InnerException is InvalidOperationException) ||
                    !error.InnerException.Message.Contains("активное окно")) throw;
            }
            Console.WriteLine("Checked paste without a screenshot and rejection of an unavailable active window.");
            var stableType = translator.GetType().GetNestedType("StableWidget", BindingFlags.NonPublic);
            using ((IDisposable)Activator.CreateInstance(coordinates, true))
            {
                Rectangle lockedBounds, attemptedBounds;
                GetWindowRect(form.Handle, out lockedBounds);
                using ((IDisposable)Activator.CreateInstance(stableType, appearanceFlags, null, new object[] { translator }, null))
                {
                    if (!SetWindowPos(form.Handle, IntPtr.Zero, -8000, -8000, 40, 60, 0x14) ||
                        !GetWindowRect(form.Handle, out attemptedBounds) || lockedBounds != attemptedBounds)
                        throw new Exception("Windows changed the widget bounds during speech.");
                }
            }
            Console.WriteLine("The widget rejects an attempted native move and resize during speech.");
            using (var notification = (Form)Activator.CreateInstance(helper.GetType("ScreenshotNotice"),
                appearanceFlags, null, new object[] { "Тестовая папка" }, null))
            {
                notification.Show();
                Application.DoEvents();
                if (!form.Visible || form.Bounds != boundsBeforeSpeech ||
                    !childrenBeforeSpeech.SequenceEqual(form.Controls.Cast<Control>().Select(control => control.Bounds)))
                    throw new Exception("Showing the screenshot notification changed the widget layout.");
            }
            Console.WriteLine("Screenshot notification leaves the widget layout unchanged.");
            CheckSelectionButtons(form, translator, Path.GetFullPath(args[1]));
            form.Close();
        }
        return 0;
    }
}
