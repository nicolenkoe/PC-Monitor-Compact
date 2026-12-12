using System;
using System.IO;
using System.Reflection;

static class CheckWindowsPingFallback
{
    const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

    static int Main(string[] args)
    {
        try
        {
            Type traffic;
            using (var resource = Assembly.LoadFrom(args[0]).GetManifestResourceStream("ScreenTranslator.dll"))
            using (var bytes = new MemoryStream())
            {
                resource.CopyTo(bytes);
                traffic = Assembly.Load(bytes.ToArray()).GetType("NetworkTraffic", true);
            }
            var parse = traffic.GetMethod("TryParseWindowsPing", BindingFlags.Static | BindingFlags.NonPublic);
            Expect(parse, "Reply from 8.8.8.8: bytes=32 time=64ms TTL=118\r\n", 64, 118);
            Expect(parse, "Ответ от 1.1.1.1: число байт=32 время=27мс TTL=56\r\n", 27, 56);
            Expect(parse, "Reply from 127.0.0.1: bytes=32 time<1ms TTL=128", 0, 128);
            Expect(parse, "Ответ от 127.0.0.1: число байт=32 время<1мс TTL=128", 0, 128);
            Expect(parse, "Reply from ::1: time<1ms", 0, null);
            Reject(parse, "Request timed out.\r\nPackets: Sent = 1, Received = 0, Lost = 1 (100% loss)");
            Reject(parse, "Превышен интервал ожидания для запроса.\r\nПакетов: отправлено = 1, получено = 0");
            Reject(parse, "Reply from 192.0.2.1: Destination host unreachable.");
            Reject(parse, "Minimum = 0ms, Maximum = 0ms, Average = 0ms");
            Console.WriteLine("Passed Windows ping parser: English/Russian, under one millisecond, IPv6 without TTL, timeout and unreachable.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void Expect(MethodInfo parse, string line, long milliseconds, int? ttl)
    {
        object report = parse.Invoke(null, new object[] { line });
        if (report == null) throw new Exception("Ping response was not parsed: " + line);
        Type type = report.GetType();
        if ((long)type.GetField("Milliseconds", Internal).GetValue(report) != milliseconds ||
            (int?)type.GetField("Ttl", Internal).GetValue(report) != ttl)
            throw new Exception("Unexpected latency or TTL: " + line);
    }

    static void Reject(MethodInfo parse, string line)
    {
        if (parse.Invoke(null, new object[] { line }) != null)
            throw new Exception("A non-reply was treated as successful: " + line);
    }
}
