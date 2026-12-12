using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

static class CheckAppearance
{
    [STAThread]
    static int Main(string[] args)
    {
        var executable = Assembly.LoadFrom(args[0]);
        using (var form = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow", true), true))
        {
            if (!form.ContextMenuStrip.Items.Cast<ToolStripItem>().Any(item => item.Text == "Настройки…"))
                throw new Exception("Settings menu is missing.");
            var helper = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ScreenTranslator");
            var type = helper.GetType("MonitorAppearance", true);
            const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
            object appearance = Activator.CreateInstance(type, Instance, null, new object[] { form }, null);
            var colors = new System.Collections.Generic.HashSet<Color>();
            for (int i = 0; i < 5; i++)
            {
                type.GetField("theme", Instance).SetValue(appearance, i);
                type.GetMethod("Apply", Instance).Invoke(appearance, null);
                colors.Add(form.BackColor);
                VerifyPaint(form);
            }
            if (colors.Count != 5) throw new Exception("Five distinct designs were not applied.");
            foreach (int scale in new[] { 75, 85, 100, 125, 150 })
            {
                type.GetField("scale", Instance).SetValue(appearance, scale);
                type.GetMethod("Apply", Instance).Invoke(appearance, null);
                if (form.ClientSize.Width != (65 * scale + 50) / 100 ||
                    form.Controls.OfType<Button>().Any(button => !form.ClientRectangle.Contains(button.Bounds)))
                    throw new Exception("Control outside widget at internal scale " + scale);
                foreach (int theme in new[] { 0, 1, 0, 1, 2, 3, 4 })
                {
                    type.GetField("theme", Instance).SetValue(appearance, theme);
                    type.GetMethod("Apply", Instance).Invoke(appearance, null);
                    VerifyPaint(form);
                }
                Console.WriteLine("Five controls fit at widget scale {0}%.", scale);
            }
            type.GetField("scale", Instance).SetValue(appearance, 100);
            type.GetField("compact", Instance).SetValue(appearance, true);
            type.GetField("visible", Instance).SetValue(appearance, 1 << 0 | 1 << 7);
            type.GetMethod("Apply", Instance).Invoke(appearance, null);
            if (form.ClientSize != new Size(65, 34))
                throw new Exception("Hidden rows and buttons did not collapse.");
            form.Close();
        }
        Console.WriteLine("Passed five selectable themes, settings menu and compact layout with hidden elements.");
        return 0;
    }

    static void VerifyPaint(Form form)
    {
        foreach (Control control in form.Controls)
        {
            using (var image = new Bitmap(control.Width, control.Height))
            using (var graphics = Graphics.FromImage(image))
            using (var paint = new PaintEventArgs(graphics, control.ClientRectangle))
            {
                if (control.Font.GetHeight(graphics) <= 0) throw new Exception("Invalid control font.");
                if (control is Button)
                    control.GetType().GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(control, new object[] { paint });
            }
        }
    }
}
