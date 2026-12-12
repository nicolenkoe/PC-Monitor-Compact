using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

internal sealed class VideoAudio : IDisposable
{
    readonly List<Input> inputs = new List<Input>();
    readonly List<string> warnings = new List<string>();
    readonly Stopwatch clock = new Stopwatch();
    internal bool KeepFiles { get; set; }

    internal string Warning { get { return string.Join(" ", warnings.ToArray()); } }
    internal string[] Files { get { return inputs.Where(input => input.HasAudio).Select(input => input.Path).ToArray(); } }

    internal static KeyValuePair<string, string>[] Devices(bool microphone)
    {
        using (var devices = new MMDeviceEnumerator())
        {
            var result = new List<KeyValuePair<string, string>>();
            foreach (var device in devices.EnumerateAudioEndPoints(microphone ? DataFlow.Capture : DataFlow.Render, DeviceState.Active))
                using (device) result.Add(new KeyValuePair<string, string>(device.ID, device.FriendlyName));
            return result.ToArray();
        }
    }

    internal void Start(string basename, bool system, bool mic, string microphone, string output)
    {
        clock.Start();
        if (system) StartInput(basename + ".system.wav", "Звук компьютера", false, output);
        if (mic) StartInput(basename + ".mic.wav", "Микрофон", true, microphone);
    }

    void StartInput(string path, string name, bool mic, string endpoint)
    {
        Input input = null;
        var context = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            using (var devices = new MMDeviceEnumerator())
            {
                var device = !string.IsNullOrEmpty(endpoint) ? devices.GetDevice(endpoint) :
                    devices.GetDefaultAudioEndpoint(mic ? DataFlow.Capture : DataFlow.Render, Role.Multimedia);
                try
                {
                    input = new Input(path, name, device, mic, clock);
                    input.Start();
                    inputs.Add(input);
                }
                catch { if (input == null) device.Dispose(); throw; }
            }
        }
        catch (Exception)
        {
            if (input != null) input.Dispose();
            DeleteFile(path);
            warnings.Add(name + " недоступен. Проверьте устройство в настройках звука Windows.");
        }
        finally { SynchronizationContext.SetSynchronizationContext(context); }
    }

    internal void Finish()
    {
        foreach (var input in inputs) input.RequestStop();
        foreach (var input in inputs)
            if (!input.Finish())
                warnings.Add(input.Name + " записан не полностью. Проверьте устройство перед следующей записью.");
            else if (!input.HasAudio)
                warnings.Add(input.Name + " не передал звук. Проверьте источник в настройках звука Windows.");
    }

    public void Dispose()
    {
        foreach (var input in inputs)
        {
            input.Dispose();
            if (KeepFiles && input.HasAudio) continue;
            DeleteFile(input.Path);
        }
    }

    static void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    sealed class Input : IDisposable
    {
        readonly MMDevice device;
        readonly WasapiCapture capture;
        readonly WaveFileWriter writer;
        readonly Stopwatch clock;
        readonly ManualResetEvent stopped = new ManualResetEvent(false);
        readonly byte[] silence = new byte[16384];
        readonly object gate = new object();
        readonly int byteRate, alignment;
        long length;
        bool closed, failed, started;
        internal readonly string Path, Name;
        internal bool HasAudio { get; private set; }

        internal Input(string path, string name, MMDevice device, bool mic, Stopwatch clock)
        {
            Path = path;
            Name = name;
            this.clock = clock;
            this.device = device;
            capture = mic ? new WasapiCapture(device) : new WasapiLoopbackCapture(device);
            try { writer = new WaveFileWriter(path, capture.WaveFormat); }
            catch { capture.Dispose(); throw; }
            byteRate = capture.WaveFormat.AverageBytesPerSecond;
            alignment = capture.WaveFormat.BlockAlign;
            capture.DataAvailable += (s, e) => {
                lock (gate)
                {
                    if (closed || failed || e.BytesRecorded == 0) return;
                    try
                    {
                        long expected = (long)(clock.Elapsed.TotalSeconds * byteRate) - e.BytesRecorded;
                        if (expected - length > byteRate / 5)
                        {
                            long gap = (expected - length) / alignment * alignment;
                            while (gap > 0)
                            {
                                int count = (int)Math.Min(gap, silence.Length);
                                writer.Write(silence, 0, count);
                                length += count;
                                gap -= count;
                            }
                        }
                        writer.Write(e.Buffer, 0, e.BytesRecorded);
                        length += e.BytesRecorded;
                        HasAudio = true;
                    }
                    catch (IOException) { failed = true; }
                }
            };
            capture.RecordingStopped += (s, e) => {
                lock (gate)
                {
                    if (!closed) failed |= e.Exception != null;
                    if (!closed) stopped.Set();
                }
            };
        }

        internal void Start() { capture.StartRecording(); started = true; }
        internal void RequestStop() { if (started) capture.StopRecording(); }

        internal bool Finish()
        {
            bool completed = !started || stopped.WaitOne(2500);
            lock (gate)
            {
                if (!closed)
                {
                    closed = true;
                    writer.Dispose();
                }
                return completed && !failed;
            }
        }

        public void Dispose()
        {
            if (!closed) { RequestStop(); Finish(); }
            capture.Dispose();
            device.Dispose();
            stopped.Dispose();
        }
    }
}
