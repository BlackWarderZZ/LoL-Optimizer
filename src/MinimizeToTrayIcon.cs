using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class MinimizeToTray : IDisposable
{
    private readonly Form form;
    private readonly NotifyIcon icon;
    private readonly TrayMenu menu;
    private bool disposed, parked;
    private FormWindowState restoreTo = FormWindowState.Normal;

    internal MinimizeToTray(Form form, TrayMenu menu)
    {
        this.form = form;
        this.menu = menu;
        icon = new NotifyIcon { Icon = form.Icon ?? SystemIcons.Application, Text = "LoL Optimizer", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += delegate { Restore(); };
        form.Resize += OnResize;
    }

    private void OnResize(object sender, EventArgs e)
    {
        if (disposed || form.WindowState != FormWindowState.Minimized) return;
        HideToTray();
    }

    internal void HideToTray()
    {
        if (disposed || parked) return;
        if (form.WindowState != FormWindowState.Minimized) restoreTo = form.WindowState;
        parked = true;
        form.Hide();
    }

    internal void Restore()
    {
        if (disposed) return;
        // Show first: a WindowState set while the window is hidden is lost, and it would come back minimized.
        form.Show();
        if (parked || form.WindowState == FormWindowState.Minimized)
        {
            parked = false;
            form.WindowState = restoreTo;
        }
        form.Activate();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        form.Resize -= OnResize;
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
    }
}
