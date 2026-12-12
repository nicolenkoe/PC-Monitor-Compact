using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal enum ScrollFrameResult { Duplicate, Appended, NoOverlap, Limit }

internal sealed class ScrollScreenshotStitcher : IDisposable
{
    const long MaxPixels = 40000000;
    const int MaxHeight = 24000;
    readonly int width, height;
    readonly LinkedList<Bitmap> pieces = new LinkedList<Bitmap>();
    ulong[] previous;
    int currentY, topY, bottomY;
    int fixedTop, fixedBottom;
    internal bool HasExtended { get { return bottomY - topY > height - fixedTop - fixedBottom; } }

    internal ScrollScreenshotStitcher(Bitmap initial)
    {
        width = initial.Width;
        height = bottomY = initial.Height;
        previous = Sample(initial);
        pieces.AddLast(initial.Clone(new Rectangle(0, 0, width, height), PixelFormat.Format24bppRgb));
    }

    internal ScrollFrameResult Add(Bitmap frame)
    {
        if (frame.Width != width || frame.Height < height)
            throw new ArgumentException("Размер области захвата изменился.", "frame");
        ulong[] current = Sample(frame);
        int shift = 0;
        int trimTop = fixedTop, trimBottom = fixedBottom;
        if (!SameViewport(current))
        {
            if (!TryOffset(current, trimTop, trimBottom, out shift))
            {
                if (currentY != 0 || topY != 0 || bottomY != height || fixedTop != 0 ||
                    fixedBottom != 0 || frame.Height != height) return ScrollFrameResult.NoOverlap;
                trimTop = FixedEdge(current, 0, 1);
                trimBottom = FixedEdge(current, height - 1, -1, trimTop != 0);
                if (trimTop + trimBottom == 0 || !TryOffset(current, trimTop, trimBottom, out shift))
                    return ScrollFrameResult.NoOverlap;
            }
        }
        int frameBottom = trimBottom > 0 ? height - trimBottom : frame.Height;
        int bodyHeight = frameBottom - trimTop;
        int previousBottom = bottomY - (trimTop - fixedTop) - (trimBottom - fixedBottom);
        if (shift == 0 && currentY + bodyHeight <= previousBottom) return ScrollFrameResult.Duplicate;
        int nextY = currentY + shift;
        int nextTop = Math.Min(topY, nextY);
        int nextBottom = Math.Max(previousBottom, nextY + bodyHeight);
        int nextHeight = nextBottom - nextTop;
        if (nextHeight > MaxHeight || (long)width * nextHeight > MaxPixels)
            return ScrollFrameResult.Limit;
        if (trimTop != fixedTop || trimBottom != fixedBottom)
        {
            Bitmap initial = pieces.First.Value;
            pieces.First.Value = initial.Clone(new Rectangle(0, trimTop, width, bodyHeight), PixelFormat.Format24bppRgb);
            initial.Dispose();
            fixedTop = trimTop;
            fixedBottom = trimBottom;
        }
        bool grew = nextTop != topY || nextBottom != previousBottom;
        if (nextTop < topY)
            pieces.AddFirst(frame.Clone(new Rectangle(0, trimTop, width, topY - nextTop), PixelFormat.Format24bppRgb));
        if (nextBottom > previousBottom)
            pieces.AddLast(frame.Clone(new Rectangle(0, trimTop + previousBottom - nextY,
                width, nextBottom - previousBottom), PixelFormat.Format24bppRgb));
        currentY = nextY;
        topY = nextTop;
        bottomY = nextBottom;
        previous = current;
        return grew ? ScrollFrameResult.Appended : ScrollFrameResult.Duplicate;
    }

    ulong[] Sample(Bitmap frame)
    {
        var rows = new ulong[height];
        // A Windows scrollbar can occupy more than 18 physical pixels on a high-DPI display.
        int contentWidth = width < 80 ? width : width - Math.Min(36, width / 10);
        var pixels = new byte[contentWidth * 3];
        var data = frame.LockBits(new Rectangle(0, 0, contentWidth, height),
            ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, 0, pixels.Length);
                ulong hash = 14695981039346656037UL;
                foreach (byte value in pixels)
                    hash = unchecked((hash ^ value) * 1099511628211UL);
                rows[y] = hash;
            }
        }
        finally { frame.UnlockBits(data); }
        return rows;
    }

    bool SameViewport(ulong[] current)
    {
        for (int y = 0; y < height; y++)
            if (current[y] != previous[y]) return false;
        return true;
    }

    int FixedEdge(ulong[] current, int edge, int step, bool allowFlatWithKnownOppositeEdge = false)
    {
        int count = 0, transitions = 0;
        int limit = Math.Min(160, height / 3);
        for (int y = edge; count < limit && current[y] == previous[y]; y += step, count++)
            if (count > 0 && current[y] != current[y - step]) transitions++;
        bool stationary = transitions >= 3 || (allowFlatWithKnownOppositeEdge && transitions == 0);
        return count >= 8 && count < limit && stationary ? count : 0;
    }

    bool TryOffset(ulong[] current, int trimTop, int trimBottom, out int shift)
    {
        int body = height - trimTop - trimBottom;
        int maximumShift = body - Math.Max(24, body / 3);
        shift = 0;
        for (int candidate = -maximumShift; candidate <= maximumShift; candidate++)
        {
            if (candidate == 0 || !MatchesOverlap(current, candidate, trimTop, body)) continue;
            if (shift != 0) return false;
            shift = candidate;
        }
        return shift != 0;
    }

    bool MatchesOverlap(ulong[] current, int offset, int firstRow, int body)
    {
        int overlap = body - Math.Abs(offset);
        int currentStart = firstRow + Math.Max(0, -offset);
        int previousStart = firstRow + Math.Max(0, offset);
        int transitions = 0;
        for (int y = 1; y < overlap - 1; y++)
        {
            ulong row = current[currentStart + y];
            if (row != previous[previousStart + y]) return false;
            if (row != current[currentStart + y - 1]) transitions++;
        }
        return transitions >= 8;
    }
    internal Bitmap Finish()
    {
        var image = new Bitmap(width, bottomY - topY, PixelFormat.Format24bppRgb);
        try
        {
            using (var graphics = Graphics.FromImage(image))
            {
                int y = 0;
                foreach (var piece in pieces)
                {
                    graphics.DrawImageUnscaled(piece, 0, y);
                    y += piece.Height;
                }
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    public void Dispose()
    {
        foreach (var piece in pieces) piece.Dispose();
        pieces.Clear();
    }
}
