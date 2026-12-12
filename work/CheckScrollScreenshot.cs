using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

static class CheckScrollScreenshot
{
    const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Width = 318, ViewHeight = 166;

    static int Main(string[] args)
    {
        try
        {
            var helper = LoadHelper(args[0]);
            Type stitcher = helper.GetType("ScrollScreenshotStitcher", true);
            using (var page = MakePage(620, 5244))
            using (var unrelated = MakePage(ViewHeight, 6031))
            {
                CheckSingleFrame(stitcher, page);
                CheckSeries(stitcher, page, unrelated);
                CheckLimit(stitcher, page);
            }
            CheckRepeatedStripes(stitcher);
            CheckSparsePage(stitcher);
            CheckToolbarPlacement(helper.GetType("ScrollScreenshotSession", true));
            Console.WriteLine("Passed pixel-exact stitching, no-scroll capture, duplicate frames, rejected jumps, and recovery.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void CheckLimit(Type stitcher, Bitmap page)
    {
        using (var initial = View(page, 0))
        using (var shifted = View(page, 63))
        using (var capture = NewStitcher(stitcher, initial))
        {
            // Put the accumulator at the limit without allocating a 24,000-row result.
            var height = stitcher.GetField("totalHeight", Internal);
            height.SetValue(capture, 24000);
            Expect(stitcher, capture, shifted, "Limit");
            if ((int)height.GetValue(capture) != 24000)
                throw new Exception("A frame modified the accumulated height beyond the limit.");
            height.SetValue(capture, ViewHeight);
            using (var result = Finish(stitcher, capture))
                AssertBitmap(page, result, ViewHeight);
        }
        Console.WriteLine("Passed maximum-height handling without adding partial pixels.");
    }

    static void CheckRepeatedStripes(Type stitcher)
    {
        using (var page = new Bitmap(Width, 260, PixelFormat.Format24bppRgb))
        {
            using (var graphics = Graphics.FromImage(page))
            {
                graphics.Clear(Color.White);
                for (int y = 0; y < page.Height; y += 11)
                    graphics.FillRectangle(Brushes.DarkSlateGray, 0, y, page.Width, 3);
            }
            using (var initial = View(page, 0))
            using (var identical = View(page, 33))
            using (var ambiguous = View(page, 7))
            using (var capture = NewStitcher(stitcher, initial))
            {
                Expect(stitcher, capture, identical, "Duplicate");
                Expect(stitcher, capture, ambiguous, "NoOverlap");
                using (var result = Finish(stitcher, capture))
                    AssertBitmap(page, result, ViewHeight);
            }
        }
        Console.WriteLine("Passed exact duplicate and refusal to guess an ambiguous offset on periodic stripes.");
    }

    static void CheckSparsePage(Type stitcher)
    {
        using (var page = new Bitmap(Width, 320, PixelFormat.Format24bppRgb))
        {
            using (var graphics = Graphics.FromImage(page))
            using (var font = new Font("Segoe UI", 9, GraphicsUnit.Pixel))
            {
                graphics.Clear(Color.White);
                graphics.DrawString("Scroll screenshot: a sparse chat page.", font, Brushes.Black, 18, 19);
                graphics.DrawString("Friday, 14:06. Saved as one image.", font, Brushes.Black, 140, 67);
                graphics.DrawString("One more short reply below a long gap.", font, Brushes.Black, 18, 132);
                graphics.DrawString("Then we received two extra responses.", font, Brushes.Black, 104, 189);
                graphics.DrawString("Last message of the visible thread.", font, Brushes.Black, 26, 240);
            }
            using (var initial = View(page, 0))
            using (var first = View(page, 46))
            using (var second = View(page, 110))
            using (var capture = NewStitcher(stitcher, initial))
            {
                Expect(stitcher, capture, first, "Appended");
                Expect(stitcher, capture, second, "Appended");
                using (var result = Finish(stitcher, capture))
                    AssertBitmap(page, result, ViewHeight + 110);
            }
        }
        Console.WriteLine("Passed pixel-exact stitching on a sparse page with small text and large white gaps.");
    }

    static Assembly LoadHelper(string executable)
    {
        var host = Assembly.LoadFrom(executable);
        using (var resource = host.GetManifestResourceStream("ScreenTranslator.dll"))
        using (var data = new MemoryStream())
        {
            resource.CopyTo(data);
            return Assembly.Load(data.ToArray());
        }
    }

    static void CheckToolbarPlacement(Type session)
    {
        var place = session.GetMethod("PlaceControls", BindingFlags.Static | BindingFlags.NonPublic);
        var work = new Rectangle(-1920, -180, 1920, 1000);
        var controls = new Size(305, 83);
        foreach (var viewport in new[] {
            new Rectangle(-1500, 100, 650, 400),
            new Rectangle(-1500, 150, 650, 670),
            new Rectangle(-1900, -174, 940, 988),
            new Rectangle(-900, -174, 895, 988)
        })
        {
            Point location = (Point)place.Invoke(null, new object[] { viewport, controls, work });
            var toolbar = new Rectangle(location, controls);
            if (!work.Contains(toolbar) || viewport.IntersectsWith(toolbar))
                throw new Exception("Toolbar overlaps a viewport despite adjacent room: " + viewport);
        }
        Console.WriteLine("Passed toolbar placement outside the viewport on a negative-coordinate monitor.");
    }

    static void CheckSingleFrame(Type stitcher, Bitmap page)
    {
        using (var initial = View(page, 0))
        using (var capture = NewStitcher(stitcher, initial))
        using (var result = Finish(stitcher, capture))
        {
            AssertBitmap(page, result, ViewHeight);
            if (ReferenceEquals(initial, result))
                throw new Exception("Finish must return a bitmap independent of the source frame.");
        }
    }

    static void CheckSeries(Type stitcher, Bitmap page, Bitmap unrelated)
    {
        using (var initial = View(page, 0))
        using (var first = View(page, 63))
        using (var second = View(page, 119))
        using (var jump = View(page, 401))
        {
            using (var capture = NewStitcher(stitcher, initial))
            {
                Expect(stitcher, capture, initial, "Duplicate");
                Expect(stitcher, capture, first, "Appended");
                Expect(stitcher, capture, first, "Duplicate");
                Expect(stitcher, capture, initial, "NoOverlap");
                Expect(stitcher, capture, jump, "NoOverlap");
                Expect(stitcher, capture, unrelated, "NoOverlap");
                Expect(stitcher, capture, second, "Appended");
                using (var result = Finish(stitcher, capture))
                    AssertBitmap(page, result, ViewHeight + 119);
            }
            CheckSource(page, initial, 0);
            CheckSource(page, first, 63);
            CheckSource(page, second, 119);
            CheckSource(page, jump, 401);
        }
    }

    static IDisposable NewStitcher(Type stitcher, Bitmap initial)
    {
        return (IDisposable)Activator.CreateInstance(stitcher, Internal, null, new object[] { initial }, null);
    }

    static Bitmap Finish(Type stitcher, IDisposable capture)
    {
        return (Bitmap)stitcher.GetMethod("Finish", Internal).Invoke(capture, null);
    }

    static void Expect(Type stitcher, IDisposable capture, Bitmap frame, string expected)
    {
        var state = stitcher.GetMethod("Add", Internal).Invoke(capture, new object[] { frame }).ToString();
        if (state != expected)
            throw new Exception("Expected " + expected + ", got " + state + ".");
    }

    static Bitmap View(Bitmap page, int start)
    {
        return page.Clone(new Rectangle(0, start, Width, ViewHeight), PixelFormat.Format24bppRgb);
    }

    static Bitmap MakePage(int height, int seed)
    {
        var page = new Bitmap(Width, height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(page))
        {
            var random = new Random(seed);
            graphics.Clear(Color.FromArgb(238, 239, 242));
            for (int row = 0; row < height; row += 11)
            {
                using (var panel = new SolidBrush(Color.FromArgb(105 + random.Next(140),
                    105 + random.Next(140), 105 + random.Next(140))))
                    graphics.FillRectangle(panel, 0, row, Width, 8);
                for (int column = 2; column < Width; column += 15)
                {
                    int shade = random.Next(25, 210);
                    using (var ink = new SolidBrush(Color.FromArgb(shade, shade, shade)))
                        graphics.FillRectangle(ink, column, row + random.Next(1, 4), random.Next(3, 11), random.Next(2, 6));
                }
            }
        }
        return page;
    }

    static void AssertBitmap(Bitmap source, Bitmap result, int expectedHeight)
    {
        if (result.Width != Width || result.Height != expectedHeight)
            throw new Exception("Unexpected output dimensions: " + result.Size + ".");
        CheckSource(source, result, 0);
    }

    static void CheckSource(Bitmap source, Bitmap frame, int offset)
    {
        for (int y = 0; y < frame.Height; y++)
            for (int x = 0; x < frame.Width; x++)
                if (frame.GetPixel(x, y).ToArgb() != source.GetPixel(x, y + offset).ToArgb())
                    throw new Exception("Unexpected pixel at (" + x + ", " + y + "), source offset " + offset + ".");
    }
}
