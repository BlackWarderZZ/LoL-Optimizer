using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// What the tray menu shows; read from the main window each time the menu opens.
internal sealed class TrayState
{
    internal string Status = "", Accent = "", Language = "zh", Update = "";
    internal bool Running, CanStart, CanStop, Automatic, AutomaticEnabled, Bind, BindEnabled, MapEnabled, CloseToTray, Dark;
    internal int Map, Theme;
    // "on" or "off"; anything else means it cannot be switched from here. Null while it is still being read.
    internal string Startup;
    internal Color Dot;
}

// The tray menu in the look of the app: same colours, light or dark, switches that can be flipped without closing it.
internal sealed class TrayMenu : ContextMenuStrip
{
    private const int MenuWidth = 284, RowHeight = 34, OptionWidth = 46;
    private readonly Func<TrayState> read;
    private readonly Action<string> command;
    private readonly Timer clock = new Timer { Interval = 15 };
    private readonly Image logo;
    private readonly List<Entry> entries = new List<Entry>();
    private readonly Entry run;
    private TrayState state = new TrayState();
    private int ticks;

    private sealed class Entry : ToolStripMenuItem
    {
        internal string Label, Glyph, Detail = "";
        internal bool Header, Danger, IsSwitch, On, Mark;
        internal float Knob, Glow;
        // A row of choices: their names, the chosen one, and the place of the moving highlight.
        internal string[] Options;
        internal int Choice, PressedAt = -1;
        internal float Slide;
        internal bool Stays { get { return IsSwitch || Options != null; } }
        protected override void OnMouseDown(MouseEventArgs e) { PressedAt = e.X; base.OnMouseDown(e); }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    internal TrayMenu(Image logo, Func<TrayState> read, Action<string> command)
    {
        this.logo = logo;
        this.read = read;
        this.command = command;
        ShowImageMargin = false;
        Padding = new Padding(0, 6, 0, 6);
        DoubleBuffered = true;
        AllowTransparency = true;
        Renderer = new Painter(this);
        var header = Add("open", "", 58);
        header.Header = true;
        Items.Add(new ToolStripSeparator());
        run = Add("run", "\uE768", RowHeight);
        Add("map", "\uE707", RowHeight).Options = new string[3];
        Add("automatic", "\uE823", RowHeight).IsSwitch = true;
        Add("bind", "\uE950", RowHeight).IsSwitch = true;
        Items.Add(new ToolStripSeparator());
        Add("startup", "\uE7E8", RowHeight).IsSwitch = true;
        Add("closeToTray", "\uE73F", RowHeight).IsSwitch = true;
        Add("theme", "\uE706", RowHeight).Options = new string[3];
        Items.Add(new ToolStripSeparator());
        Add("settings", "\uE713", RowHeight);
        Add("update", "\uE896", RowHeight);
        Add("taskbar", "\uE90E", RowHeight);
        Add("reload", "\uE72C", RowHeight);
        Items.Add(new ToolStripSeparator());
        Add("exit", "\uE711", RowHeight).Danger = true;
        // Windows Forms picks the place of the menu before Opening runs, so the size has to be right before the first click.
        Arrange();
        Opening += delegate { command("menu"); Fill(true); Opacity = 0; ticks = 0; clock.Start(); };
        Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e)
        {
            // The menu closes before the click arrives, so the pointed item decides whether it may.
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && entries.Exists(x => x.Stays && x.Selected)) e.Cancel = true;
            if (!e.Cancel) clock.Stop();
        };
        clock.Tick += delegate { Step(); };
    }

    private Entry Add(string id, string glyph, int height)
    {
        var entry = new Entry { Name = id, Glyph = glyph, AutoSize = false, Tag = height, Margin = Padding.Empty, Padding = Padding.Empty };
        entry.Click += delegate
        {
            int at = entry.PressedAt;
            entry.PressedAt = -1;
            if (entry.Options != null)
            {
                // The keyboard, and a click on the name, move on to the next choice.
                int picked = at < 0 ? -1 : (int)Math.Floor((at - OptionsLeft(entry)) / (OptionWidth * Scale()));
                command(entry.Name + ":" + (picked >= 0 && picked < entry.Options.Length ? picked : (entry.Choice + 1) % entry.Options.Length));
            }
            else command(entry == run && state.Running ? "stop" : entry == run ? "start" : entry.Name);
            if (entry.Stays) Fill(false);
        };
        entries.Add(entry);
        Items.Add(entry);
        return entry;
    }

    private float OptionsLeft(Entry e) { return e.Width - (14 + OptionWidth * e.Options.Length) * Scale(); }

    private static string Word(string language, string zh, string hant, string ja, string en)
    {
        return language == "en" ? en : language == "ja" ? ja : language == "zh-Hant" ? hant : zh;
    }

    private void Arrange()
    {
        float scale = Scale();
        // The base class measures item texts only and would cut the switches off.
        MinimumSize = new Size((int)(MenuWidth * scale), 0);
        foreach (var e in entries) e.Size = new Size((int)(MenuWidth * scale), (int)((int)e.Tag * scale));
    }

    private void Fill(bool opening)
    {
        state = read();
        string l = state.Language;
        BackColor = Panel;
        foreach (var e in entries)
        {
            switch (e.Name)
            {
                case "open": e.Label = "LoL Optimizer"; e.Detail = state.Status; break;
                case "run":
                    e.Label = state.Running ? Word(l, "停止预读", "停止預讀", "先読みを停止", "Stop preloading") : Word(l, "立即预读", "立即預讀", "今すぐ先読み", "Preload now");
                    e.Glyph = state.Running ? "\uE71A" : "\uE768";
                    e.Enabled = state.Running ? state.CanStop : state.CanStart;
                    break;
                case "automatic": e.Label = Word(l, "对局自动预读", "對局自動預讀", "試合時に自動先読み", "Preload at match start"); e.On = state.Automatic; e.Enabled = state.AutomaticEnabled; break;
                case "bind": e.Label = Word(l, "自动绑定出帧线程", "自動綁定出幀執行緒", "描画スレッドを自動固定", "Auto-bind frame thread"); e.On = state.Bind; e.Enabled = state.BindEnabled; break;
                case "map":
                    e.Label = Word(l, "预读地图", "預讀地圖", "先読みマップ", "Map");
                    e.Options = new[] { Word(l, "乱斗", "亂鬥", "ARAM", "ARAM"), Word(l, "峡谷", "峽谷", "SR", "Rift"), Word(l, "全部", "全部", "両方", "Both") };
                    e.Choice = state.Map; e.Enabled = state.MapEnabled;
                    break;
                case "startup": e.Label = Word(l, "开机自启", "開機自動啟動", "Windows 起動時に開始", "Start with Windows"); e.On = state.Startup == "on"; e.Enabled = state.Startup == "on" || state.Startup == "off" || state.Startup == "old"; break;
                case "closeToTray": e.Label = Word(l, "关闭时缩到托盘", "關閉時縮到系統匣", "閉じるとトレイへ", "Close to tray"); e.On = state.CloseToTray; break;
                case "theme":
                    e.Label = Word(l, "主题", "主題", "テーマ", "Theme");
                    e.Options = new[] { Word(l, "浅色", "淺色", "ライト", "Light"), Word(l, "深色", "深色", "ダーク", "Dark"), Word(l, "系统", "系統", "自動", "Auto") };
                    e.Choice = state.Theme;
                    break;
                case "settings": e.Label = Word(l, "打开设置", "開啟設定", "設定を開く", "Settings"); break;
                case "update":
                    e.Mark = state.Update.Length != 0;
                    e.Label = e.Mark ? Word(l, "更新到 ", "更新到 ", "更新：", "Update to ") + state.Update : Word(l, "检查更新", "檢查更新", "更新を確認", "Check for updates");
                    break;
                case "reload": e.Label = Word(l, "重新加载界面", "重新載入介面", "画面を再読み込み", "Reload the window"); break;
                case "taskbar": e.Label = Word(l, "任务栏图标设置", "工作列圖示設定", "タスクバーの設定", "Taskbar icon settings"); break;
                case "exit": e.Label = Word(l, "退出", "結束", "終了", "Exit"); break;
            }
            // Text is what screen readers announce; the painter draws Label itself.
            e.Text = e.Options == null ? e.Label : e.Label + ": " + e.Options[e.Choice];
            if (opening) { e.Knob = e.On ? 1 : 0; e.Glow = 0; e.Slide = e.Choice; e.PressedAt = -1; }
        }
        Arrange();
        Invalidate();
    }

    private void Step()
    {
        ticks++;
        bool changed = false;
        if (Opacity < 1) Opacity = Math.Min(1, Opacity + .14);
        foreach (var e in entries)
        {
            changed |= Toward(ref e.Knob, e.On ? 1 : 0, .24f);
            changed |= Toward(ref e.Slide, e.Choice, .24f);
            changed |= Toward(ref e.Glow, e.Selected && e.Enabled ? 1 : 0, .3f);
        }
        if (ticks % 40 == 0) Fill(false);
        else if (changed) Invalidate();
    }

    private static bool Toward(ref float value, float target, float rate)
    {
        if (value == target) return false;
        value += (target - value) * rate;
        if (Math.Abs(target - value) < .02f) value = target;
        return true;
    }

    private new float Scale() { return Math.Max(96, DeviceDpi) / 96F; }

    private Color Panel { get { return state.Dark ? Color.FromArgb(27, 37, 34) : Color.White; } }
    private Color Ink { get { return state.Dark ? Color.FromArgb(232, 240, 237) : Color.FromArgb(19, 32, 28); } }
    private Color Soft { get { return state.Dark ? Color.FromArgb(137, 155, 148) : Color.FromArgb(106, 122, 116); } }
    private Color Line { get { return state.Dark ? Color.FromArgb(48, 61, 57) : Color.FromArgb(229, 234, 232); } }

    private Color Accent
    {
        get
        {
            switch (state.Accent)
            {
                case "sea": return state.Dark ? Color.FromArgb(122, 167, 255) : Color.FromArgb(37, 99, 235);
                case "violet": return state.Dark ? Color.FromArgb(183, 155, 255) : Color.FromArgb(109, 63, 209);
                case "emerald": return state.Dark ? Color.FromArgb(134, 217, 76) : Color.FromArgb(21, 128, 61);
                case "ember": return state.Dark ? Color.FromArgb(255, 157, 87) : Color.FromArgb(194, 65, 12);
                case "rose": return state.Dark ? Color.FromArgb(255, 143, 163) : Color.FromArgb(190, 18, 60);
                case "ice": return state.Dark ? Color.FromArgb(109, 200, 245) : Color.FromArgb(3, 105, 161);
                default: return state.Dark ? Color.FromArgb(79, 216, 172) : Color.FromArgb(12, 107, 88);
            }
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Windows 11 rounds the corners and draws the shadow; older versions ignore the call.
        int round = 2;
        try { DwmSetWindowAttribute(Handle, 33, ref round, 4); }
        catch (DllNotFoundException) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { clock.Dispose(); if (logo != null) logo.Dispose(); }
        base.Dispose(disposing);
    }

    private static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color Mix(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    private void Draw(Graphics g, Entry e)
    {
        float k = Scale();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var box = new RectangleF(6 * k, 1 * k, e.Width - 12 * k, e.Height - 2 * k);
        Color danger = state.Dark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(198, 40, 40);
        if (e.Glow > 0)
            using (var path = Round(box, 7 * k))
            using (var brush = new SolidBrush(Mix(Panel, e.Danger ? danger : Accent, e.Glow * (state.Dark ? .17f : .09f))))
                g.FillPath(brush, path);
        Color ink = !e.Enabled ? Mix(Panel, Soft, .6f) : e.Danger ? danger : Ink;
        var left = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        using (left)
        using (var text = new Font("Microsoft YaHei UI", 9F * k * 96F / 72F, GraphicsUnit.Pixel))
        {
            if (e.Header)
            {
                if (logo != null)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(logo, new RectangleF(16 * k, (e.Height - 34 * k) / 2, 34 * k, 34 * k));
                }
                using (var bold = new Font("Segoe UI Semibold", 14F * k, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(ink))
                    g.DrawString(e.Label, bold, brush, new RectangleF(60 * k, 10 * k, e.Width - 74 * k, 20 * k), left);
                using (var dot = new SolidBrush(state.Dot)) g.FillEllipse(dot, 63 * k, 37 * k, 7 * k, 7 * k);
                using (var small = new Font("Microsoft YaHei UI", 11.5F * k, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(Soft))
                    g.DrawString(e.Detail, small, brush, new RectangleF(74 * k, 31 * k, e.Width - 88 * k, 19 * k), left);
                return;
            }
            using (var icons = new Font(IconFont, 15F * k, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(e.Danger || !e.Enabled ? ink : Mix(Soft, Accent, e.Glow)))
            {
                // The icon leans toward the pointer a little, like the buttons in the window.
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.DrawString(e.Glyph, icons, brush, new RectangleF((17 + e.Glow * 1.5f) * k, 0, 24 * k, e.Height), left);
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            }
            using (var brush = new SolidBrush(ink))
                g.DrawString(e.Label, text, brush, new RectangleF(46 * k, 0, e.Width - (e.Options != null ? 66 + OptionWidth * e.Options.Length : e.IsSwitch ? 102 : 60) * k, e.Height), left);
        }
        if (e.Mark)
            using (var dot = new SolidBrush(Color.FromArgb(235, 68, 56))) g.FillEllipse(dot, e.Width - 29 * k, (e.Height - 8 * k) / 2, 8 * k, 8 * k);
        if (e.Options != null)
        {
            float x = OptionsLeft(e), w = OptionWidth * k, h = 24 * k, y = (e.Height - h) / 2;
            Color bed = state.Dark ? Color.FromArgb(17, 25, 23) : Color.FromArgb(238, 243, 241);
            using (var path = Round(new RectangleF(x, y, w * e.Options.Length, h), 6.5f * k))
            using (var brush = new SolidBrush(bed)) g.FillPath(brush, path);
            using (var path = Round(new RectangleF(x + e.Slide * w + 2 * k, y + 2 * k, w - 4 * k, h - 4 * k), 5 * k))
            using (var brush = new SolidBrush(e.Enabled ? Accent : Mix(bed, Accent, .4f))) g.FillPath(brush, path);
            using (var center = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var small = new Font("Microsoft YaHei UI", 11.5F * k, GraphicsUnit.Pixel))
                for (int i = 0; i < e.Options.Length; i++)
                    using (var brush = new SolidBrush(Mix(state.Dark ? Color.FromArgb(10, 22, 19) : Color.White, Soft, Math.Min(1, Math.Abs(e.Slide - i)))))
                        g.DrawString(e.Options[i], small, brush, new RectangleF(x + i * w, y, w, h), center);
        }
        if (!e.IsSwitch) return;
        var track = new RectangleF(e.Width - 50 * k, (e.Height - 18 * k) / 2, 33 * k, 18 * k);
        Color off = state.Dark ? Color.FromArgb(77, 95, 89) : Color.FromArgb(170, 184, 178), fill = Mix(off, Accent, e.Knob);
        using (var path = Round(track, 8.9f * k))
        using (var brush = new SolidBrush(e.Enabled ? fill : Mix(Panel, fill, .45f))) g.FillPath(brush, path);
        using (var knob = new SolidBrush(state.Dark && e.Knob > .5f ? Color.FromArgb(10, 22, 19) : Color.White))
            g.FillEllipse(knob, track.X + (3 + 15 * e.Knob) * k, track.Y + 3 * k, 12 * k, 12 * k);
    }

    private static readonly string IconFont = FindIconFont();
    private static string FindIconFont()
    {
        using (var font = new Font("Segoe Fluent Icons", 10F)) return font.Name == "Segoe Fluent Icons" ? font.Name : "Segoe MDL2 Assets";
    }

    private sealed class Painter : ToolStripRenderer
    {
        private readonly TrayMenu menu;
        internal Painter(TrayMenu menu) { this.menu = menu; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(menu.Panel); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            // Windows 11 draws its own border around the rounded corners.
            if (Environment.OSVersion.Version.Build >= 22000) return;
            using (var pen = new Pen(menu.Line)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { menu.Draw(e.Graphics, (Entry)e.Item); }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(menu.Line)) e.Graphics.DrawLine(pen, 14, y, e.Item.Width - 14, y);
        }
    }
}
