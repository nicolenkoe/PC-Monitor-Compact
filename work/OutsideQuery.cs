using System;
using System.Diagnostics;
using System.IO;
using System.Text;

internal static class OutsideQuery
{
    internal static string Ask(string arguments, int timeoutMs)
    {
        string folder = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
        string exe = Path.Combine(folder ?? "", "UiQuery.exe");
        if (!File.Exists(exe)) return null;
        var info = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        try
        {
            using (var process = Process.Start(info))
            {
                var output = new StringBuilder();
                process.OutputDataReceived += (sender, line) =>
                {
                    if (line.Data != null) output.AppendLine(line.Data);
                };
                process.BeginOutputReadLine();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    return null;
                }
                process.WaitForExit(200);
                return output.ToString().TrimEnd('\r', '\n');
            }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (InvalidOperationException) { return null; }
    }
}
