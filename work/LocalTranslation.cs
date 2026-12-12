using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal sealed class MixedTranslation
{
    static readonly Regex Russian = new Regex("[А-Яа-яЁё]");
    static readonly Regex ForeignRuns = new Regex(@"[^\p{IsCyrillic}\r\n]+");
    static readonly Regex Phrase = new Regex(@"\p{L}(?:.*[\p{L}\p{N}])?");
    readonly string text;
    readonly List<string> fragments = new List<string>();
    readonly List<int> starts = new List<int>();

    internal static MixedTranslation Create(string source)
    {
        return Russian.IsMatch(source) ? new MixedTranslation(source) : null;
    }

    MixedTranslation(string source)
    {
        text = source;
        foreach (Match run in ForeignRuns.Matches(text))
        {
            Match phrase = Phrase.Match(run.Value);
            if (!phrase.Success) continue;
            starts.Add(run.Index + phrase.Index);
            fragments.Add(phrase.Value);
        }
    }

    internal string DetectionText { get { return string.Join("\n", fragments); } }
    internal string Text { get { return text; } }

    internal string Translate(Func<string[], string[]> translate)
    {
        var translated = translate(fragments.ToArray());
        if (translated.Length != fragments.Count)
            throw new InvalidOperationException("Переводчик вернул неверное число фрагментов.");
        var output = new StringBuilder(text);
        for (int i = starts.Count - 1; i >= 0; i--)
        {
            if (string.IsNullOrWhiteSpace(translated[i])) continue;
            output.Remove(starts[i], fragments[i].Length).Insert(starts[i], translated[i]);
        }
        return output.ToString();
    }
}

internal static class LocalTranslation
{
    internal static readonly string Settings = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Monitor Compact");
    static readonly string Model = Path.Combine(Settings, "translator-en-ru-v1");
    internal static bool IsReady { get { return File.Exists(Path.Combine(Model, "ready")); } }
    static readonly Dictionary<string, string[]> Models = ReadCatalog();

    static Dictionary<string, string[]> ReadCatalog()
    {
        var catalog = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (string line in ReadResource("ModelCatalog.txt").Split('\n'))
        {
            string[] item = line.Trim().Split('|');
            if (item.Length == 3) catalog.Add(item[0], item);
        }
        return catalog;
    }

    internal static IEnumerable<string> SupportedLanguages { get { return Models.Keys; } }
    internal static bool HasLanguage(string code)
    {
        return Models.ContainsKey(code) && File.Exists(Path.Combine(Model, "models", code, "translation.json"));
    }

    internal static string ReadResource(string name)
    {
        using (var stream = typeof(LocalTranslation).Assembly.GetManifestResourceStream(name))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            return reader.ReadToEnd();
    }

    static string PowerShell(string resource, string input)
    {
        string host = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        string command = Convert.ToBase64String(Encoding.Unicode.GetBytes(ReadResource(resource)));
        return Run(host, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + command, input, 25000, Encoding.Unicode);
    }

    static string Python(string mode, string input, int timeout, string directory, string code = "")
    {
        string script = Convert.ToBase64String(Encoding.UTF8.GetBytes(ReadResource("Translate.py")));
        string executable = FindPython();
        return Run(executable, "-B -I -c \"import base64;exec(base64.b64decode('" + script +
            "'))\" " + mode + " \"" + directory + "\" " + code, input, timeout);
    }

    internal static string FindPython()
    {
        string found = LocatePython();
        if (found != null) return found;
        throw new InvalidOperationException("Python не установлен. Закройте программу и откройте её снова, затем нажмите «Установить».");
    }

