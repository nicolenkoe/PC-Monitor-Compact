using System;
using System.Runtime.InteropServices;

internal static class PasteInput
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, Input[] input, int size);

    [StructLayout(LayoutKind.Sequential)]
    struct Input { internal uint Type; internal Payload Data; }

    [StructLayout(LayoutKind.Explicit)]
    struct Payload
    {
        [FieldOffset(0)] internal KeyInput Key;
        [FieldOffset(0)] internal MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyInput
    {
        internal ushort VirtualKey, Scan;
        internal uint Flags, Time;
        internal UIntPtr Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        internal int X, Y;
        internal uint Data, Flags, Time;
        internal UIntPtr Extra;
    }

    static Input Key(ushort code, bool up)
    {
        return new Input { Type = 1, Data = new Payload {
            Key = new KeyInput { VirtualKey = code, Flags = up ? 2u : 0u }
        } };
    }

    internal static bool Send() { return SendControlKey(0x56); }
    internal static bool Copy() { return SendControlKey(0x43); }
    internal static void Enter()
    {
        int size = Marshal.SizeOf(typeof(Input));
        if (SendInput(2, new[] { Key(0x0D, false), Key(0x0D, true) }, size) == 1)
            SendInput(1, new[] { Key(0x0D, true) }, size);
    }

    static bool SendControlKey(ushort key)
    {
        var keys = new[] { Key(0x11, false), Key(key, false), Key(key, true), Key(0x11, true) };
        int size = Marshal.SizeOf(typeof(Input));
        uint sent = SendInput((uint)keys.Length, keys, size);
        if (sent > 0 && sent < keys.Length)
            SendInput(2, new[] { Key(key, true), Key(0x11, true) }, size);
        return sent == keys.Length;
    }
}
