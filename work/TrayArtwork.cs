using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class TrayArtwork
{
    internal static readonly string[] Names = { "Монитор", "Пульс", "График", "Микрочип", "Спидометр",
        "Глаз", "Четыре плитки", "ПК", "Индикатор", "Камера" };
    static readonly Color[] Colors = { Color.Teal, Color.ForestGreen, Color.RoyalBlue, Color.Indigo,
        Color.DarkOrange, Color.DarkCyan, Color.MediumVioletRed, Color.SlateBlue, Color.DarkSlateGray, Color.Sienna };

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

    internal static Icon CreateIcon(int index)
    {
        using (var bitmap = Draw(index))
        {
            IntPtr handle = bitmap.GetHicon();
            try
            {
                using (var borrowed = Icon.FromHandle(handle)) return (Icon)borrowed.Clone();
            }
            finally { DestroyIcon(handle); }
        }
    }

    internal static Bitmap Draw(int index)
    {
        var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        using (var fill = new SolidBrush(Colors[index]))
        using (var pen = new Pen(Color.White, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(fill, 1, 1, 30, 30);
            switch (index)
            {
                case 0:
                    g.DrawRectangle(pen, 7, 8, 18, 12);
                    g.DrawLine(pen, 16, 20, 16, 24);
                    g.DrawLine(pen, 11, 24, 21, 24);
                    break;
                case 1:
                    g.DrawLines(pen, new[] { new Point(5, 17), new Point(10, 17), new Point(13, 9),
                        new Point(17, 23), new Point(20, 13), new Point(22, 17), new Point(27, 17) });
                    break;
                case 2:
                    g.FillRectangle(Brushes.White, 8, 17, 4, 7);
                    g.FillRectangle(Brushes.White, 14, 12, 4, 12);
                    g.FillRectangle(Brushes.White, 20, 8, 4, 16);
                    break;
                case 3:
                    g.DrawRectangle(pen, 10, 10, 12, 12);
                    for (int i = 12; i <= 20; i += 4)
                    {
                        g.DrawLine(pen, i, 7, i, 10); g.DrawLine(pen, i, 22, i, 25);
                        g.DrawLine(pen, 7, i, 10, i); g.DrawLine(pen, 22, i, 25, i);
                    }
                    break;
                case 4:
                    g.DrawArc(pen, 7, 9, 18, 18, 200, 140);
                    g.DrawLine(pen, 16, 19, 21, 12);
                    g.FillEllipse(Brushes.White, 13, 17, 5, 5);
                    break;
                case 5:
                    using (var eye = new GraphicsPath())
                    {
                        eye.AddBezier(6, 16, 12, 7, 20, 7, 26, 16);
                        eye.AddBezier(26, 16, 20, 25, 12, 25, 6, 16);
                        eye.CloseFigure();
                        g.DrawPath(pen, eye);
                    }
                    g.FillEllipse(Brushes.White, 13, 13, 6, 6);
                    break;
                case 6:
                    for (int x = 8; x <= 18; x += 10)
                        for (int y = 8; y <= 18; y += 10) g.FillRectangle(Brushes.White, x, y, 6, 6);
                    break;
                case 7:
                    using (var font = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("ПК", font, Brushes.White, new Rectangle(2, 1, 28, 29), center);
                    break;
                case 8:
                    g.DrawEllipse(pen, 8, 8, 16, 16);
                    g.FillEllipse(Brushes.White, 12, 12, 8, 8);
                    break;
                default:
                    g.DrawRectangle(pen, 7, 11, 18, 12);
                    g.DrawLine(pen, 11, 8, 16, 8);
                    g.DrawEllipse(pen, 13, 14, 6, 6);
                    break;
            }
        }
        return bitmap;
    }
}
