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
        menu = new ContextMenuStrip
        {
            Renderer = new TrayMenuRenderer(), ShowImageMargin = false, Padding = new Padding(4, 6, 4, 6),
            Font = new Font("Microsoft YaHei UI", 9.5F), BackColor = Color.White, ForeColor = TrayMenuRenderer.Text
        };
        var open = Item("打开 LoL Optimizer", delegate { Restore(); });
        open.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        menu.Items.Add(open);
        menu.Items.Add(Item("重新加载界面", delegate { Restore(); reloadInterface(); }));
        menu.Items.Add(Item("任务栏图标设置", delegate { Process.Start("ms-settings:taskbar"); }));
        menu.Items.Add(new ToolStripSeparator());
        var quit = Item("退出", delegate { form.Close(); });
        quit.ForeColor = Color.FromArgb(200, 40, 40);
        menu.Items.Add(quit);
        icon = new NotifyIcon { Icon = form.Icon ?? SystemIcons.Application, Text = "LoL Optimizer", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += delegate { Restore(); };
        form.Resize += OnResize;
    }

    private static ToolStripMenuItem Item(string text, EventHandler click)
    {
        var item = new ToolStripMenuItem(text, null, click) { Padding = new Padding(10, 7, 28, 7), Margin = new Padding(0, 1, 0, 1) };
        return item;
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

// Light, flat menu that matches the app: white panel, soft border, rounded blue hover.
internal sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
{
    internal static readonly Color Text = Color.FromArgb(31, 41, 55);
    private static readonly Color Border = Color.FromArgb(214, 220, 230), Hover = Color.FromArgb(234, 241, 255), Line = Color.FromArgb(229, 232, 238);

    internal TrayMenuRenderer() { RoundedEdges = false; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Color.White); }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using (var pen = new Pen(Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        using (var brush = new SolidBrush(Hover))
        {
            int d = 8;
            path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            e.Graphics.FillPath(brush, path);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item.ForeColor == SystemColors.ControlText || e.Item.ForeColor.IsEmpty) e.TextColor = Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
    }
}
