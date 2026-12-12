using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class SelectedText
{
    const int MaxCharacters = 12000;
    static int busy;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wp, IntPtr lp,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wp, StringBuilder lp,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int process);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();

    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        internal int Size, Flags;
        internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        internal int Left, Top, Right, Bottom;
    }

    internal static async Task<string> Read(int sourceProcess)
    {
        if (sourceProcess == 0 || Interlocked.Exchange(ref busy, 1) != 0) return null;
        var lookup = Task.Run(() => {
            try { return ReadNativeEdit(sourceProcess) ?? OutsideQuery.Ask("text " + sourceProcess.ToString(), 750); }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
        return await Task.WhenAny(lookup, Task.Delay(750)) == lookup ? await lookup : null;
    }

    internal static async Task<string> CopyFrom(IntPtr window, int sourceProcess)
    {
        if (window == IntPtr.Zero || GetForegroundWindow() != window) return null;
        try
        {
            for (int attempt = 0; attempt < 12 && Control.ModifierKeys != Keys.None; attempt++)
                await Task.Delay(25);
            if (Control.ModifierKeys != Keys.None || GetForegroundWindow() != window) return null;
            uint before = GetClipboardSequenceNumber();
            var original = Clipboard.GetDataObject();
            if (GetClipboardSequenceNumber() != before || !PasteInput.Copy()) return null;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                await Task.Delay(25);
                uint copied = GetClipboardSequenceNumber();
                if (copied == before) continue;
                int owner;
                GetWindowThreadProcessId(GetClipboardOwner(), out owner);
                if (owner != 0 && owner != sourceProcess) return null;
                try
                {
                    if (GetForegroundWindow() != window) return null;
                    string selected = Clipboard.GetText();
                    return selected.Substring(0, Math.Min(selected.Length, MaxCharacters)).Trim();
                }
                finally
                {
                    if (GetClipboardSequenceNumber() == copied)
                    {
                        if (original == null) Clipboard.Clear();
                        else Clipboard.SetDataObject(original, true, 8, 30);
                    }
                }
            }
        }
        catch (ExternalException) { }
        return null;
    }

    static string ReadNativeEdit(int sourceProcess)
    {
        int process;
        int thread = GetWindowThreadProcessId(GetForegroundWindow(), out process);
        if (thread == 0 || process != sourceProcess) return null;
        var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
        if (!GetGUIThreadInfo(thread, ref info) || info.Focus == IntPtr.Zero) return null;
        var name = new StringBuilder(80);
        GetClassName(info.Focus, name, name.Capacity);
        if (!string.Equals(name.ToString(), "Edit", StringComparison.OrdinalIgnoreCase) &&
            !name.ToString().StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)) return null;
        if ((GetWindowLong(info.Focus, -16) & 0x20) != 0) return null; // ES_PASSWORD
        IntPtr selection;
        if (SendMessageTimeout(info.Focus, 0xB0, IntPtr.Zero, IntPtr.Zero, 2, 200, out selection) == IntPtr.Zero ||
            selection.ToInt64() == -1) return null;
        int packed = unchecked((int)selection.ToInt64());
        int start = packed & 0xFFFF, length = (int)((uint)packed >> 16) - start;
        if (length <= 0) return null;
        var text = new StringBuilder(start + Math.Min(length, MaxCharacters) + 1);
        IntPtr copied;
        if (SendMessageTimeout(info.Focus, 0x0D, new IntPtr(text.Capacity), text, 2, 200, out copied) == IntPtr.Zero ||
            text.Length <= start) return null;
        return text.ToString(start, Math.Min(text.Length - start, Math.Min(length, MaxCharacters))).Trim();
    }

}
