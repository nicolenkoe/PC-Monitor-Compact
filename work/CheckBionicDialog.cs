using System;
using System.Drawing;
using System.Reflection;

static class CheckBionicDialog
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var exe = Assembly.LoadFrom(args[0]);
            using (var stream = exe.GetManifestResourceStream("ScreenTranslator.dll"))
            using (var buffer = new System.IO.MemoryStream())
            {
                stream.CopyTo(buffer);
                var helper = Assembly.Load(buffer.ToArray());
                const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
                var detector = helper.GetType("BionicDialogBounds").GetMethod("FindWelcomePanel", Flags);
                var textOnly = helper.GetType("BionicDialogBounds").GetMethod("FindWelcomeText", Flags);
                using (var screenshot = new Bitmap(args[1]))
                using (var foreground = screenshot.Clone(new Rectangle(520, 0, 2400, 1439), screenshot.PixelFormat))
                {
                    var crop = (Rectangle)detector.Invoke(null, new object[] { foreground });
                    Console.WriteLine("Dialog on reported screenshot: " + crop);
                    if (Math.Abs(crop.X - 600) > 40 || Math.Abs(crop.Y - 120) > 40 ||
                        Math.Abs(crop.Right - 1800) > 45 || Math.Abs(crop.Bottom - 1320) > 65)
                        throw new Exception("Crop does not match the reported Bionic dialog.");
                    var textCrop = (Rectangle)textOnly.Invoke(null, new object[] { foreground });
                    Console.WriteLine("Text area only: " + textCrop);
                    if (textCrop.Y < 835 || textCrop.Y > 885 || textCrop.Bottom != crop.Bottom)
                        throw new Exception("Decorative artwork was not removed from Bionic OCR.");
                }
                if (args.Length > 2)
                    using (var screenshot = new Bitmap(args[2]))
                    using (var foreground = screenshot.Clone(new Rectangle(505, 0, 2400, 1423), screenshot.PixelFormat))
                    {
                        var crop = (Rectangle)textOnly.Invoke(null, new object[] { foreground });
                        Console.WriteLine("Second onboarding page: " + crop);
                        if (Math.Abs(crop.X - 600) > 40 || Math.Abs(crop.Y - 120) > 40 ||
                            Math.Abs(crop.Right - 1800) > 45 || Math.Abs(crop.Bottom - 1320) > 65)
                            throw new Exception("Crop does not match the second onboarding page.");
                    }
                using (var plain = new Bitmap(600, 400))
                {
                    using (var graphics = Graphics.FromImage(plain)) graphics.Clear(Color.White);
                    if ((Rectangle)detector.Invoke(null, new object[] { plain }) != Rectangle.Empty)
                        throw new Exception("Detected a dialog on a solid background.");
                }
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
