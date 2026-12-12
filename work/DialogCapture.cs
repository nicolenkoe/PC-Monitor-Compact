using System;
using System.Drawing;
using System.Globalization;
using System.Threading.Tasks;

internal static class DialogCapture
{
    internal static Task<Rectangle> FindWithin(IntPtr window)
    {
        if (window == IntPtr.Zero) return Task.FromResult(Rectangle.Empty);
        return Task.Run(() => {
            string answer = OutsideQuery.Ask("dialog " + window.ToInt64().ToString(CultureInfo.InvariantCulture), 500);
            if (string.IsNullOrEmpty(answer)) return Rectangle.Empty;
            string[] parts = answer.Split(',');
            int left, top, right, bottom;
            if (parts.Length != 4 ||
                !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out left) ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out top) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out right) ||
                !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out bottom))
                return Rectangle.Empty;
            if (right - left < 40 || bottom - top < 40) return Rectangle.Empty;
            return Rectangle.FromLTRB(left, top, right, bottom);
        });
    }
}
