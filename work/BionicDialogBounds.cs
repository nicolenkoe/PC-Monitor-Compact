using System;
using System.Drawing;
using System.Drawing.Drawing2D;

internal static class BionicDialogBounds
{
    internal static Rectangle FindWelcomePanel(Bitmap screenshot)
    {
        return Find(screenshot, false);
    }

    internal static Rectangle FindWelcomeText(Bitmap screenshot)
    {
        return Find(screenshot, true);
    }

    static Rectangle Find(Bitmap screenshot, bool textOnly)
    {
        int width = Math.Min(320, screenshot.Width);
        int height = Math.Max(1, (int)((long)screenshot.Height * width / screenshot.Width));
        if (width < 100 || height < 80) return Rectangle.Empty;
        using (var thumbnail = new Bitmap(width, height))
        {
            using (var graphics = Graphics.FromImage(thumbnail))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                graphics.DrawImage(screenshot, new Rectangle(0, 0, width, height));
            }
            int left = StrongestEdge(thumbnail, width / 8, width * 2 / 5, true);
            int right = StrongestEdge(thumbnail, width * 3 / 5, width * 7 / 8, false);
            if (left < 0 || right < 0 || right - left < width / 3 ||
                Math.Abs(left + right - width) > width / 10) return Rectangle.Empty;

            int top = -1;
            int best = 28;
            int inset = (right - left) / 8;
            for (int y = 5; y < height / 3; y++)
            {
                int gradient = (Luma(thumbnail, left + inset, y - 3) + Luma(thumbnail, right - inset, y - 3) -
                    Luma(thumbnail, left + inset, y + 3) - Luma(thumbnail, right - inset, y + 3)) / 2;
                if (gradient <= best) continue;
                top = y;
                best = gradient;
            }
            if (top < 0) return Rectangle.Empty;
            // The welcome card is approximately square, with a bright text panel below its dark illustration.
            int bottom = Math.Min(height - 1, top + right - left);
            int sampleY = top + (bottom - top) * 4 / 5;
            if (bottom - top < height / 2 ||
                Luma(thumbnail, left + inset, sampleY) < 150 ||
                Luma(thumbnail, right - inset, sampleY) < 150) return Rectangle.Empty;

            if (textOnly)
            {
                int textTop = -1;
                int bestSplit = 65;
                int span = bottom - top;
                for (int y = top + span / 3; y < top + span * 3 / 4; y++)
                {
                    int gradient = (Luma(thumbnail, left + inset, y + 3) + Luma(thumbnail, right - inset, y + 3) -
                        Luma(thumbnail, left + inset, y - 3) - Luma(thumbnail, right - inset, y - 3)) / 2;
                    if (gradient <= bestSplit) continue;
                    bestSplit = gradient;
                    textTop = y;
                }
                if (textTop >= 0) top = textTop + 1;
            }
            return Rectangle.FromLTRB((left + 1) * screenshot.Width / width, (top + 1) * screenshot.Height / height,
                (right - 1) * screenshot.Width / width, bottom * screenshot.Height / height);
        }
    }

    static int StrongestEdge(Bitmap sample, int start, int end, bool left)
    {
        int best = 24;
        int edge = -1;
        int direction = left ? 1 : -1;
        for (int x = start; x <= end; x++)
        {
            int sum = 0, count = 0;
            for (int y = sample.Height * 15 / 100; y <= sample.Height * 42 / 100; y += 3)
            {
                sum += Luma(sample, x - direction * 3, y) - Luma(sample, x + direction * 3, y);
                count++;
            }
            int score = sum / count;
            if (score <= best) continue;
            best = score;
            edge = x;
        }
        return edge;
    }

    static int Luma(Bitmap bitmap, int x, int y)
    {
        Color pixel = bitmap.GetPixel(x, y);
        return (pixel.R * 3 + pixel.G * 6 + pixel.B) / 10;
    }
}
