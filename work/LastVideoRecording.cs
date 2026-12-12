using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal static class LastVideoRecording
{
    static readonly string RecordFile = Path.Combine(LocalTranslation.Settings, "last-video-recording-v1.txt");
    static readonly string ScreenshotFile = Path.Combine(LocalTranslation.Settings, "last-screenshot-v1.txt");
    static readonly Regex PartName = new Regex(@"^(.+) - (\d{3})\.mp4$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr item, uint requested, out uint attributes);
    [DllImport("shell32.dll")] static extern IntPtr ILFindLastID(IntPtr item);
    [DllImport("shell32.dll")] static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count,
        [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] children, uint flags);

    internal static void Save(string[] files) { SaveNames(RecordFile, files); }

    internal static void SaveScreenshot(string path) { SaveNames(ScreenshotFile, new[] { path }); }

    internal static bool OpenSelected(string folder)
    {
        string[] paths = ReadExisting(RecordFile, folder, ".mp4");
        if (paths.Length == 0) paths = NewestVideoGroup(folder);
        return paths.Length != 0 && Select(folder, paths);
    }

    internal static bool OpenScreenshot(string folder)
    {
        string[] paths = ReadExisting(ScreenshotFile, folder, ".png");
        if (paths.Length == 0)
        {
            string newest = Newest(folder, "Скриншот *.png");
            if (newest == null) return false;
            paths = new[] { newest };
        }
        return Select(folder, paths);
    }

    static void SaveNames(string record, string[] files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(record));
        string temporary = record + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temporary, files.Select(file => Path.GetFileName(file)));
            if (File.Exists(record)) File.Replace(temporary, record, null);
            else File.Move(temporary, record);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static string[] ReadExisting(string record, string folder, string extension)
    {
        if (!File.Exists(record)) return new string[0];
        return File.ReadAllLines(record)
            .Where(name => !string.IsNullOrEmpty(name) && Path.GetFileName(name) == name &&
                string.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase))
            .Select(name => Path.Combine(folder, name)).Where(File.Exists).ToArray();
    }

    static string[] NewestVideoGroup(string folder)
    {
        string newest = Newest(folder, "*.mp4");
        if (newest == null) return new string[0];
        Match part = PartName.Match(Path.GetFileName(newest));
        if (!part.Success) return new[] { newest };
        string stem = part.Groups[1].Value;
        string[] group = Directory.GetFiles(folder, stem + " - *.mp4")
            .Where(path => {
                Match item = PartName.Match(Path.GetFileName(path));
                return item.Success && string.Equals(item.Groups[1].Value, stem, StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return group.Length == 0 ? new[] { newest } : group;
    }

    static string Newest(string folder, string pattern)
    {
        if (!Directory.Exists(folder)) return null;
        return Directory.GetFiles(folder, pattern)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    static bool Select(string folder, string[] paths)
    {
        var allocated = new List<IntPtr>();
        try
        {
            IntPtr directory = Parse(folder, allocated);
            var children = paths.Select(path => ILFindLastID(Parse(path, allocated))).ToArray();
            return SHOpenFolderAndSelectItems(directory, (uint)children.Length, children, 0) == 0;
        }
        finally
        {
            foreach (IntPtr item in allocated) Marshal.FreeCoTaskMem(item);
        }
    }

    static IntPtr Parse(string path, List<IntPtr> allocated)
    {
        IntPtr item;
        uint attributes;
        int result = SHParseDisplayName(path, IntPtr.Zero, out item, 0, out attributes);
        if (result != 0 || item == IntPtr.Zero)
            throw new IOException("Проводник не нашёл сохранённый файл.");
        allocated.Add(item);
        return item;
    }
}
