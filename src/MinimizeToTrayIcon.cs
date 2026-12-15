using System;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;

internal sealed class MinimizeToTray : IDisposable
{
    private readonly Form form;
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu;
    private bool disposed, parked;
    private FormWindowState restoreTo = FormWindowState.Normal;

    internal MinimizeToTray(Form form, Action reloadInterface)
    {
        this.form = form;
        menu = new ContextMenuStrip();
        menu.Items.Add("打开主窗口", null, delegate { Restore(); });
        menu.Items.Add("重新加载界面", null, delegate { Restore(); reloadInterface(); });
        menu.Items.Add("任务栏图标设置", null, delegate { Process.Start("ms-settings:taskbar"); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, delegate { form.Close(); });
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
