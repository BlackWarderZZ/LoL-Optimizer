using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("LoL Optimizer")]
[assembly: AssemblyProduct("LoL Optimizer")]
[assembly: AssemblyCopyright("GPL-3.0")]
[assembly: AssemblyFileVersion("1.1.8.0")]
[assembly: AssemblyDescription("英雄联盟资源预读与出帧线程优化")]
[assembly: AssemblyVersion("1.1.8.0")]

internal static class PreloadProgram
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint msg, IntPtr wParam, IntPtr lParam);
    internal static readonly uint ShowWindowMessage = RegisterWindowMessage("LoLOptimize.RestoreWindow.1");

    [STAThread]
    internal static void Main()
    {
        DarkDwmHelper.EnableDpiAwareness();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var singleInstance = new Mutex(false, @"Local\LoLResourcePreloader"))
        {
            bool owns;
            try { owns = singleInstance.WaitOne(0); }
            catch (AbandonedMutexException) { owns = true; }
            if (!owns)
            {
                if (ShowWindowMessage == 0 || !PostMessage(new IntPtr(0xffff), ShowWindowMessage, IntPtr.Zero, IntPtr.Zero))
                    MessageBox.Show("LoL Optimizer 已经在运行，请从托盘图标打开。", "LoL Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                PreloadWindow.LogUnexpected(e.Exception);
                var window = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<PreloadWindow>(Application.OpenForms));
                if (window != null && e.Exception is System.Runtime.InteropServices.COMException) window.RecoverWebInterface("thread: 0x" + e.Exception.HResult.ToString("X8"));
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                var error = e.ExceptionObject as Exception;
                if (error != null) PreloadWindow.LogUnexpected(error);
            };
            try { Application.Run(new PreloadWindow()); }
            finally { singleInstance.ReleaseMutex(); }
        }
    }
}

