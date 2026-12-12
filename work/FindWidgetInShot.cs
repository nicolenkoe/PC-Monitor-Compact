using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

static class FindWidgetInShot
{
    static void Main(string[] args)
    {
        using (var bitmap = new Bitmap(args[0]))
        {
            Console.WriteLine(bitmap.Width + "x" + bitmap.Height);
            int x0 = bitmap.Width, y0 = bitmap.Height, x1 = -1, y1 = -1, n = 0;
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var bytes = new byte[stride * bitmap.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                for (int y = 0; y < bitmap.Height; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < bitmap.Width; x++)
                    {
                        int i = row + x * 4;
                        int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
                        if (g < 140 || r > 120 || b > 120 || g < r + 40) continue;
                        n++;
                        if (x < x0) x0 = x;
                        if (y < y0) y0 = y;
                        if (x > x1) x1 = x;
                        if (y > y1) y1 = y;
                    }
                }
                Console.WriteLine("green " + n + " " + (x1 < x0 ? "none" : (x1 - x0 + 1) + "x" + (y1 - y0 + 1) + " @ " + x0 + "," + y0));
            }
            finally { bitmap.UnlockBits(data); }
            if (x1 >= x0)
            {
                int pad = 40;
                int cx = Math.Max(0, x0 - pad);
                int cy = Math.Max(0, y0 - 30);
                int cw = Math.Min(bitmap.Width - cx, x1 - x0 + 1 + pad * 2);
                int ch = Math.Min(bitmap.Height - cy, Math.Max(420, y1 - y0 + 80));
                using (var crop = bitmap.Clone(new Rectangle(cx, cy, cw, ch), PixelFormat.Format32bppArgb))
                    crop.Save(args[1], ImageFormat.Png);
                Console.WriteLine("crop " + cw + "x" + ch + " @ " + cx + "," + cy);
            }
        }
    }
}
