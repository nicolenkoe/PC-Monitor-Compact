using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

static class CheckScreenshot
{
    [STAThread]
    static int Main(string[] args)
    {
        var executable = Assembly.LoadFrom(args[0]);
        using (var form = (Form)Activator.CreateInstance(executable.GetType("MonitorWindow", true), true))
        {
            if (form.ClientSize.IsEmpty || form.Controls.OfType<Button>().Count() != 6)
                throw new InvalidOperationException("Unexpected overlay layout.");
            var helper = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "ScreenTranslator");
            var capture = helper.GetType("ScreenshotClipboard", true);
            const BindingFlags Methods = BindingFlags.Static | BindingFlags.NonPublic;
            using (var source = new Bitmap(200, 150))
            {
                source.SetPixel(20, 10, Color.Red);
                using (var cropped = source.Clone(new Rectangle(20, 10, 70, 50), source.PixelFormat))
                {
                    string path = (string)capture.GetMethod("Save", Methods).Invoke(null, new object[] { cropped, args[1] });
                    using (var image = new Bitmap(path))
                    using (var png = new MemoryStream(File.ReadAllBytes(path)))
                    {
                        if (image.Size != new Size(70, 50) || image.GetPixel(0, 0).ToArgb() != Color.Red.ToArgb())
                            throw new InvalidOperationException("Invalid saved PNG.");
                        var data = (DataObject)capture.GetMethod("CreateData", Methods)
                            .Invoke(null, new object[] { path, image, png });
                        if (!data.ContainsImage() || !data.GetDataPresent("PNG") || data.GetFileDropList()[0] != path)
                            throw new InvalidOperationException("Clipboard formats missing.");
                    }
                }
            }
            form.Close();
        }
        Console.WriteLine("Passed compact layout, PNG crop and clipboard payload (bitmap, PNG and file).");
        return 0;
    }
}
