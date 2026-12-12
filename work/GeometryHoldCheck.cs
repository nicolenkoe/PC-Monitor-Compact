using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class GeometryHoldCheck
{
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);

    internal struct Rect
    {
        internal int Left, Top, Right, Bottom;
        internal bool Same(Rect other)
        {
            return Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
        }
        public override string ToString()
        {
            return (Right - Left) + "x" + (Bottom - Top) + " @ " + Left + "," + Top;
        }
    }

    [STAThread]
    static void Main()
    {
        SetThreadDpiAwarenessContext(new IntPtr(-1));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Probe());
    }

    internal sealed class Probe : Form
    {
        readonly Label value = new Label { Text = "99%", AutoSize = false, Bounds = new Rectangle(8, 8, 68, 36) };
        Rect start;

        internal Probe()
        {
            Text = "Geometry hold check";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(130, 312);
            Location = new Point(900, 40);
            Controls.Add(value);
            ShowInTaskbar = false;
        }

        protected override void WndProc(ref Message message)
        {
            if (WidgetUiCoordinates.Block(ref message, false)) return;
            base.WndProc(ref message);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            BeginInvoke(new Action(Run));
        }

        void Run()
        {
            GetWindowRect(Handle, out start);
            Rect origin = start;
            uint dpi = GetDpiForWindow(Handle);
            var report = new StringBuilder();
            report.AppendLine("dpi=" + dpi);
            report.AppendLine("start=" + origin + " label=" + value.Width + "x" + value.Height);
            report.AppendLine("rewrite=" + RewriteBounds());
            string blockedMove = TryMove(true);
            string openMove = TryMove(false);
            report.AppendLine("blocked-move=" + blockedMove);
            report.AppendLine("open-move=" + openMove);
            string opened = Shift(false, report);
            report.AppendLine("open=" + opened);
            Rect repaired;
            GetWindowRect(Handle, out repaired);
            report.AppendLine("after-repair=" + repaired);
            string held = Shift(true, report);
            report.AppendLine("held=" + held);
            WidgetUiCoordinates.Holds++;
            try
            {
                using (var bounds = new WidgetWindowBounds(this))
                {
                    SetThreadDpiAwarenessContext(new IntPtr(-4));
                    using (new WidgetUiCoordinates()) { }
                    value.Text = "98%";
                    WidgetUiCoordinates.ReassertUnaware();
                }
            }
            finally { WidgetUiCoordinates.Holds--; }
            Rect during;
            GetWindowRect(Handle, out during);
            report.AppendLine("bounds=" + during + " label=" + value.Width + "x" + value.Height);
            bool heldKept = held.StartsWith(origin.ToString());
            bool boundsKept = during.Same(origin) && repaired.Same(origin);
            bool pass = blockedMove.StartsWith("272x682") && openMove.StartsWith("136x") &&
                heldKept && boundsKept;
            report.AppendLine(pass ? "PASS" : "FAIL");
            string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "geometry-hold-check.txt");
            System.IO.File.WriteAllText(path, report.ToString());
            Console.Write(report);
            Close();
        }

        string TryMove(bool hold)
        {
            if (hold) WidgetUiCoordinates.Holds++;
            try
            {
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                Rect physical;
                GetWindowRect(Handle, out physical);
                int width = physical.Right - physical.Left;
                int height = physical.Bottom - physical.Top;
                SetWindowPos(Handle, IntPtr.Zero, physical.Left / 2, physical.Top / 2,
                    Math.Max(1, width / 2), Math.Max(1, height / 2), 0x0014);
                Rect after;
                GetWindowRect(Handle, out after);
                return after.ToString();
            }
            finally
            {
                if (hold) WidgetUiCoordinates.Holds--;
                WidgetUiCoordinates.ReassertUnaware();
                WidgetUiCoordinates.Permit(() => SetWindowPos(Handle, IntPtr.Zero, start.Left, start.Top,
                    start.Right - start.Left, start.Bottom - start.Top, 0x0014));
            }
        }

        string RewriteBounds()
        {
            WidgetUiCoordinates.AllowMove = true;
            try
            {
                SetThreadDpiAwarenessContext(new IntPtr(-4));
                Rectangle bounds = Bounds;
                Bounds = bounds;
                value.Text = "100%";
                Rect physical;
                GetWindowRect(Handle, out physical);
                WidgetUiCoordinates.ReassertUnaware();
                Rect after;
                GetWindowRect(Handle, out after);
                return "cached=" + bounds.Width + "x" + bounds.Height + " @" + bounds.X + "," + bounds.Y +
                    " physical=" + physical + " after=" + after;
            }
            finally
            {
                WidgetUiCoordinates.AllowMove = false;
                WidgetUiCoordinates.ReassertUnaware();
                WidgetUiCoordinates.Permit(() => SetWindowPos(Handle, IntPtr.Zero, start.Left, start.Top,
                    start.Right - start.Left, start.Bottom - start.Top, 0x0014));
            }
        }

        string Shift(bool hold, StringBuilder report)
        {
            if (hold) WidgetUiCoordinates.Holds++;
            try
            {
                IntPtr switched = SetThreadDpiAwarenessContext(new IntPtr(-4));
                Rect physical;
                GetWindowRect(Handle, out physical);
                report.AppendLine((hold ? "held" : "open") + "-physical=" + physical +
                    " dpi=" + GetDpiForWindow(Handle) + " switched=" + switched +
                    " unaware=" + WidgetUiCoordinates.ThreadIsUnaware);
                using (new WidgetUiCoordinates()) { }
                WidgetUiCoordinates.ReassertUnaware();
                Rect now;
                GetWindowRect(Handle, out now);
                return now + " label=" + value.Width + "x" + value.Height +
                    " unaware=" + WidgetUiCoordinates.ThreadIsUnaware;
            }
            finally
            {
                if (hold) WidgetUiCoordinates.Holds--;
                WidgetUiCoordinates.ReassertUnaware();
                WidgetUiCoordinates.Permit(() => SetWindowPos(Handle, IntPtr.Zero, start.Left, start.Top,
                    start.Right - start.Left, start.Bottom - start.Top, 0x0014));
            }
        }
    }
}