internal sealed partial class PreloadWindow : Form
{
    private readonly float dpiScale;
    private readonly TextBox directory = new TextBox { ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None };
    private readonly RoundedButton browse;
    private readonly DarkComboBox maps;
    private readonly ToggleSwitch shared;
    private readonly ToggleSwitch shaders;
    private readonly ToggleSwitch heroes;
    private readonly ToggleSwitch automatic;
    private readonly ToggleSwitch guard;
    private readonly ToggleSwitch bindThread;
    private readonly ToggleSwitch boostPriority;
    private readonly RoundedButton recalibrate;
    private readonly DarkComboBox targetCore;
    private readonly BadgeLabel cpuSummary;
    private readonly StatusDotLabel affinityStatus;
    private readonly RoundedButton start;
    private readonly RoundedButton stop;
    private readonly GlowProgressBar progressBar = new GlowProgressBar();
    private readonly StatusDotLabel status;
    private readonly Label percentLabel;
    private readonly ToolTip toolTip = new ToolTip { InitialDelay = 350, ReshowDelay = 120, AutoPopDelay = 5000 };
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 500 };
    private readonly MatchWatcher watcher = new MatchWatcher();
    private readonly MinimizeToTray tray;
    private readonly AffinityPreferences affinityPreferences;
    private readonly CpuTopologyInfo cpuTopology = CpuTopology.Detect();
    private CancellationTokenSource running;
    private bool monitoring;
    private bool waitingPendingRestore;
    private bool autoRunning;
    private string lastAutoMatch = "";
    private int pendingMatch;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            cp.Style |= 0x00040000; // WS_THICKFRAME, keep native resize borders without a second title bar.
            return cp;
        }
    }

    internal PreloadWindow()
    {
        using (Graphics g = CreateGraphics())
        {
            dpiScale = Math.Max(1.0f, Math.Min(2.5f, g.DpiX / 96f));
        }

        Text = "LoL Optimizer";
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application; }
        catch (Exception) { Icon = SystemIcons.Application; }
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = ThemePalette.CanvasBg;
        ForeColor = ThemePalette.TextPrimary;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;

        browse = new RoundedButton(dpiScale, ButtonKind.Secondary) { Text = "浏览", Font = new Font("Microsoft YaHei UI", 9F) };
        maps = new DarkComboBox(dpiScale) { Font = new Font("Microsoft YaHei UI", 9F), ItemHeight = S(24) };
        shared = new ToggleSwitch(dpiScale) { Checked = true };
        shaders = new ToggleSwitch(dpiScale) { Checked = true };
        heroes = new ToggleSwitch(dpiScale) { Checked = true };
        automatic = new ToggleSwitch(dpiScale) { Checked = true };
        bindThread = new ToggleSwitch(dpiScale);
        boostPriority = new ToggleSwitch(dpiScale);
        guard = new ToggleSwitch(dpiScale) { Checked = true };
        recalibrate = new RoundedButton(dpiScale, ButtonKind.Secondary) { Text = "重新标定" };
        targetCore = new DarkComboBox(dpiScale) { Font = new Font("Microsoft YaHei UI", 9F), ItemHeight = S(24) };
        cpuSummary = new BadgeLabel(dpiScale) { Font = new Font("Microsoft YaHei UI", 8.2F, FontStyle.Bold) };
        affinityStatus = new StatusDotLabel(dpiScale) { InsetWell = false, Font = new Font("Microsoft YaHei UI", 9F), ForeColor = ThemePalette.TextSecondary };
        start = new RoundedButton(dpiScale, ButtonKind.Primary) { Text = "立即预读", Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold) };
        stop = new RoundedButton(dpiScale, ButtonKind.Danger) { Text = "停止", Font = new Font("Microsoft YaHei UI", 9F), Enabled = false };
        status = new StatusDotLabel(dpiScale) { InsetWell = false, Font = new Font("Microsoft YaHei UI", 10.5F), ForeColor = ThemePalette.TextSecondary };
        percentLabel = MakeLabel("就绪", 0, 0, 10, 10, 9F, FontStyle.Bold, ThemePalette.TextMuted, ContentAlignment.MiddleRight);

        directory.Text = "";
        maps.Items.AddRange(new object[] { "极地大乱斗（三张地图）", "召唤师峡谷", "峡谷 + 大乱斗（无需切换）" });
        maps.SelectedIndex = 2;
        if (cpuTopology.Choices != null && cpuTopology.Choices.Length > 0)
        {
            targetCore.Items.AddRange(cpuTopology.Choices);
            targetCore.SelectedIndex = 0;
        }

        BuildShell();
        SetAffinityStatus("绑定已关闭。");
        SetPreloadStatus("正在准备…", null);

        tray = new MinimizeToTray(this, new TrayMenu(TrayLogo(), ReadTrayState, TrayCommand));
#if TEST
        string settingsPath = Path.Combine(Environment.CurrentDirectory, @"work\affinity-preferences-test\affinity.ini");
#else
        string settingsPath = Path.Combine(DataDir, "affinity.ini");
