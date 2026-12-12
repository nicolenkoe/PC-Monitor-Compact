using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Threading;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class SileroVoice
{
    const string ModelName = "v5_6_ru.pt";
    internal static readonly string[] Names = { "Baya (женский)", "Eugene (мужской)", "Aidar (мужской)",
        "Xenia (женский)", "Kseniya (женский)" };
    static readonly string[] Keys = { "baya", "eugene", "aidar", "xenia", "kseniya" };
    static readonly string Root = Path.Combine(LocalTranslation.Settings, "silero-v5.6");
    static readonly string LocalModel = Path.Combine(Root, ModelName);
    static readonly string VoiceCodex = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceCodexLocal", "Helper");
    static readonly string SharedModel = Path.Combine(VoiceCodex, "models", ModelName);
    static readonly string SharedPython = Path.Combine(VoiceCodex, "venv", "Scripts", "python.exe");
    static bool HasSharedRuntime { get { return File.Exists(SharedPython) &&
        File.Exists(Path.Combine(VoiceCodex, "venv", "Lib", "site-packages", "torch", "__init__.py")); } }
    static bool HasLocalRuntime { get { return File.Exists(Path.Combine(Root, "runtime", "torch", "__init__.py")); } }
    internal static bool EngineReady() { return HasLocalRuntime || HasSharedRuntime; }
    static bool? globalRuntime;
    static readonly object WorkerGate = new object();
    static readonly System.Threading.Timer IdleWorker = new System.Threading.Timer(
        state => StopWorker(), null, Timeout.Infinite, Timeout.Infinite);
    static Process worker;
    static long lastUse;
    static volatile bool keepReady;
    static string cachedText;
    static int cachedVoice, cachedSpeed, cachedVolume;
    static byte[] cachedAudio;
    static Playback cachedPlayback;

    sealed class Playback
    {
        internal string Text;
        internal int Voice, Speed, Volume;
        internal List<byte[]> Audio;
    }

    internal static async Task Play(string text, int voice, int speed, int volume)
    {
        var playback = cachedPlayback;
        if (playback != null && playback.Text == text && playback.Voice == voice &&
            playback.Speed == speed && playback.Volume == volume)
        {
            foreach (byte[] part in playback.Audio) await Task.Run(() => PlayPart(part)).ConfigureAwait(false);
            return;
        }
        var parts = SpeechParts(text);
        var samples = new List<byte[]>();
        int size = 0;
        Task<byte[]> next = Task.Run(() => Synthesize(parts[0], voice, speed, volume));
        for (int i = 0; i < parts.Count; i++)
        {
            byte[] audio = await next.ConfigureAwait(false);
            if (i + 1 < parts.Count)
            {
                string following = parts[i + 1];
                next = Task.Run(() => Synthesize(following, voice, speed, volume));
            }
            size += audio.Length;
            if (size <= 8 * 1024 * 1024) samples.Add(audio);
            await Task.Run(() => PlayPart(audio)).ConfigureAwait(false);
        }
        if (samples.Count == parts.Count)
            cachedPlayback = new Playback { Text = text, Voice = voice, Speed = speed, Volume = volume, Audio = samples };
    }

    static List<string> SpeechParts(string text)
    {
        var parts = new List<string>();
        // OCR and copied Markdown may contain unpaired emphasis markers.
        text = System.Text.RegularExpressions.Regex.Replace(text.Replace("*", " ").Trim(), @"\s+", " ");
        if (text.Length == 0)
            throw new InvalidOperationException("В тексте нет слов для озвучивания. Выделите текст и попробуйте снова.");
        int limit = 130;
        while (text.Length > limit)
        {
            int cut = -1;
            for (int i = limit - 1; i >= 49; i--)
                if (text[i + 1] == ' ' && ".!?;:".IndexOf(text[i]) >= 0) { cut = i + 1; break; }
            if (cut < 0) cut = text.LastIndexOf(' ', limit - 1);
            if (cut <= 0) cut = text.IndexOf(' ', limit);
            if (cut <= 0) break;
            parts.Add(text.Substring(0, cut).Trim());
            text = text.Substring(cut).TrimStart();
            limit = 350;
        }
        parts.Add(text);
        return parts;
    }

    static void PlayPart(byte[] audio)
    {
        using (var stream = new MemoryStream(audio))
        using (var player = new SoundPlayer(stream))
            player.PlaySync();
    }

    static bool HasRuntime()
    {
        if (HasSharedRuntime || HasLocalRuntime) return true;
        if (!globalRuntime.HasValue)
        {
            try
            {
                string result = LocalTranslation.Run(LocalTranslation.FindPython(),
                    "-I -c \"import importlib.util; print(int(importlib.util.find_spec('torch') is not None))\"",
                    null, 10000);
                globalRuntime = result == "1";
            }
            catch (InvalidOperationException) { globalRuntime = false; }
        }
        return globalRuntime.Value;
    }

    static string Execute(string mode, string input, int timeout, params string[] parameters)
    {
        return LocalTranslation.Run(PythonExecutable(), Arguments(mode, parameters), input, timeout);
    }

    static string PythonExecutable() { return HasSharedRuntime && !HasLocalRuntime ? SharedPython : LocalTranslation.FindPython(); }

    static string Arguments(string mode, params string[] parameters)
    {
        string script = Convert.ToBase64String(Encoding.UTF8.GetBytes(LocalTranslation.ReadResource("Silero.py")));
        string args = "-I -B -c \"import base64;exec(base64.b64decode('" + script + "'))\" " +
            mode + " " + Quote(Root);
        foreach (string value in parameters) args += " " + Quote(value);
        return args;
    }

    static string Quote(string value) { return "\"" + value.Replace("\"", "") + "\""; }

    static void WithLock(Action action)
    {
        using (var mutex = new Mutex(false, @"Local\PCMonitorCompact.Silero"))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(900000); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new TimeoutException("Другая копия PC Monitor ещё настраивает голос.");
            try { action(); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    internal static async Task<bool> EnsureReady(IWin32Window owner)
    {
        bool needRuntime = !await Task.Run(() => HasRuntime());
        bool needModel = !File.Exists(LocalModel);
        if (!needRuntime && !needModel) return true;
        string source = needModel && File.Exists(SharedModel) ? SharedModel : null;
        bool downloadModel = needModel && source == null;
        if (downloadModel || needRuntime)
        {
            string message = downloadModel
                ? "Скачать голосовую модель Silero (148 МБ)? Если у вас уже есть файл модели, нажмите «Нет» и выберите его."
                : "Для голоса нужно установить компоненты PyTorch. Загрузить их сейчас?";
            if (downloadModel && needRuntime) message += "\r\nТакже потребуется загрузить компоненты PyTorch.";
            DialogResult choice = await CapturePrompt.Ask(owner, message, "Настройка голоса Silero",
                downloadModel ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.YesNo);
            if (choice == DialogResult.Cancel || (!downloadModel && choice != DialogResult.Yes)) return false;
            if (downloadModel && choice == DialogResult.No)
            {
                source = PickModel(owner);
                if (source == null) return false;
                if (needRuntime && await CapturePrompt.Ask(owner, "Для локального файла тоже нужен PyTorch. Загрузить компоненты?",
                    "Настройка голоса Silero", MessageBoxButtons.YesNo) != DialogResult.Yes)
                    return false;
            }
        }
        await Task.Run(() => WithLock(() => {
            if (!File.Exists(LocalModel))
            {
                if (source == null) Execute("model", null, 900000);
                else Execute("model", null, 120000, source);
            }
            if (!HasRuntime()) Execute("runtime", null, 900000);
        }));
        return true;
    }

    internal static void InstallSilent()
    {
        WithLock(() => {
            if (!File.Exists(LocalModel)) Execute("model", null, 900000);
            if (!EngineReady()) Execute("runtime", null, 900000);
        });
    }

    static string PickModel(IWin32Window owner)
    {
        using (var dialog = new OpenFileDialog {
            Title = "Выберите локальный файл модели Silero", Filter = "Модель Silero (v5_6_ru.pt)|*.pt",
            CheckFileExists = true
        })
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    internal static async Task Import(IWin32Window owner)
    {
        string source = PickModel(owner);
        if (source == null) return;
        await Task.Run(() => WithLock(() => {
            lock (WorkerGate)
            {
                Execute("model", null, 120000, source);
                DisposeWorker();
                cachedText = null;
                cachedAudio = null;
                cachedPlayback = null;
            }
        }));
    }

    internal static void Export(IWin32Window owner)
    {
        string source = File.Exists(LocalModel) ? LocalModel : SharedModel;
        if (!File.Exists(source)) throw new InvalidOperationException("Сначала установите голос или выберите файл модели.");
        using (var dialog = new SaveFileDialog { FileName = ModelName, Filter = "Модель Silero (*.pt)|*.pt",
            Title = "Сохранить резервную копию голосовой модели" })
            if (dialog.ShowDialog(owner) == DialogResult.OK) File.Copy(source, dialog.FileName, true);
    }

    internal static byte[] Synthesize(string text, int voice, int speed, int volume)
    {
        lock (WorkerGate)
        {
            if (cachedAudio != null && text == cachedText && voice == cachedVoice &&
                speed == cachedSpeed && volume == cachedVolume)
                return cachedAudio;
            string input = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            try
            {
                var process = GetWorker();
                process.StandardInput.WriteLine(Keys[voice] + " " + speed + " " + volume + " " + input);
                process.StandardInput.Flush();
                string reply = ReadLine(process);
                if (reply == null) throw new InvalidOperationException("Silero завершила работу до получения аудио.");
                if (reply.StartsWith("ERR ", StringComparison.Ordinal))
                    throw new InvalidOperationException(Encoding.UTF8.GetString(Convert.FromBase64String(reply.Substring(4))));
                if (!reply.StartsWith("OK ", StringComparison.Ordinal))
                    throw new InvalidOperationException("Silero вернула неожиданный ответ.");
                cachedAudio = Convert.FromBase64String(reply.Substring(3));
                cachedText = text;
                cachedVoice = voice;
                cachedSpeed = speed;
                cachedVolume = volume;
                return cachedAudio;
            }
            catch (IOException) { DisposeWorker(); throw; }
            catch (TimeoutException) { DisposeWorker(); throw; }
            finally { ScheduleIdleStop(); }
        }
    }

    internal static void WarmIfReady()
    {
        if (!File.Exists(LocalModel) && !File.Exists(SharedModel)) return;
        Task.Run(() => {
            lock (WorkerGate)
            {
                try { if (HasRuntime()) GetWorker(); }
                catch { DisposeWorker(); }
                finally { ScheduleIdleStop(); }
            }
        });
    }

    internal static void SetKeepReady(bool value)
    {
        keepReady = value;
        if (value) WarmIfReady();
        else Task.Run(() => { lock (WorkerGate) ScheduleIdleStop(); });
    }

    static Process GetWorker()
    {
        if (worker != null && !worker.HasExited) return worker;
        DisposeWorker();
        string model = File.Exists(LocalModel) ? LocalModel : SharedModel;
        worker = Process.Start(new ProcessStartInfo(PythonExecutable(), Arguments("serve", model)) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        });
        worker.ErrorDataReceived += (s, e) => { };
        worker.BeginErrorReadLine();
        try
        {
            if (ReadLine(worker) != "SILERO_READY")
                throw new InvalidOperationException("Не удалось запустить Silero. Проверьте голосовую модель.");
        }
        catch { DisposeWorker(); throw; }
        return worker;
    }

    static string ReadLine(Process process)
    {
        var line = process.StandardOutput.ReadLineAsync();
        if (!line.Wait(120000)) throw new TimeoutException("Silero слишком долго готовит ответ.");
        return line.GetAwaiter().GetResult();
    }

    static void ScheduleIdleStop()
    {
        lastUse = Stopwatch.GetTimestamp();
        if (worker != null) IdleWorker.Change(keepReady ? Timeout.Infinite : 90000, Timeout.Infinite);
    }

    static void StopWorker()
    {
        lock (WorkerGate)
        {
            if (worker == null || keepReady) return;
            int remaining = 90000 - (int)((Stopwatch.GetTimestamp() - lastUse) * 1000 / Stopwatch.Frequency);
            if (remaining > 0) IdleWorker.Change(remaining, Timeout.Infinite);
            else DisposeWorker();
        }
    }

    static void DisposeWorker()
    {
        if (worker == null) return;
        try { worker.StandardInput.Close(); }
        catch (IOException) { }
        try { if (!worker.WaitForExit(300)) worker.Kill(); }
        catch (InvalidOperationException) { }
        worker.Dispose();
        worker = null;
    }
}
