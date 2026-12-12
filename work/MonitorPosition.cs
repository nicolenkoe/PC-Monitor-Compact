using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class MonitorPosition
{
    readonly Form monitor;
    readonly string file;
    Point? saved;

    internal MonitorPosition(Form monitor, string file)
    {
        this.monitor = monitor;
        this.file = file;
        try
        {
            if (File.Exists(file))
            {
                string[] fields = File.ReadAllLines(file);
                int x, y;
                if (fields.Length == 2 && int.TryParse(fields[0], out x) && int.TryParse(fields[1], out y))
                {
                    saved = new Point(x, y);
                    var screens = Screen.AllScreens.Select(screen => screen.WorkingArea).ToArray();
                    monitor.Location = KeepVisible(saved.Value, monitor.ClientSize, screens, Screen.PrimaryScreen.WorkingArea);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static Point KeepVisible(Point location, Size size, Rectangle[] screens, Rectangle fallback)
    {
        var bounds = new Rectangle(location, size);
        if (screens.Any(screen => screen.Contains(bounds))) return location;
        Rectangle nearest = screens.Select(screen => new { Screen = screen, Part = Rectangle.Intersect(bounds, screen) })
            .OrderByDescending(item => (long)item.Part.Width * item.Part.Height)
            .Where(item => !item.Part.IsEmpty && item.Part.Width > 0 && item.Part.Height > 0)
            .Select(item => item.Screen).FirstOrDefault();
        if (nearest.IsEmpty) return new Point(Math.Max(fallback.Left, fallback.Right - size.Width - 10), fallback.Top + 10);
        return new Point(Math.Max(nearest.Left, Math.Min(location.X, nearest.Right - size.Width)),
            Math.Max(nearest.Top, Math.Min(location.Y, nearest.Bottom - size.Height)));
    }

    internal void Save()
    {
        Point location = monitor.Location;
        if (saved == location) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string staging = file + ".tmp";
            File.WriteAllLines(staging, new[] { location.X.ToString(), location.Y.ToString() });
            if (File.Exists(file)) File.Replace(staging, file, null);
            else File.Move(staging, file);
            saved = location;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
