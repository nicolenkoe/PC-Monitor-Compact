using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class WidgetUiCoordinates : IDisposable
{
    static readonly IntPtr Unaware = new IntPtr(-1);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    readonly IntPtr previous;
    readonly bool restore;

    internal static int Holds;
    internal static bool AllowMove;
    internal static int UiThread;

    internal static bool ThreadIsUnaware
    {
        get
        {
            IntPtr context = GetThreadDpiAwarenessContext();
            if (context == IntPtr.Zero) return true;
            int awareness = GetAwarenessFromDpiAwarenessContext(context);
            return awareness <= 0; // Unaware, or the context could not be read.
        }
    }

    // The widget UI thread is started unaware. UI Automation can switch that
    // thread to per-monitor coordinates and leave it there; do not restore the leak.
    internal static void ReassertUnaware()
    {
        // The widget thread must stay as it was at startup. Switching it makes
        // Windows rebuild the widget font and colors.
        if (System.Threading.Thread.CurrentThread.ManagedThreadId == UiThread && UiThread != 0) return;
        if (ThreadIsUnaware) return;
        SetThreadDpiAwarenessContext(Unaware);
    }

    internal static IntPtr PushPerMonitor()
    {
        return SetThreadDpiAwarenessContext(new IntPtr(-4));
    }

    internal static void PopContext(IntPtr previous)
    {
        if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
    }

    internal static void Permit(Action action)
    {
        bool previous = AllowMove;
        AllowMove = true;
        try { action(); }
        finally { AllowMove = previous; }
    }

    // Returns true when the message is fully handled and the window must not
    // process it. A held window keeps its place even after the thread is unaware
    // again: that switch is what shrinks and shifts the widget.
    internal static bool Block(ref Message message, bool locked)
    {
        bool hold = locked || Holds > 0;
        if (message.Msg == 0x02E0 && hold) return true; // WM_DPICHANGED
        if (message.Msg != 0x0046) return false; // WM_WINDOWPOSCHANGING
        if (AllowMove || (!hold && ThreadIsUnaware)) return false;
        var placement = (NativeWindowPosition)Marshal.PtrToStructure(message.LParam, typeof(NativeWindowPosition));
        placement.Flags |= 0x0001 | 0x0002; // SWP_NOSIZE | SWP_NOMOVE
        Marshal.StructureToPtr(placement, message.LParam, false);
        // WinForms clears those flags if this message is passed on, and the move happens.
        return true;
    }

    internal WidgetUiCoordinates()
    {
        if (System.Threading.Thread.CurrentThread.ManagedThreadId == UiThread && UiThread != 0)
        {
            previous = IntPtr.Zero;
            restore = false;
            return;
        }
        previous = SetThreadDpiAwarenessContext(Unaware); // Fixed WinForms coordinates, scaled once by Windows.
        restore = previous != IntPtr.Zero && GetAwarenessFromDpiAwarenessContext(previous) <= 0;
    }

    public void Dispose()
    {
        if (restore) SetThreadDpiAwarenessContext(previous);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeWindowPosition
    {
        internal IntPtr Window, After;
        internal int X, Y, Width, Height;
        internal uint Flags;
    }
}

internal static class StaThread
{
    internal static Task<T> Run<T>(Func<T> action)
    {
        var done = new TaskCompletionSource<T>();
        var thread = new Thread(() => {
            try { done.TrySetResult(action()); }
            catch (Exception error) { done.TrySetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
