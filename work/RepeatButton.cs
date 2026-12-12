using System;
using System.Windows.Forms;

internal sealed class RepeatButton : Button
{
    readonly Timer repeat = new Timer { Interval = 350 };
    bool repeated;

    internal RepeatButton()
    {
        repeat.Tick += (s, e) => {
            repeated = true;
            repeat.Interval = 80;
            base.OnClick(EventArgs.Empty);
        };
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        repeated = false;
        repeat.Interval = 350;
        repeat.Start();
    }

    protected override void OnClick(EventArgs e)
    {
        if (!repeated) base.OnClick(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        repeat.Stop();
        base.OnMouseUp(e);
        repeated = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        repeat.Stop();
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        repeat.Stop();
        base.OnMouseLeave(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) repeat.Dispose();
        base.Dispose(disposing);
    }
}
