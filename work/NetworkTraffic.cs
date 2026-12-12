using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class NetworkTraffic : IDisposable
{
    internal const int PingIntervalMilliseconds = 1000;
    const int PingTimeoutMilliseconds = 800;
    readonly Form monitor;
    readonly NetworkValueLabel received, sent;
    readonly Label receivedArrow, sentArrow;
    double[] receivedHistory = new double[0], sentHistory = new double[0];
    readonly PingHistory externalHistory = new PingHistory(), gatewayHistory = new PingHistory();
    readonly Timer timer = new Timer { Interval = 1200 };
    Dictionary<string, Sample> previous;
    long lastTime;
    bool busy, stopped;
    Timer pingTimer;
    readonly HashSet<string> useWindowsPing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, long> retryWindowsPing = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    readonly Stopwatch pingClock = Stopwatch.StartNew();
    string externalPingTarget;
    string externalPingDetails;
    string gatewayPingDetails = "Пинг шлюза — поиск адреса";
    string lastSecondTarget;

    internal string SecondPingDetails(string address)
    {
        return string.Equals(lastSecondTarget, address, StringComparison.OrdinalIgnoreCase) ? gatewayPingDetails :
            (address == null ? "Пинг шлюза — поиск адреса" : "Пинг " + address + "\r\nОжидание ответа");
    }
    [DllImport("kernel32.dll")] static extern uint GetOEMCP();
    [DllImport("iphlpapi.dll")] static extern uint GetBestRoute(uint destination, uint source, [Out] uint[] route);

    internal sealed class PingReading
    {
        internal long Milliseconds;
        internal int? Ttl;
        internal string Address;
    }

    struct Sample
    {
        internal long Received, Sent;
        internal Sample(long received, long sent) { Received = received; Sent = sent; }
    }

    internal NetworkTraffic(Form monitor)
    {
        this.monitor = monitor;
        AddRow(1100, "↓", out received, out receivedArrow);
        AddRow(1120, "↑", out sent, out sentArrow);
        timer.Tick += (s, e) => Tick();
        timer.Start();
    }

    void AddRow(int top, string title, out NetworkValueLabel value, out Label name)
    {
        name = new Label { Text = title, Location = new Point(2, top), Size = new Size(29, 18),
            TextAlign = ContentAlignment.MiddleLeft, ContextMenuStrip = monitor.ContextMenuStrip };
        value = new NetworkValueLabel { Location = new Point(31, top), Size = new Size(32, 18),
            TextAlign = ContentAlignment.MiddleRight, ContextMenuStrip = monitor.ContextMenuStrip };
        monitor.Controls.Add(name);
        monitor.Controls.Add(value);
    }

    internal void AttachHints(WidgetHints hints)
    {
        Func<string> inbound = () => RateHint("Входящий трафик", received.Reading, receivedHistory);
        Func<string> outbound = () => RateHint("Исходящий трафик", sent.Reading, sentHistory);
        hints.AddLive(received, inbound, () => receivedHistory);
        hints.AddLive(receivedArrow, inbound, () => receivedHistory);
        hints.AddLive(sent, outbound, () => sentHistory);
        hints.AddLive(sentArrow, outbound, () => sentHistory);
    }

    static string RateHint(string title, string current, double[] history)
    {
        return title + ", Мбит/с\r\n" + (history.Length == 0 ? "Ожидание данных" :
            "Сейчас " + current + "    Пик " + FormatRate(history.Max()));
    }

    static Dictionary<string, Sample> Collect()
    {
        var samples = new Dictionary<string, Sample>(StringComparer.Ordinal);
        foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel ||
                adapter.GetPhysicalAddress().GetAddressBytes().Length == 0) continue;
            string description = adapter.Description.ToLowerInvariant();
            if (description.Contains("virtual") || description.Contains("vpn") || description.Contains("tap-") ||
                description.Contains("wireguard") || description.Contains("hyper-v")) continue;
            try
            {
                var totals = adapter.GetIPStatistics();
                samples[adapter.Id] = new Sample(totals.BytesReceived, totals.BytesSent);
            }
            catch (NetworkInformationException) { }
        }
        return samples;
    }

    async void Tick()
    {
        if (stopped || busy) return;
        if (!received.Visible && !sent.Visible)
        {
            if (previous != null) receivedHistory = sentHistory = new double[0];
            previous = null;
            return;
        }
        busy = true;
        try
        {
            var sample = await Task.Run((Func<Dictionary<string, Sample>>)Collect);
            if (stopped) return;
            long now = Stopwatch.GetTimestamp();
            if (previous != null && now > lastTime)
            {
                long down = 0, up = 0;
                foreach (var adapter in sample)
                {
                    Sample old;
                    if (!previous.TryGetValue(adapter.Key, out old)) continue;
                    down += Math.Max(0, adapter.Value.Received - old.Received);
                    up += Math.Max(0, adapter.Value.Sent - old.Sent);
                }
                double seconds = (double)(now - lastTime) / Stopwatch.Frequency;
                received.Reading = FormatRate(down / seconds);
                sent.Reading = FormatRate(up / seconds);
                receivedHistory = WidgetHints.AppendSample(receivedHistory, down / seconds);
                sentHistory = WidgetHints.AppendSample(sentHistory, up / seconds);
            }
            previous = sample;
            lastTime = now;
        }
        catch (NetworkInformationException)
        {
            if (!stopped) received.Reading = sent.Reading = "--";
            previous = null;
        }
        finally { busy = false; }
    }

    internal static string FormatRate(double bytesPerSecond)
    {
        const double bytesPerMegabit = 125000;
        if (double.IsNaN(bytesPerSecond)) return "--";
        double mbps = Math.Max(0, bytesPerSecond / bytesPerMegabit);
        if (mbps > 0 && mbps < 0.001)
            return "<" + 0.001.ToString("F3", CultureInfo.CurrentCulture);
        if (mbps >= 9999.5) return ">9999";
        int decimals = mbps < 10 ? 3 : mbps < 100 ? 2 : mbps < 1000 ? 1 : 0;
        double rounded = Math.Round(mbps, decimals, MidpointRounding.AwayFromZero);
        if ((decimals == 3 && rounded >= 10) || (decimals == 2 && rounded >= 100) ||
            (decimals == 1 && rounded >= 1000)) decimals--;
        return rounded.ToString("F" + decimals, CultureInfo.CurrentCulture);
    }

    internal static bool ValidTarget(string input)
    {
        return input != null && input.Length <= 256 && Uri.CheckHostName(input.Trim()) != UriHostNameType.Unknown;
    }

    internal static string FindGateway()
    {
        const uint PublicTarget = 0x0808584d; // 77.88.8.8 in network byte order.
        var route = new uint[14];
        IPAddress preferred = GetBestRoute(PublicTarget, 0, route) == 0 && route[3] != 0 ?
            new IPAddress(route[3]) : null;
        try
        {
            var gateways = NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                    (adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                     adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211))
                .SelectMany(adapter => adapter.GetIPProperties().GatewayAddresses.Cast<GatewayIPAddressInformation>())
                .Select(entry => entry.Address)
                .Where(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                    !address.Equals(IPAddress.Any))
                .ToArray();
            IPAddress gateway = gateways.FirstOrDefault(address => address.Equals(preferred)) ??
                gateways.FirstOrDefault();
            return gateway == null ? null : gateway.ToString();
        }
        catch (NetworkInformationException) { return null; }
    }

    internal void ConfigurePing(Label display, Label gatewayDisplay, Func<string> target, Func<string> secondTarget)
    {
        pingTimer = new Timer { Interval = PingIntervalMilliseconds };
        string gateway = null;
        var routeAge = Stopwatch.StartNew();
        bool routeKnown = false;
        var labels = new[] { display, gatewayDisplay };
        var busyChecks = new bool[2];
        Func<int, Task> measure = async index => {
            if (busyChecks[index] || stopped || !labels[index].Visible) return;
            busyChecks[index] = true;
            try
            {
                string address = target();
                string second = null;
                if (index == 1)
                {
                    second = secondTarget();
                    if (second == null && (!routeKnown || routeAge.ElapsedMilliseconds >= 10000))
                    {
                        gateway = await Task.Run((Func<string>)FindGateway);
                        routeKnown = true;
                        routeAge.Restart();
                    }
                    address = second ?? gateway;
                    string[] active = { target(), address };
                    useWindowsPing.IntersectWith(active);
                    foreach (string previousTarget in retryWindowsPing.Keys.Except(active, StringComparer.OrdinalIgnoreCase).ToArray())
                        retryWindowsPing.Remove(previousTarget);
                }
                if (stopped) return;
                PingReading reading = address == null ? null : await MeasurePing(address);
                if (stopped || labels[index].IsDisposed || (index == 0 ? address != target() : second != secondTarget())) return;
                labels[index].Text = reading == null ? "—" :
                    reading.Milliseconds == 0 ? "<1" : reading.Milliseconds.ToString();
                if (index == 0)
                {
                    externalPingTarget = address;
                    externalPingDetails = externalHistory.Add(address, ExternalPingTitle(address), reading);
                }
                else
                {
                    lastSecondTarget = second;
                    gatewayPingDetails = gatewayHistory.Add(address, second == null ? "Пинг шлюза" : "Пинг " + second, reading);
                }
            }
            finally { busyChecks[index] = false; }
        };
        EventHandler update = async (s, e) => await Task.WhenAll(measure(0), measure(1));
        pingTimer.Tick += update;
        display.VisibleChanged += update;
        pingTimer.Start();
    }

    static string ExternalPingTitle(string address)
    {
        return address == MonitorAppearance.DefaultPingTarget ? "Пинг Яндекса" : "Пинг " + address;
    }

    internal string ExternalPingDetails(string address)
    {
        return string.Equals(externalPingTarget, address, StringComparison.OrdinalIgnoreCase) ?
            externalPingDetails : ExternalPingTitle(address) + "\r\nОжидание ответа";
    }

    internal static string FormatPingTime(long milliseconds)
    {
        return milliseconds == 0 ? "<1 мс" : milliseconds + " мс";
    }

    static string PingDetail(string target, PingReading reply)
    {
        if (reply == null) return target + " — нет ответа";
        string address = reply.Address ?? target;
        if (!string.Equals(target, address, StringComparison.OrdinalIgnoreCase))
            address = target + " [" + address + "]";
        string time = reply.Milliseconds == 0 ? "время<1 мс" : "время=" + FormatPingTime(reply.Milliseconds);
        return "Ответ от " + address + ": " + time + (reply.Ttl.HasValue ? " TTL=" + reply.Ttl.Value : "");
    }

    sealed class PingHistory
    {
        readonly Queue<string> lines = new Queue<string>();
        string target;

        internal string Add(string address, string title, PingReading reply)
        {
            if (address != target) { target = address; lines.Clear(); }
            if (address == null) return title + "\r\nШлюз не найден";
            if (lines.Count == 10) lines.Dequeue();
            lines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + PingDetail(address, reply));
            return title + "\r\n" + string.Join("\r\n", lines);
        }
    }

    async Task<PingReading> MeasurePing(string address)
    {
        if (!useWindowsPing.Contains(address))
        {
            PingReply reply = await Probe(address);
            if (reply != null && reply.Status == IPStatus.Success)
                return new PingReading { Milliseconds = reply.RoundtripTime, Address = reply.Address.ToString(),
                    Ttl = reply.Options == null ? (int?)null : reply.Options.Ttl };
            long retryAt;
            if (retryWindowsPing.TryGetValue(address, out retryAt) && pingClock.ElapsedMilliseconds < retryAt)
                return null;
        }
        PingReading reading = await Task.Run(() => ProbeWindows(address));
        if (reading != null) useWindowsPing.Add(address);
        else
        {
            useWindowsPing.Remove(address);
            retryWindowsPing[address] = pingClock.ElapsedMilliseconds + 5000;
        }
        return reading;
    }

    static PingReading ProbeWindows(string address)
    {
        if (Uri.CheckHostName(address) == UriHostNameType.Unknown) return null;
        try
        {
            using (var process = Process.Start(new ProcessStartInfo(
                System.IO.Path.Combine(Environment.SystemDirectory, "ping.exe"),
                "-n 1 -w " + PingTimeoutMilliseconds + " \"" + address + "\"") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.GetEncoding((int)GetOEMCP())
            }))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(1600))
                {
                    if (!process.HasExited) process.Kill();
                    return null;
                }
                return TryParseWindowsPing(output.GetAwaiter().GetResult());
            }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (System.IO.IOException) { return null; }
    }

    internal static PingReading TryParseWindowsPing(string output)
    {
        var time = Regex.Match(output, @"(?:time|время)\s*([=<])\s*([0-9]+)\s*(?:ms|мс)", RegexOptions.IgnoreCase);
        long milliseconds;
        if (!time.Success || !long.TryParse(time.Groups[2].Value, out milliseconds)) return null;
        var ttl = Regex.Match(output, @"\bTTL\s*=\s*([0-9]+)", RegexOptions.IgnoreCase);
        int ttlValue;
        return new PingReading { Milliseconds = time.Groups[1].Value == "<" ? 0 : milliseconds,
            Ttl = ttl.Success && int.TryParse(ttl.Groups[1].Value, out ttlValue) ? (int?)ttlValue : null };
    }

    static async Task<PingReply> Probe(string address)
    {
        try
        {
            using (var ping = new Ping())
            {
                return await ping.SendPingAsync(address, PingTimeoutMilliseconds).ConfigureAwait(false);
            }
        }
        catch (PingException) { return null; }
        catch (System.Net.Sockets.SocketException) { return null; }
        catch (ArgumentException) { return null; }
    }

    internal sealed class NetworkValueLabel : Label
    {
        string reading = "--";
        internal string Reading
        {
            get { return reading; }
            set
            {
                if (reading == value) return;
                reading = AccessibleName = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;
            string separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var ink = new SolidBrush(ForeColor))
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                Graphics graphics = e.Graphics;
                Func<string, float> measure = glyph => graphics.MeasureString(glyph, Font, PointF.Empty, format).Width;
                float pitch = "0123456789".Max(digit => measure(digit.ToString()));
                float reference = 4 * pitch + measure(separator);
                var glyphs = new List<string>();
                for (int i = 0; i < reading.Length;)
                {
                    if (string.CompareOrdinal(reading, i, separator, 0, separator.Length) == 0)
                    {
                        glyphs.Add(separator);
                        i += separator.Length;
                    }
                    else glyphs.Add(reading[i++].ToString());
                }
                float[] widths = glyphs.Select(glyph => glyph.Length == 1 && char.IsDigit(glyph[0]) ?
                    pitch : measure(glyph)).ToArray();
                float total = widths.Sum();
                float line = graphics.MeasureString("0", Font, PointF.Empty, format).Height;
                float sx = Math.Min(1f, Width / Math.Max(1f, Math.Max(total, reference)));
                float sy = Math.Min(1f, Height / Math.Max(1f, line));
                var state = graphics.Save();
                try
                {
                    graphics.TranslateTransform((Width - total * sx) / 2f, (Height - line * sy) / 2f);
                    graphics.ScaleTransform(sx, sy);
                    float x = 0;
                    for (int i = 0; i < glyphs.Count; i++)
                    {
                        graphics.DrawString(glyphs[i], Font, ink, new PointF(x + (widths[i] - measure(glyphs[i])) / 2, 0), format);
                        x += widths[i];
                    }
                }
                finally { graphics.Restore(state); }
            }
        }
    }

    public void Dispose()
    {
        stopped = true;
        timer.Dispose();
        if (pingTimer != null) pingTimer.Dispose();
    }
}
