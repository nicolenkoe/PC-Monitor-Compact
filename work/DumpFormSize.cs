using System;
using System.Reflection;
using System.Windows.Forms;

static class DumpFormSize
{
    static void Main()
    {
        string path = @"C:\Users\Админ\AppData\Local\PC Monitor Compact\updates\1.107.0.0-38b2358819a84aae905012db12c127b9\PC-Monitor-Compact.exe";
        var asm = Assembly.LoadFrom(path);
        foreach (Type type in asm.GetTypes())
        {
            if (!typeof(Form).IsAssignableFrom(type) || type == typeof(Form)) continue;
            Console.WriteLine("form " + type.FullName);
            var methods = new System.Collections.Generic.List<MethodBase>();
            methods.AddRange(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
            methods.AddRange(type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            foreach (MethodBase method in methods)
            {
                MethodBody body = method.GetMethodBody();
                if (body == null) continue;
                byte[] il = body.GetILAsByteArray();
                if (il == null) continue;
                Console.WriteLine("  " + method.Name + " il=" + il.Length);
                if (method.Name != ".ctor" && il.Length > 12000) continue;
                if (method.Name != ".ctor") continue;
                for (int i = 0; i < il.Length; i++)
                {
                    if (il[i] == 0x1F && i + 1 < il.Length)
                        Console.WriteLine("    i4.s " + (sbyte)il[i + 1] + " at " + i);
                    else if (il[i] == 0x20 && i + 4 < il.Length)
                    {
                        Console.WriteLine("    i4 " + BitConverter.ToInt32(il, i + 1) + " at " + i);
                        i += 4;
                    }
                }
            }
        }
    }
}
