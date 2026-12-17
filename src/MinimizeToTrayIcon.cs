using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class MinimizeToTray : IDisposable
{
    private readonly Form form;
    private readonly NotifyIcon icon;
    private readonly TrayMenu menu;
    private bool disposed, parked;
    private FormWindowState restoreTo = FormWindowState.Normal;
    private readonly Icon plain;
    private Icon badged, dot;
    private string update;
    private Action told;

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit(); void AddTab(IntPtr w); void DeleteTab(IntPtr w); void ActivateTab(IntPtr w); void SetActiveAlt(IntPtr w);
        void MarkFullscreenWindow(IntPtr w, bool on);
        void SetProgressValue(IntPtr w, ulong done, ulong total); void SetProgressState(IntPtr w, int state);
        void RegisterTab(IntPtr tab, IntPtr w); void UnregisterTab(IntPtr tab); void SetTabOrder(IntPtr tab, IntPtr before); void SetTabActive(IntPtr tab, IntPtr w, uint reserved);
        void ThumbBarAddButtons(IntPtr w, uint count, IntPtr buttons); void ThumbBarUpdateButtons(IntPtr w, uint count, IntPtr buttons); void ThumbBarSetImageList(IntPtr w, IntPtr list);
        void SetOverlayIcon(IntPtr w, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string text);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList { }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    // The program icon with a dot at the top right, or only the dot for the taskbar button.
    internal static Icon Badge(Icon under, int size)
    {
        using (var picture = new Bitmap(size, size))
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float d = under == null ? size * .8F : size * .5F, x = under == null ? size * .1F : size - d, y = under == null ? size * .1F : 0, edge = size * .07F;
            if (under != null)
                using (var large = new Icon(under, 256, 256))
                using (var art = large.ToBitmap()) g.DrawImage(art, 0, 0, size, size);
            g.FillEllipse(Brushes.White, x, y, d, d);
            using (var red = new SolidBrush(Color.FromArgb(235, 68, 56))) g.FillEllipse(red, x + edge, y + edge, d - 2 * edge, d - 2 * edge);
            IntPtr handle = picture.GetHicon();
            try { using (var borrowed = Icon.FromHandle(handle)) return (Icon)borrowed.Clone(); }
            finally { DestroyIcon(handle); }
        }
    }

    // `text` names the waiting update; null removes the dot.
    internal void ShowUpdate(string text)
    {
        if (disposed || text == update) return;
        update = text;
        try
        {
            if (text != null && badged == null) { badged = Badge(plain, SystemInformation.SmallIconSize.Width); dot = Badge(null, SystemInformation.SmallIconSize.Width); }
            icon.Icon = text == null ? plain : badged;
        }
        catch (ExternalException) { }
        icon.Text = text == null ? "LoL Optimizer" : "LoL Optimizer · " + text;
        MarkTaskbar();
    }

    // Windows forgets the overlay whenever the taskbar button is created again.
    private void MarkTaskbar()
    {
        if (disposed || !form.IsHandleCreated || !form.Visible || (update == null && dot == null)) return;
        try
        {
            var bar = (ITaskbarList3)new TaskbarList();
            bar.HrInit();
            bar.SetOverlayIcon(form.Handle, update == null || dot == null ? IntPtr.Zero : dot.Handle, update ?? "");
            Marshal.ReleaseComObject(bar);
        }
        catch (COMException) { }
    }

    internal void Tell(string title, string text, Action clicked)
    {
        if (disposed) return;
        told = clicked;
        icon.ShowBalloonTip(8000, title, text, ToolTipIcon.None);
    }

    internal MinimizeToTray(Form form, TrayMenu menu)
    {
        this.form = form;
        this.menu = menu;
        plain = form.Icon ?? SystemIcons.Application;
        icon = new NotifyIcon { Icon = plain, Text = "LoL Optimizer", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += delegate { Restore(); };
        icon.BalloonTipClicked += delegate { if (told != null) told(); };
        form.VisibleChanged += delegate { if (form.Visible && update != null) form.BeginInvoke(new Action(MarkTaskbar)); };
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
        if (badged != null) badged.Dispose();
        if (dot != null) dot.Dispose();
    }
}