    static string LocatePython()
    {
        string portable = Path.Combine(Settings, "runtime", "Python312", "python.exe");
        if (File.Exists(portable)) return portable;
        string registered = RegisteredPython();
        if (registered != null) return registered;
        string programs = ProgramPython();
        if (programs != null) return programs;
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string path = folder.Trim().Trim('"');
            if (path.Length == 0 || !Path.IsPathRooted(path) ||
                path.EndsWith("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            string executable = Path.Combine(path, "python.exe");
            if (File.Exists(executable)) return executable;
        }
        return null;
    }

    static string RegisteredPython()
    {
        foreach (string version in new[] { "3.12", "3.11", "3.13" })
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                foreach (string root in new[] { @"Software\Python\PythonCore", @"Software\WOW6432Node\Python\PythonCore" })
                    using (var key = hive.OpenSubKey(root))
                    {
                        if (key == null) continue;
                        foreach (string name in key.GetSubKeyNames())
                        {
                            if (!name.StartsWith(version, StringComparison.Ordinal)) continue;
                            using (var install = key.OpenSubKey(name + @"\InstallPath"))
                            {
                                string directory = install == null ? null : install.GetValue(null) as string;
                                if (string.IsNullOrEmpty(directory)) continue;
                                string executable = Path.Combine(directory, "python.exe");
                                if (File.Exists(executable)) return executable;
                            }
                        }
                    }
        return null;
    }

    static string ProgramPython()
    {
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Python");
        string[] roots = {
            local,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)")
        };
        foreach (string version in new[] { "Python312", "Python311", "Python313" })
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                string executable = Path.Combine(root, version, "python.exe");
                if (File.Exists(executable)) return executable;
            }
        return null;
    }

    internal static void Setup()
    {
        WithSetupLock(() => { if (!IsReady) Python("setup", null, 900000, Model); });
        if (!IsReady) throw new InvalidOperationException("Настройка модели не завершилась.");
    }

    static void WithSetupLock(Action action)
    {
        using (var setup = new Mutex(false, @"Local\PCMonitorCompactTranslatorSetup"))
        {
            bool acquired;
            try { acquired = setup.WaitOne(900000); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new TimeoutException("Другая копия приложения ещё настраивает переводчик.");
            try { action(); }
            finally { setup.ReleaseMutex(); }
        }
    }

    internal static string DefaultSourceLanguage(string text)
    {
        if (Regex.IsMatch(text.Trim(), @"^\p{P}*[A-Za-z]{1,14}\p{P}*$")) return "en";
        if (Regex.IsMatch(text, @"[\p{L}-[A-Za-z]]")) return null;

        // Require independent English signals. Latin spelling alone also fits many other languages.
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        bool articleOrPossessive = Regex.IsMatch(text, @"\b(?:the|your|their|our)\b", options);
        bool englishPhrase = Regex.IsMatch(text,
            @"\b(?:you can|you must|you will|this is|that is|there is|there are|in the|to the|from the|with the|into the|of the)\b", options);
        int wordCount = Regex.Matches(text, @"\b[A-Za-z]+\b").Count;
        return wordCount >= 6 && articleOrPossessive && englishPhrase ? "en" : null;
    }

    internal static string DetectLanguage(string text)
    {
        string language = null;
        WithSetupLock(() => {
            string wheel = Path.Combine(Model, "detector.whl");
            if (!File.Exists(wheel))
            {
                using (var resource = typeof(LocalTranslation).Assembly.GetManifestResourceStream("detector.whl"))
                using (var file = File.Create(wheel + ".tmp"))
                    resource.CopyTo(file);
                File.Move(wheel + ".tmp", wheel);
            }
            language = Python("detect", Encode(text), 30000, Model);
        });
        return language;
    }

    internal static void InstallLanguage(string code)
    {
        string[] pair = Models[code];
        WithSetupLock(() => {
            if (!HasLanguage(code)) Python("install-language", Encode(string.Join("\n", pair)), 900000, Model);
        });
    }

    internal static string TranslateLanguage(string text, string code)
    {
        if (code != "en" && !HasLanguage(code)) throw new InvalidOperationException("Языковая модель не установлена.");
        return Decode(Python("translate", Encode(text), 60000, Model, code));
    }

    internal static string[] TranslateFragments(string[] fragments, string code)
    {
        return Decode(Python("translate-fragments", Encode(string.Join("\n", fragments)), 60000, Model, code))
            .Split('\n');
    }

    internal static string Recognize(Bitmap bitmap)
    {
        Size encodedSize;
        return Recognize(bitmap, false, out encodedSize);
    }

    internal sealed class OcrLine
    {
        internal Rectangle Bounds;
        internal string Text;
    }

    internal static OcrLine[] RecognizeLayout(Bitmap bitmap)
    {
        Size encodedSize;
        string layout = Recognize(bitmap, true, out encodedSize);
        var lines = new List<OcrLine>();
        foreach (string row in layout.Split('\n'))
        {
            var fields = row.Split('\t');
            int left, top, right, bottom;
            if (fields.Length != 5 || !int.TryParse(fields[0], out left) || !int.TryParse(fields[1], out top) ||
                !int.TryParse(fields[2], out right) || !int.TryParse(fields[3], out bottom)) continue;
            var bounds = Rectangle.FromLTRB(left * bitmap.Width / encodedSize.Width,
                top * bitmap.Height / encodedSize.Height, right * bitmap.Width / encodedSize.Width,
                bottom * bitmap.Height / encodedSize.Height);
            bounds.Intersect(new Rectangle(Point.Empty, bitmap.Size));
            string text = Decode(fields[4].Trim());
            if (!bounds.IsEmpty && !string.IsNullOrWhiteSpace(text)) lines.Add(new OcrLine { Bounds = bounds, Text = text });
        }
        return lines.ToArray();
    }

    static string Recognize(Bitmap bitmap, bool layout, out Size encodedSize)
    {
        using (var stream = new MemoryStream())
        {
            double scale = 4096.0 / Math.Max(bitmap.Width, bitmap.Height);
            encodedSize = bitmap.Size;
            if (scale >= 1) bitmap.Save(stream, ImageFormat.Png);
            else
            {
                encodedSize = new Size(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)));
                using (var reduced = new Bitmap(bitmap, encodedSize))
                    reduced.Save(stream, ImageFormat.Png);
            }
            return Decode(PowerShell("Ocr.ps1", Convert.ToBase64String(stream.ToArray()) + (layout ? "\r\nlayout" : "")));
        }
    }

    internal static string Translate(string text)
    {
        return Translate(text, Model);
    }

    internal static string Translate(string text, string directory)
    {
        return Decode(Python("translate", Encode(text), 30000, directory));
    }

    static string Encode(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text)); }
    static string Decode(string text) { return Encoding.UTF8.GetString(Convert.FromBase64String(text)); }

    internal static string Run(string executable, string arguments, string input, int timeout, Encoding errorEncoding = null)
    {
        var start = new ProcessStartInfo(executable, arguments) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (errorEncoding != null) start.StandardErrorEncoding = errorEncoding;
        using (var process = Process.Start(start))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            var send = Task.Run(() => {
                using (var writer = process.StandardInput)
                    if (input != null) writer.WriteLine(input);
            });
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                throw new TimeoutException("Превышено время ожидания локального обработчика.");
            }
            if (process.ExitCode != 0)
            {
                string details = error.GetAwaiter().GetResult();
                if (details.Contains("OCR_EN_MISSING"))
                    throw new InvalidOperationException("Установите английский языковой пакет с распознаванием текста в параметрах Windows.");
                if (details.Contains("SILERO_INVALID_MODEL"))
                    throw new InvalidOperationException("Этот файл не совпадает с проверенной моделью Silero v5.6. Выберите другую копию модели.");
                if (details.Contains("SILERO_DOWNLOAD_FAILED"))
                    throw new InvalidOperationException("Не удалось скачать модель Silero. В настройках можно выбрать локальный файл модели.");
                throw new InvalidOperationException(PlainError(details));
            }
            send.GetAwaiter().GetResult();
            return output.GetAwaiter().GetResult().Trim();
        }
    }

    static string PlainError(string details)
    {
        if (string.IsNullOrWhiteSpace(details))
            return "Не удалось прочитать текст. Выделите область ещё раз.";
        if (details.Contains("CLIXML"))
        {
            var parts = new List<string>();
            foreach (Match match in Regex.Matches(details, "<S S=\"Error\">(.*?)</S>", RegexOptions.Singleline))
            {
                string text = match.Groups[1].Value
                    .Replace("_x000D__x000A_", " ")
                    .Replace("_x000A_", " ")
                    .Replace("_x000D_", " ");
                text = Regex.Replace(text, "<[^>]+>", " ");
                text = Regex.Replace(text, "\\s+", " ").Trim();
                if (text.Length > 0) parts.Add(text);
            }
            details = string.Join(" ", parts.ToArray());
        }
        if (string.IsNullOrWhiteSpace(details) || details.IndexOf("System.", StringComparison.Ordinal) >= 0)
            return "Не удалось прочитать текст. Выделите область ещё раз.";
        if (details.Length > 240) details = details.Substring(0, 240).Trim();
        return details;
    }
}

