using System;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

internal static class ScreenshotClipboard
{
    internal static string Save(Bitmap image, string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, DateTime.Now.ToString("'Скриншот 'yyyy-MM-dd HH-mm-ss-fff") +
            "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".png");
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            image.Save(output, ImageFormat.Png);
        return path;
    }

    internal static DataObject CreateData(string path, Bitmap image, Stream png)
    {
        var data = new DataObject();
        data.SetData("PNG", false, png);
        data.SetImage(image);
        var files = new StringCollection();
        files.Add(path);
        data.SetFileDropList(files);
        return data;
    }

    internal static void Copy(string path)
    {
        using (var png = new MemoryStream(File.ReadAllBytes(path)))
        using (var original = Image.FromStream(png))
        using (var image = new Bitmap(original))
        {
            png.Position = 0;
            Clipboard.SetDataObject(CreateData(path, image, png), true, 6, 60);
        }
    }

    internal static void CopyFile(string path)
    {
        var files = new StringCollection();
        files.Add(path);
        var data = new DataObject();
        data.SetFileDropList(files);
        Clipboard.SetDataObject(data, true, 6, 60);
    }
}
