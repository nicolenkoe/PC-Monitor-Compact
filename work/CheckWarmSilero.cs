using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

static class CheckWarmSilero
{
    static int Main(string[] args)
    {
        try
        {
            var exe = Assembly.LoadFrom(args[0]);
            using (var stream = exe.GetManifestResourceStream("ScreenTranslator.dll"))
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                var helper = Assembly.Load(buffer.ToArray());
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                var voice = helper.GetType("SileroVoice", true);
                voice.GetField("LocalModel", flags).SetValue(null, args[1]);
                var synthesize = voice.GetMethod("Synthesize", flags);
                long[] elapsed = new long[2];
                for (int i = 0; i < elapsed.Length; i++)
                {
                    var watch = Stopwatch.StartNew();
                    var bytes = (byte[])synthesize.Invoke(null, new object[] { "Проверка скорости. Раз, два, три.", 0, 2, 70 });
                    elapsed[i] = watch.ElapsedMilliseconds;
                    if (bytes.Length < 1000 || bytes[0] != 'R' || bytes[1] != 'I') throw new Exception("Invalid WAV output.");
                }
                string text = "Сейчас начнётся проверка первой фразы. Эта часть должна прозвучать, пока готовится продолжение. " +
                    string.Join(" ", new string[5].Select(_ => "Следующее предложение проверяет синтез длинного выделенного текста."));
                var parts = (List<string>)voice.GetMethod("SpeechParts", flags).Invoke(null, new object[] { text });
                if (parts.Count < 2 || parts[0].Length > 130 || string.Join(" ", parts) != text)
                    throw new Exception("Speech was not split without losing content.");
                var watchFirst = Stopwatch.StartNew();
                var first = (byte[])synthesize.Invoke(null, new object[] { parts[0], 0, 2, 70 });
                long firstTime = watchFirst.ElapsedMilliseconds;
                var watchFull = Stopwatch.StartNew();
                var full = (byte[])synthesize.Invoke(null, new object[] { text, 0, 2, 70 });
                Console.WriteLine("Warm speech: first part {0} ms, whole passage {1} ms.", firstTime, watchFull.ElapsedMilliseconds);
                if (first.Length >= full.Length) throw new Exception("The first audio part should be shorter.");
                voice.GetMethod("DisposeWorker", flags).Invoke(null, null);
                Console.WriteLine("Baya from PC Monitor: cold {0} ms, warm {1} ms.", elapsed[0], elapsed[1]);
                if (elapsed[1] >= elapsed[0]) throw new Exception("The loaded worker did not improve response time.");
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
