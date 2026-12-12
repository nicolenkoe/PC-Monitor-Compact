using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal sealed class MenuOutsideClick : IDisposable
{
    readonly ContextMenuStrip menu;
    readonly MouseCallback callback;
    IntPtr hook;
    int generation;
    bool closing;

    delegate IntPtr MouseCallback(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int type, MouseCallback callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out CaptureCoordinates.NativeRect bounds);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    internal MenuOutsideClick(ContextMenuStrip menu)
    {
        this.menu = menu;
        callback = OnMouse;
        menu.Opened += (s, e) => {
            if (hook == IntPtr.Zero)
                hook = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0);
        };
        menu.Closed += (s, e) => Dispose();
        menu.Disposed += (s, e) => Dispose();
    }

    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        int kind = message.ToInt32();
        if (code >= 0 && (kind == 0x0201 || kind == 0x0204 || kind == 0x0207 || kind == 0x020b))
        {
            try { CheckClick(new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4))); }
            catch (InvalidOperationException) { }
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    void CheckClick(Point point)
    {
        if (closing || !menu.Visible) return;
        bool inside = false;
        var reader = new Thread(() => {
            using (new CaptureCoordinates()) inside = Contains(menu, point);
        }) { IsBackground = true };
        reader.SetApartmentState(ApartmentState.STA);
        reader.Start();
        if (!reader.Join(200) || inside) return;
        closing = true;
        int clickGeneration = generation;
        menu.BeginInvoke((Action)(() => {
            if (generation != clickGeneration) return;
            closing = false;
            if (menu.Visible) menu.Close(ToolStripDropDownCloseReason.AppClicked);
        }));
    }

    static bool Contains(ToolStrip item, Point point)
    {
        if (!item.Visible || !item.IsHandleCreated) return false;
        CaptureCoordinates.NativeRect rect;
        if (GetWindowRect(item.Handle, out rect) && rect.Bounds.Contains(point)) return true;
        foreach (ToolStripItem child in item.Items)
        {
            var childMenu = child as ToolStripMenuItem;
            if (childMenu != null && childMenu.HasDropDownItems && Contains(childMenu.DropDown, point)) return true;
        }
        return false;
    }

    public void Dispose()
    {
        generation++;
        closing = false;
        if (hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }
}
