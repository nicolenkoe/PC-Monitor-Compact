using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class CheckTranslationWindow
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [STAThread]
    static int Main(string[] args)
    {
        var executable = Assembly.LoadFrom(args[0]);
        using (var main = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow", true), true))
        {
            var handle = main.Handle;
            bool closed = false;
            main.FormClosed += (s, e) => closed = true;
            var helper = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ScreenTranslator");
            var resultType = helper.GetType("TranslationResult", true);
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
            foreach (int scale in new[] { 75, 85, 100, 125, 150 })
            {
                var appearanceType = helper.GetType("MonitorAppearance", true);
                object appearance = Activator.CreateInstance(appearanceType, Flags, null, new object[] { main }, null);
                appearanceType.GetField("scale", Flags).SetValue(appearance, scale);
                appearanceType.GetMethod("Apply", Flags).Invoke(appearance, null);
                using (var result = (Form)Activator.CreateInstance(resultType, Flags, null, new object[] { (Action)(() => {}) }, null))
                {
                    if (result.ClientSize != new Size(520, 265) || result.Font.Size < 12)
                        throw new Exception("Translation text shrank with the widget.");
                    result.Owner = main;
                    var resultHandle = result.Handle;
                    result.MinimumSize = result.SizeFromClientSizeForTest(new Size(330, 150));
                    result.ClientSize = new Size(330, 150);
                    var layout = result.Controls.OfType<TableLayoutPanel>().Single();
                    var toolbar = layout.Controls.OfType<TableLayoutPanel>().Single();
                    var buttons = toolbar.Controls.OfType<Button>().OrderBy(button => button.Left).ToArray();
                    if (buttons.Length != 3 || buttons.Any(button =>
                        !toolbar.ClientRectangle.Contains(button.Bounds) ||
                        button.Width < TextRenderer.MeasureText(button.Text, button.Font).Width) ||
                        buttons[0].Right > buttons[1].Left || buttons[1].Right > buttons[2].Left)
                        throw new Exception("Translation toolbar overlaps at widget scale " + scale);
                    SendMessage(resultHandle, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    if (!result.IsDisposed || closed || main.IsDisposed || main.Handle != handle)
                        throw new Exception("Closing translation also affected the monitor.");
                }
                Console.WriteLine("Translation size, buttons and separate close passed at widget scale {0}%.", scale);
            }
            main.Close();
        }
        return 0;
    }

    static Size SizeFromClientSizeForTest(this Form form, Size client)
    {
        return form.Size - form.ClientSize + client;
    }
}
