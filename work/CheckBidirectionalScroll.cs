using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

static class CheckBidirectionalScroll
{
    const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Width = 260;
    const int Height = 166;

    static int Main(string[] args)
    {
        try
        {
            Type type = LoadStitcher(args[0]);
            using (var page = MakePage(620, 2331))
            using (var unrelated = MakePage(Height, 9031))
            using (var initial = View(page, 100))
            using (var stitcher = (IDisposable)Activator.CreateInstance(type, Internal, null,
                new object[] { initial }, null))
            {
                string rejected = (string)type.GetMethod("Add", Internal).Invoke(stitcher, new object[] { unrelated }).ToString();
                if (rejected != "NoOverlap") throw new Exception("Unrelated frame was not rejected.");
                AssertResult(type, stitcher, page, 100, 100 + Height);
                VerifyStep(type, stitcher, page, 60, 60, 100 + Height);
                VerifyStep(type, stitcher, page, 125, 60, 125 + Height);
                VerifyStep(type, stitcher, page, 35, 35, 125 + Height);
                VerifyStep(type, stitcher, page, 125, 35, 125 + Height);
                VerifyStep(type, stitcher, page, 125, 35, 125 + Height);
                VerifyStep(type, stitcher, page, 175, 35, 175 + Height);
                using (var nonoverlap = View(page, 427))
                {
                    if (type.GetMethod("Add", Internal).Invoke(stitcher, new object[] { nonoverlap }).ToString() != "NoOverlap")
                        throw new Exception("An out-of-range jump was not rejected.");
                    AssertResult(type, stitcher, page, 35, 175 + Height);
                }
                VerifyStep(type, stitcher, page, 110, 35, 175 + Height);
                VerifyStep(type, stitcher, page, 25, 25, 175 + Height);
            }
            Console.WriteLine("Passed pixel-exact turns, revisit without duplication, and recovery after unrelated frames.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static Type LoadStitcher(string filename)
    {
        using (var resource = Assembly.LoadFrom(filename).GetManifestResourceStream("ScreenTranslator.dll"))
        using (var data = new MemoryStream())
        {
            resource.CopyTo(data);
            return Assembly.Load(data.ToArray()).GetType("ScrollScreenshotStitcher", true);
        }
    }

    static void VerifyStep(Type type, object stitcher, Bitmap page, int offset, int first, int end)
    {
        using (var frame = View(page, offset))
        {
            type.GetMethod("Add", Internal).Invoke(stitcher, new object[] { frame });
            AssertResult(type, stitcher, page, first, end);
        }
    }

    static void AssertResult(Type type, object stitcher, Bitmap page, int first, int end)
    {
        using (var actual = (Bitmap)type.GetMethod("Finish", Internal).Invoke(stitcher, null))
        {
            if (actual.Width != Width || actual.Height != end - first)
                throw new Exception("Expected output range " + first + ".." + end + ", actual height " + actual.Height);
            for (int y = 0; y < actual.Height; y++)
                for (int x = 0; x < Width; x++)
                    if (actual.GetPixel(x, y).ToArgb() != page.GetPixel(x, first + y).ToArgb())
                        throw new Exception("Pixel mismatch at " + x + "," + y + " for output range " + first + ".." + end);
        }
    }

    static Bitmap View(Bitmap page, int offset)
    {
        return page.Clone(new Rectangle(0, offset, Width, Height), PixelFormat.Format24bppRgb);
    }

    static Bitmap MakePage(int height, int seed)
    {
        var bitmap = new Bitmap(Width, height, PixelFormat.Format24bppRgb);
        var rng = new Random(seed);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.White);
            for (int y = 1; y < height; y += 3)
                for (int x = 0; x < Width; x += 8)
                {
                    int color = rng.Next(45, 245);
                    using (var brush = new SolidBrush(Color.FromArgb(color, color, color)))
                        graphics.FillRectangle(brush, x, y, 7, rng.Next(1, 4));
                }
        }
        return bitmap;
    }
}