#endif
        affinityPreferences = new AffinityPreferences(settingsPath);
        try
        {
            affinityPreferences.Load();
            maps.SelectedIndex = affinityPreferences.Map;
            automatic.Checked = affinityPreferences.Automatic;
            heroes.Checked = affinityPreferences.Heroes;
            shaders.Checked = affinityPreferences.Shaders;
            shared.Checked = affinityPreferences.Shared;
            guard.Checked = affinityPreferences.Guard;
            directory.Text = GameDirectoryLocator.Detect(affinityPreferences.GameDirectory);
            boostPriority.Checked = affinityPreferences.BoostPriority;
            if (affinityPreferences.Core >= 0)
            {
                if (SelectCore(affinityPreferences.Core))
                {
                    bindThread.Checked = affinityPreferences.Enabled;
                }
                else
                {
                    if (targetCore.Items.Count > 0) targetCore.SelectedIndex = 0;
                    bindThread.Checked = false;
                }
            }
            else
            {
                if (targetCore.Items.Count > 0) targetCore.SelectedIndex = 0;
                bindThread.Checked = affinityPreferences.Enabled;
            }
        }
        catch (IOException)
        {
            directory.Text = GameDirectoryLocator.Detect("");
        }
        catch (UnauthorizedAccessException)
        {
            directory.Text = GameDirectoryLocator.Detect("");
        }

        if (ui.CoreMode == "hardware") SelectCore(cpuTopology.RecommendedCore);
        browse.Click += ChooseDirectory;
        start.Click += delegate { BeginPreload(0); };
        stop.Click += delegate { StopPreload(); };
        recalibrate.Click += delegate { HandleRecalibrate(); };
        timer.Tick += delegate { CheckForMatch(); };
        automatic.CheckedChanged += delegate
        {
            if (!automatic.Checked && autoRunning) StopPreload();
            UpdateMonitoring();
            SaveAffinityPreferences();
        };
        maps.SelectedIndexChanged += delegate { SaveAffinityPreferences(); };
        foreach (ToggleSwitch toggle in new[] { heroes, shaders, shared, guard })
            toggle.CheckedChanged += delegate { SaveAffinityPreferences(); };
        bindThread.CheckedChanged += delegate
        {
            if (!bindThread.Checked)
            {
                if (recorder != null) recorder.Presenter.Mark(0, SelectedCoreIndex());
                GameThreadAffinity.Cancel();
                waitingPendingRestore = GameThreadAffinity.HasPendingRestores();
            }
            else
            {
                waitingPendingRestore = false;
            }
            UpdateMonitoring();
            SaveAffinityPreferences();
        };
        targetCore.SelectedIndexChanged += delegate
        {
            if (bindThread.Checked) CheckAffinity();
            SaveAffinityPreferences();
        };
        boostPriority.CheckedChanged += delegate
        {
            if (bindThread.Checked) CheckAffinity();
            SaveAffinityPreferences();
        };
        ShowPage(0);
        RefreshReview();
        Shown += delegate { UpdateMonitoring(); };
        FormClosing += delegate
        {
            CancelProbe();
            timer.Stop();
            if (running != null) running.Cancel();
            StopFollowing();
            GameThreadAffinity.Shutdown();
        };
    }

    protected override void WndProc(ref Message m)
    {
        // Keep the native resize frame on the sides and bottom. The web header paints the top edge.
        if (m.Msg == 0x0083 && m.LParam != IntPtr.Zero && WindowState == FormWindowState.Normal)
        {
            int top = Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);
            Marshal.WriteInt32(m.LParam, 4, top);
            m.Result = IntPtr.Zero;
            return;
        }
        if (PreloadProgram.ShowWindowMessage != 0 && (uint)m.Msg == PreloadProgram.ShowWindowMessage && tray != null)
        {
            tray.Restore();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkDwmHelper.ApplyWindowChrome(Handle);
        if (!revealed) DarkDwmHelper.Cloak(Handle, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 1 || Height <= 1) return;
        using (var pen = new Pen(ThemePalette.WindowBorder, 1f))
        {
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    private int S(int px)
    {
        return (int)Math.Round(px * dpiScale);
    }

    private void Place(Control control, int x, int y, int width, int height)
    {
        control.AutoSize = false;
        control.SetBounds(S(x), S(y), S(width), S(height));
    }

    private Label MakeLabel(string text, int x, int y, int width, int height, float size, FontStyle style, Color color)
    {
        return MakeLabel(text, x, y, width, height, size, style, color, ContentAlignment.MiddleLeft);
    }

    private Label MakeLabel(string text, int x, int y, int width, int height, float size, FontStyle style, Color color, ContentAlignment align)
    {
        var label = new Label
        {
            Text = text,
            Font = new Font("Microsoft YaHei UI", size, style),
            ForeColor = color,
            BackColor = Color.Transparent,
            TextAlign = align
        };
        Place(label, x, y, width, height);
        return label;
    }

    private void WireWindowDrag(Control control)
    {
        control.MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) DarkDwmHelper.BeginWindowDrag(Handle);
        };
    }

    private void SetAffinityStatus(string text)
    {
        string safe = text ?? "";
        affinityStatus.Text = safe;
        if (safe.StartsWith("已绑定出帧线程 ", StringComparison.Ordinal) || safe.StartsWith("已通过 ETW 实时绑定出帧线程 ", StringComparison.Ordinal))
        {
            affinityStatus.DotColor = ThemePalette.StatusGreen;
            affinityStatus.ForeColor = ThemePalette.TextPrimary;
        }
        else if (safe.IndexOf("失败", StringComparison.Ordinal) >= 0 || safe.IndexOf("请先勾选", StringComparison.Ordinal) >= 0 || safe.IndexOf("拒绝", StringComparison.Ordinal) >= 0 || safe.IndexOf("无法", StringComparison.Ordinal) >= 0)
        {
            affinityStatus.DotColor = ThemePalette.StatusAmber;
            affinityStatus.ForeColor = Color.FromArgb(253, 230, 138);
        }
        else if (safe.IndexOf("标定", StringComparison.Ordinal) >= 0 || safe.IndexOf("等待", StringComparison.Ordinal) >= 0 || safe.IndexOf("监测", StringComparison.Ordinal) >= 0 || safe.IndexOf("尝试", StringComparison.Ordinal) >= 0)
        {
            affinityStatus.DotColor = ThemePalette.AccentCyan;
            affinityStatus.ForeColor = ThemePalette.BadgeText;
        }
        else
        {
            affinityStatus.DotColor = ThemePalette.StatusSlate;
            affinityStatus.ForeColor = ThemePalette.TextSecondary;
        }
        UpdateOverview();
    }

    private void SetPreloadStatus(string text, int? pct)
    {
        ApplyPreloadStatus(text, pct);
        SyncSide();
    }

    private void ApplyPreloadStatus(string text, int? pct)
    {
        string safe = text ?? "";
        status.Text = safe;
        if (pct.HasValue)
        {
            if (pct.Value >= 100 && safe.IndexOf("完成", StringComparison.Ordinal) >= 0)
            {
                status.DotColor = ThemePalette.StatusGreen;
                status.ForeColor = ThemePalette.TextPrimary;
                percentLabel.Text = "已完成 · 100%";
                percentLabel.ForeColor = ThemePalette.StatusGreen;
            }
            else
            {
                status.DotColor = ThemePalette.AccentCyan;
                status.ForeColor = ThemePalette.TextPrimary;
                percentLabel.Text = pct.Value + "%";
                percentLabel.ForeColor = ThemePalette.AccentCyan;
            }
            return;
        }

        if (safe.IndexOf("完成", StringComparison.Ordinal) >= 0)
        {
            status.DotColor = ThemePalette.StatusGreen;
            status.ForeColor = ThemePalette.TextPrimary;
            percentLabel.Text = "已完成 · 100%";
            percentLabel.ForeColor = ThemePalette.StatusGreen;
        }
        else if (safe.IndexOf("失败", StringComparison.Ordinal) >= 0 || safe.IndexOf("无法", StringComparison.Ordinal) >= 0 || safe.IndexOf("请先", StringComparison.Ordinal) >= 0 || safe.IndexOf("请选择", StringComparison.Ordinal) >= 0 || safe.IndexOf("被拒", StringComparison.Ordinal) >= 0)
        {
            status.DotColor = ThemePalette.StatusAmber;
            status.ForeColor = Color.FromArgb(253, 230, 138);
            percentLabel.Text = safe.IndexOf("无法", StringComparison.Ordinal) >= 0 || safe.IndexOf("被拒", StringComparison.Ordinal) >= 0 ? "受限" : "异常";
            percentLabel.ForeColor = ThemePalette.StatusAmber;
        }
        else if (safe.IndexOf("停止", StringComparison.Ordinal) >= 0)
        {
            status.DotColor = ThemePalette.StatusSlate;
            status.ForeColor = ThemePalette.TextSecondary;
            percentLabel.Text = "已停止";
            percentLabel.ForeColor = ThemePalette.TextMuted;
        }
        else if (safe.IndexOf("正在监测", StringComparison.Ordinal) >= 0)
        {
            status.DotColor = ThemePalette.StatusGreen;
            status.ForeColor = ThemePalette.TextSecondary;
            percentLabel.Text = "监测中";
            percentLabel.ForeColor = ThemePalette.StatusGreen;
        }
        else if (safe.IndexOf("已检测到", StringComparison.Ordinal) >= 0 || safe.IndexOf("手动预读", StringComparison.Ordinal) >= 0 || safe.IndexOf("正在打开", StringComparison.Ordinal) >= 0)
        {
            status.DotColor = ThemePalette.AccentCyan;
            status.ForeColor = ThemePalette.TextPrimary;
            percentLabel.Text = "进行中";
            percentLabel.ForeColor = ThemePalette.AccentCyan;
        }
        else
        {
            status.DotColor = ThemePalette.StatusSlate;
            status.ForeColor = ThemePalette.TextSecondary;
            percentLabel.Text = "就绪";
            percentLabel.ForeColor = ThemePalette.TextMuted;
        }
    }

    private void HandleRecalibrate()
    {
        if (!bindThread.Checked)
        {
            Notify("请先勾选自动绑定出帧线程，再点击重新标定。",true);
            return;
        }
        if (!GameResources.IsGameDirectory(directory.Text))
        {
            Notify("请先定位游戏目录。", true);
            return;
        }
        if (PauseForCoach(RunningMatch())) { Notify("海斗助手兼容模式", false); return; }
        GameThreadAffinity.ForceRecalibrate(directory.Text);
        CheckAffinity();
        Notify("已重新开始识别，结果见运行状态。",false);
    }

    private Image LoadBrandImage()
    {
        try
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.png"))
                if (stream != null) using (Image source = Image.FromStream(stream)) return new Bitmap(source);
        }
        catch (Exception) { }
        return Icon.ToBitmap();
    }

    private int SelectedCoreIndex()
    {
        var choice = targetCore.SelectedItem as CpuChoice;
        return choice != null ? choice.Index : cpuTopology.RecommendedCore;
    }

    private bool SelectCore(int coreIndex)
    {
        for (int i = 0; i < targetCore.Items.Count; i++)
        {
            var choice = targetCore.Items[i] as CpuChoice;
            if (choice != null && choice.Index == coreIndex)
            {
                targetCore.SelectedIndex = i;
                return true;
            }
        }
        return false;
    }

    private void SaveAffinityPreferences()
    {
        affinityPreferences.Map = maps.SelectedIndex;
        affinityPreferences.Automatic = automatic.Checked;
        affinityPreferences.Heroes = heroes.Checked;
        affinityPreferences.Shaders = shaders.Checked;
        affinityPreferences.Shared = shared.Checked;
        affinityPreferences.Guard = guard.Checked;
        try
        {
            affinityPreferences.Save(bindThread.Checked, SelectedCoreIndex(), boostPriority.Checked, directory.Text);
            Notify("已保存。", false);
        }
        catch (IOException ex) { Notify("无法保存设置：" + ex.Message, true); }
        catch (UnauthorizedAccessException ex) { Notify("无法保存设置：" + ex.Message, true); }
    }

    private string InspectResources()
    {
        var files = MatchResources.BaseFiles(directory.Text, (MapSelection)maps.SelectedIndex, shared.Checked, shaders.Checked);
        var report = new System.Text.StringBuilder();
        long total = 0;
        int ok = 0;
        foreach (string file in files)
        {
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.ReadByte() < 0) throw new IOException("空文件");
                    total += stream.Length;
                    ok++;
                    report.AppendLine(Path.GetFileName(file) + "    " + (stream.Length / 1048576.0).ToString("F1") + " MiB");
                }
            }
            catch (IOException ex) { report.AppendLine(Path.GetFileName(file) + "    " + ex.Message); }
            catch (UnauthorizedAccessException) { report.AppendLine(Path.GetFileName(file) + "    无读取权限"); }
        }
        return directory.Text + "\n\n当前选项可读 " + ok + "/" + files.Length + " 个资源包，共 " +
            (total / 1048576.0).ToString("F1") + " MiB\n\n" + report + "\n仅读取文件首字节，英雄资源需在对局中识别。";
    }

    private void ChooseDirectory(object sender, EventArgs e)
    {
        if (probeRunning || running != null || InstalledApps.Running(GameResources.ProcessName) || GameThreadAffinity.HasPendingRestores())
        {
            Notify("请在对局外、预读和恢复完成后切换。", true);
            return;
        }
        using (var picker = new FolderBrowserDialog { Description = "选择英雄联盟安装根目录或 Game 文件夹", ShowNewFolderButton = false })
        {
            if (Directory.Exists(directory.Text)) picker.SelectedPath = directory.Text;
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            string path = GameDirectoryLocator.NormalizeCandidate(picker.SelectedPath);
            if (!GameResources.IsGameDirectory(path))
            {
                Notify("请选择英雄联盟安装根目录或 Game 目录，需要对局程序和地图资源目录。", true);
                return;
            }
            UseGameDirectory(path);
            Notify("游戏目录已更新。", false);
        }
    }

    private void PumpClosedBindingRestore()
    {
        if (bindThread.Checked) return;
        bool stillPending = GameThreadAffinity.PumpPendingRestores();
        if (stillPending)
        {
            waitingPendingRestore = true;
            SetAffinityStatus("绑定已关闭；正在后台重试恢复原线程设置…");
            if (!timer.Enabled) timer.Start();
            return;
        }
        if (waitingPendingRestore)
        {
            waitingPendingRestore = false;
            SetAffinityStatus("绑定已关闭；已恢复原线程设置。");
        }
        if (!automatic.Checked && !bindThread.Checked)
        {
            timer.Stop();
            monitoring = false;
        }
    }

    private void UpdateMonitoring()
    {
        timer.Stop();
        monitoring = false;
        bool validDir = GameResources.IsGameDirectory(directory.Text);
        bool pendingRestore = !bindThread.Checked && (waitingPendingRestore || GameThreadAffinity.HasPendingRestores());
        start.Enabled = running == null && validDir;

        if (!bindThread.Checked)
        {
            waitingPendingRestore = pendingRestore;
            SetAffinityStatus(pendingRestore ? "绑定已关闭；正在后台重试恢复原线程设置…" : "绑定已关闭。");
        }

        if (!validDir && running == null)
        {
            SetPreloadStatus("请选择游戏目录。", null);
            if (pendingRestore) timer.Start();
            return;
        }

        if (automatic.Checked || bindThread.Checked || pendingRestore)
        {
            timer.Start();
            CheckForMatch();
        }
        else if (running == null)
        {
            SetPreloadStatus("已关闭自动预读，可点击「立即预读」。", null);
        }
    }

    // A coach session is independent of the user's saved optimizer switches.
    private string coachKey = "";
    private bool coachPaused;
    private DateTime nextCoachRead;
    private long coachLogBytes = -1;

    private bool PauseForCoach(string key, string logs = null)
    {
        if (key != coachKey)
        {
            coachKey = key;
            nextCoachRead = DateTime.MinValue;
            coachLogBytes = -1;
            if (coachPaused) { coachPaused = false; monitoring = false; Push(); }
        }
        if (key == "" || coachPaused || DateTime.UtcNow < nextCoachRead) return coachPaused;
        DateTime launch = MatchStart(key);
        // Client logs can be flushed a few seconds after the game process appears.
        nextCoachRead = (DateTime.Now - launch).TotalSeconds < 20 ? DateTime.UtcNow.AddSeconds(2) : DateTime.MaxValue;
        string cross = ClientDiagnostics.ComponentFolder(directory.Text, "Cross");
        if (String.IsNullOrEmpty(cross) || !File.Exists(Path.Combine(cross, @"coach\coach\LolAICoach.exe")))
        {
            nextCoachRead = DateTime.MaxValue;
            return false;
        }
        if (logs == null) logs = CoachDiagnostics.LogDirectory;
        // Windows directory timestamps may lag while the client keeps the log open.
        try
        {
            using (var stream = new FileStream(Path.Combine(logs, "AI_Coach.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long bytes = stream.Length;
                if (bytes == coachLogBytes) return false;
                coachLogBytes = bytes;
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        if (!CoachDiagnostics.Protect(logs, launch, Int32.Parse(key.Split(':')[0]))) return false;

        coachPaused = true;
        pendingMatch = 0;
        CancelProbe();
        if (running != null) StopPreload();
        if (bindThread.Checked) GameThreadAffinity.Cancel();
        if (followed == key) StopFollowing();
        Push();
        return true;
    }

    private void CheckForMatch()
    {
        // WatchFrames checks the process key every 2.5 s, even with recording disabled.
        if (coachPaused)
        {
            if (GameThreadAffinity.HasPendingRestores()) GameThreadAffinity.PumpPendingRestores();
            return;
        }
        bool validDir = GameResources.IsGameDirectory(directory.Text);
        if (validDir && (automatic.Checked || bindThread.Checked))
        {
            try
            {
                int newProcess = watcher.Observe(!monitoring);
                if (newProcess == 0) newProcess = MatchResources.FindCurrentProcess(directory.Text);
                string key = newProcess == 0 ? "" : MatchResources.ProcessKey(newProcess, directory.Text);
                if (PauseForCoach(key)) return;
                if (newProcess != 0) CancelProbe();
                if (!monitoring && running == null && automatic.Checked) SetPreloadStatus("正在监测下一次对局启动。窗口可最小化。", null);
                else if (!monitoring && running == null) SetPreloadStatus("自动预读已关闭。", null);
                monitoring = true;
                if (automatic.Checked && newProcess != 0)
                {
                    if (key != "" && key != lastAutoMatch)
                    {
                        lastAutoMatch = key;
                        if (running == null) BeginPreload(newProcess);
                        else pendingMatch = newProcess;
                    }
                }
            }
            catch (Win32Exception ex)
            {
                if (running == null) SetPreloadStatus("无法检测游戏进程（错误 " + ex.NativeErrorCode + "）；可手动预读地图。", null);
                return;
            }
            catch (InvalidOperationException)
            {
                if (running == null) SetPreloadStatus("暂时无法检测进程，仍可手动预读。", null);
                return;
            }
        }

        if (bindThread.Checked)
        {
            if (validDir && !coachPaused) ApplyAffinity();
        }
        else if (waitingPendingRestore || GameThreadAffinity.HasPendingRestores())
        {
            PumpClosedBindingRestore();
        }
    }

    private void CheckAffinity()
    {
        if (!PauseForCoach(RunningMatch())) ApplyAffinity();
    }

    private void ApplyAffinity()
    {
        try
        {
            SetAffinityStatus(GameThreadAffinity.TickWithFrames(directory.Text, SelectedCoreIndex(), boostPriority.Checked,
                recorder == null ? null : recorder.Presenter));
        }
        catch (Exception ex) { SetAffinityStatus("线程绑定失败：" + ex.Message); }
    }

    private async void BeginPreload(int processId)
    {
        if (running != null || PauseForCoach(RunningMatch())) return;
        CancelProbe();
        bool fromMonitor = processId != 0;
        // A detected game preloads the map it was launched on (from the client log), not the chosen one:
        // with "ARAM" chosen, 16 of 43 local games (practice tool, Rift, map 453) used to get the wrong map.
        int launchedMap = 0;
        if (fromMonitor)
        {
            try
            {
                var started = ProcessInspector.Read(processId);
                if (started.Running) launchedMap = MatchResources.LaunchedMap(directory.Text, started.StartedUtc.ToLocalTime());
                if (launchedMap != 0 && !File.Exists(MatchResources.MapFile(directory.Text, launchedMap))) launchedMap = 0;
            }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
        }
        string[] files;
        try { files = MatchResources.BaseFiles(directory.Text, (MapSelection)maps.SelectedIndex, shared.Checked, shaders.Checked, launchedMap); }
        catch (IOException ex) { SetPreloadStatus(ex.Message, null); return; }
        bool manualPermissionDenied = false;
        if (processId == 0 && heroes.Checked)
        {
            try { processId = MatchResources.FindCurrentProcess(directory.Text); }
            catch (Win32Exception ex) { manualPermissionDenied = ex.NativeErrorCode == 5; }
            catch (InvalidOperationException) { }
        }
        string gameDirectory = directory.Text;
        bool includeHeroes = heroes.Checked;
        bool protect = guard.Checked;

        var request = new CancellationTokenSource();
        autoRunning = fromMonitor;
        running = request;
        SetBusy(true);
        progressBar.Value = 0;
        string trigger = processId == 0 ? "手动预读" : launchedMap != 0 ? "已检测到对局 · " + MatchResources.MapName(launchedMap) : "已检测到对局";
        SetPreloadStatus(trigger + "，正在打开资源文件…", 0);
        var updates = new Progress<PrefetchProgress>(value =>
        {
            if (running != request || request.IsCancellationRequested || IsDisposed) return;
            progressBar.Value = value.Percent;
            SetPreloadStatus(string.Format("{0} · {1} · {2}%", trigger, value.Name, value.Percent), value.Percent);
        });

        try
        {
            int pid = processId;
            MatchResources.Result result = await Task.Run(() => MatchResources.Run(gameDirectory, files, includeHeroes ? pid : 0, request.Token, protect,
                (name, percent) => ((IProgress<PrefetchProgress>)updates).Report(new PrefetchProgress(name, percent))));
            if (!IsDisposed)
            {
                bool complete = result.Files > 0 && result.Missing == 0 && result.Failed == 0;
                progressBar.Value = complete ? 100 : 0;
                SetPreloadStatus((complete ? "请求完成 · " : "部分资源缺失或读取失败 · ") + "已请求 " + (result.Bytes / 1048576) + " MiB · " + result.Files + " 个文件；" +
                    (fromMonitor ? (launchedMap != 0 ? "按本局地图（" + MatchResources.MapName(launchedMap) + "）；" : "没找到本局地图记录，按设置的地图；") : "") +
                    (includeHeroes ? (manualPermissionDenied || result.HeroPermissionDenied ? "进程访问被拒，未识别英雄；" : (pid == 0 ? "未检测到对局，未预读英雄；" : (result.Heroes == 0 ? "未识别到本局英雄；" : "识别 " + result.Heroes + " 位英雄；"))) : "") +
                    (result.Missing > 0 ? "缺失 " + result.Missing + " 个文件；" : "") +
                    (result.Failed > 0 ? "读取失败 " + result.Failed + " 个文件；" : "") +
                    (automatic.Checked ? " 正在监测下一局。" : ""), complete ? (int?)100 : null);
            }
        }
        catch (LowMemoryException) { if (!IsDisposed) SetPreloadStatus("内存保护已停止预读，已请求的缓存由 Windows 管理。", null); }
        catch (OperationCanceledException) { if (!IsDisposed) SetPreloadStatus("已停止预读。", null); }
        catch (Exception ex) { if (!IsDisposed) SetPreloadStatus("预读失败 · " + ex.Message, null); }
        finally
        {
            autoRunning = false;
            running = null;
            request.Dispose();
            if (!IsDisposed)
            {
                SetBusy(false);
                if (pendingMatch != 0 && automatic.Checked)
                {
                    int next = pendingMatch; pendingMatch = 0;
                    try { if (MatchResources.ProcessKey(next, directory.Text) != "") BeginPreload(next); }
                    catch (Win32Exception ex) { SetPreloadStatus("无法检测游戏进程（错误 " + ex.NativeErrorCode + "）；可手动预读地图。", null); }
                }
                else pendingMatch = 0;
            }
        }
    }

    private void SetBusy(bool busy)
    {
        guard.Enabled = maps.Enabled = shared.Enabled = shaders.Enabled = heroes.Enabled = browse.Enabled = !busy;
        start.Enabled = !busy && GameResources.IsGameDirectory(directory.Text);
        stop.Enabled = busy;
    }

    private void StopPreload()
    {
        if (running == null) return;
        running.Cancel();
        stop.Enabled = false;
        SetPreloadStatus("正在停止…", null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
                CancelProbe();
            liveTimer.Dispose();
            revealTimer.Dispose();
            releaseTimer.Dispose();
            idleTimer.Dispose();
            webStartupTimer.Dispose();
            tray.Dispose();
            timer.Dispose();
            toolTip.Dispose();
        }
        base.Dispose(disposing);
    }

    private struct PrefetchProgress
    {
        internal readonly string Name;
        internal readonly int Percent;

        internal PrefetchProgress(string name, int percent) { Name = name; Percent = percent; }
    }
}
