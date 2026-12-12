using System.Drawing;
using System.Drawing.Drawing2D;

internal static class MetricArtwork
{
    internal static void Draw(Graphics graphics, Rectangle bounds, int metric, Color color)
    {
        GraphicsState save = graphics.Save();
        try
        {
            int size = System.Math.Max(8, System.Math.Min(bounds.Width, bounds.Height) - 2);
            graphics.TranslateTransform(bounds.Left + (bounds.Width - size) / 2f, bounds.Top + (bounds.Height - size) / 2f);
            graphics.ScaleTransform(size / 16f, size / 16f);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.4f))
            using (var fill = new SolidBrush(color))
            {
                if (metric == 0)
                {
                    graphics.DrawRectangle(pen, 4, 4, 8, 8);
                    for (int i = 5; i <= 11; i += 3)
                    {
                        graphics.DrawLine(pen, i, 2, i, 4); graphics.DrawLine(pen, i, 12, i, 14);
                        graphics.DrawLine(pen, 2, i, 4, i); graphics.DrawLine(pen, 12, i, 14, i);
                    }
                }
                else if (metric == 1)
                {
                    graphics.DrawRectangle(pen, 1.5f, 4, 13, 7);
                    graphics.FillRectangle(fill, 4, 6, 2, 3);
                    graphics.FillRectangle(fill, 7, 6, 2, 3);
                    graphics.FillRectangle(fill, 10, 6, 2, 3);
                    graphics.DrawLine(pen, 3, 11, 3, 13); graphics.DrawLine(pen, 8, 11, 8, 13);
                    graphics.DrawLine(pen, 13, 11, 13, 13);
                }
                else if (metric == 2)
                {
                    graphics.DrawRectangle(pen, 1.5f, 4, 13, 8);
                    graphics.DrawLine(pen, 2, 8, 14, 8);
                    graphics.FillEllipse(fill, 10, 9.5f, 2, 2);
                }
                else if (metric == 3)
                {
                    graphics.DrawRectangle(pen, 2.5f, 4, 12, 8);
                    graphics.DrawLine(pen, 1, 3, 1, 13);
                    graphics.DrawEllipse(pen, 5, 5.5f, 5, 5);
                    graphics.DrawLine(pen, 10, 12, 13, 12);
                }
                else
                {
                    int tip = metric == 4 ? 13 : 3;
                    int arms = metric == 4 ? 9 : 7;
                    graphics.DrawLine(pen, 8, 3, 8, 13);
                    graphics.DrawLines(pen, new[] { new Point(4, arms), new Point(8, tip), new Point(12, arms) });
                }
            }
        }
        finally { graphics.Restore(save); }
    }
}
