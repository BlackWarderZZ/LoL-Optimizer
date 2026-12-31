using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// The window's face: an HTML page (src/ui/index.html) in WebView2. The WinForms controls declared in
// PreloadWindowAutoCalibrate.cs stay as the state model; the page reads them through "state" messages
// and changes them through the handlers below, so preload and binding logic are untouched.
internal sealed partial class PreloadWindow
{
    internal const string Version = "1.1.8";
    internal static readonly string DataDir = ResolveDataDir();
    internal static readonly List<string> WebLog = new List<string>();

    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    private readonly List<object[]> pendingToasts = new List<object[]>();
    private Panel model;
    private WebView2 web;
    private TableLayoutPanel webStatus;
    private Label webStatusText;
    private Button webRetry;
    private readonly System.Windows.Forms.Timer webStartupTimer = new System.Windows.Forms.Timer { Interval = 8000 };
    private bool webReady, pushQueued, toolsLoading, reviewLoading, updateBusy, probeRunning;
    private string lastLobbyKey;
    private bool wasInActiveGame;
    private readonly System.Windows.Forms.Timer liveTimer = new System.Windows.Forms.Timer { Interval = 2500 };
    private Updater.Release release;
    private string staged;
    private int page;
    private int probeCore = -1;
    private UiSettings ui;
    private LocalOption compat, gpu, history;

    private static string ResolveDataDir()
    {
        string over = Environment.GetEnvironmentVariable("LOLOPTIMIZE_DATA");
        return String.IsNullOrEmpty(over)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LoLOptimize")
            : over;
    }

    private void BuildShell()
    {
        MinimumSize = new Size(S(620), S(435));

        // The model controls stay "visible" (Button.PerformClick needs that) but sit in a 1-pixel panel under the page.
        model = new Panel { Bounds = new Rectangle(0, 0, 1, 1), TabStop = false };
        model.Controls.AddRange(new Control[] { directory, browse, maps, shared, shaders, heroes, automatic, guard, bindThread,
            boostPriority, recalibrate, targetCore, cpuSummary, affinityStatus, start, stop, progressBar, status, percentLabel });
        foreach (Control c in model.Controls) c.TabStop = false;
        Controls.Add(model);

        string uiFile = Path.Combine(DataDir, "ui.ini");
        bool firstRun = !File.Exists(uiFile);
        ui = UiSettings.Load(uiFile);
        // A new install has nothing to compare with; only an update shows what changed.
        if (firstRun) ui.SeenVersion = Version;
        ClientSize = new Size(S(1040), S(700));
        Color canvas = ui.IsDark ? Color.FromArgb(12, 18, 17) : Color.FromArgb(234, 239, 237);
        BackColor = canvas;
        BuildWebStatus();

        startHidden = ui.TrayOnStartup && Environment.GetCommandLineArgs().Contains("--startup");
        // A start in the tray needs no page at all; it is built when the window is first opened.
        // The frame changes the size when the window is created, so the chosen size is set after that and before it is shown.
        Load += async delegate { ApplyWindowSize(); if (!startHidden) await StartWeb(); };
        VisibleChanged += delegate { PageFollowsWindow(); };
        releaseTimer.Tick += delegate { ReleasePage(); };
        idleTimer.Tick += delegate { idleTimer.Stop(); SetPageMemory(true); };
        Deactivate += delegate { idleTimer.Stop(); idleTimer.Start(); };
        Activated += delegate { idleTimer.Stop(); SetPageMemory(false); };
        Shown += delegate
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { StartupTask.RepairPriority(); }
                catch (Exception ex) { LogUnexpected(ex); }
            });
        };
        // Only the sign-in task may start hidden. Opening the program by hand always shows the window.
        Shown += delegate { if (startHidden) BeginInvoke(new Action(delegate { startHidden = false; tray.HideToTray(); })); };
        // The window stays cloaked until the first page is drawn; a slow start shows the loading text instead.
        revealTimer.Tick += delegate { Reveal(); };
        Shown += delegate { if (!revealed) revealTimer.Start(); };
        Activated += delegate { if (page == 3 || page == 4 || page == 7 || page == 8) RefreshPage(page); };
        liveTimer.Tick += delegate { WatchUpdate(); TrackActiveClient(); WatchFrames(); if (!coachPaused) { WatchFilterChannel(); WatchSide(); } if (page == 8 && Visible) RefreshLiveNvidia(); };
        Shown += delegate { TrackActiveClient(); liveTimer.Start(); };
        liveTimer.Tick += delegate { CheckAutoProbe(); };
    }

    private bool revealed;
    private readonly System.Windows.Forms.Timer revealTimer = new System.Windows.Forms.Timer { Interval = 2500 };

    private bool startHidden;
    private readonly System.Windows.Forms.Timer idleTimer = new System.Windows.Forms.Timer { Interval = 8000 };
    private readonly System.Windows.Forms.Timer releaseTimer = new System.Windows.Forms.Timer { Interval = 20000 };

    // The page is most of this program's memory and is useless in the tray, which is where it sits during a match.
    // Preloading, thread binding and monitoring all live in this class and keep running without it.
    private async void PageFollowsWindow()
    {
        if (IsDisposed || Disposing) return;
        releaseTimer.Stop();
        if (!Visible) { releaseTimer.Start(); return; }
        if (web != null || startHidden || !IsHandleCreated) return;
        revealed = false;
        DarkDwmHelper.Cloak(Handle, true);
        revealTimer.Start();
        await StartWeb();
    }

    private void ReleasePage()
    {
        // Work that reports to the page finishes first; the timer tries again.
        if (Visible || IsDisposed || updateBusy || probeRunning || liveNvidiaChanging) return;
        releaseTimer.Stop();
        revealTimer.Stop();
        webStartupTimer.Stop();
        webReady = false;
        pendingToasts.Clear();
        var view = web;
        web = null;
        if (view == null) return;
        Controls.Remove(view);
        view.Dispose();
        GC.Collect();
    }

    private void Reveal()
    {
        revealTimer.Stop();
        if (revealed || IsDisposed) return;
        revealed = true;
        if (IsHandleCreated) DarkDwmHelper.Cloak(Handle, false);
    }

    private void BuildWebStatus()
    {
        webStatus = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = BackColor, ColumnCount = 1, RowCount = 4 };
        webStatus.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        webStatus.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        webStatus.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        webStatus.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        webStatus.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        webStatusText = new Label
        {
            Anchor = AnchorStyles.None, AutoSize = true, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = ui.IsDark ? Color.Gainsboro : Color.FromArgb(51, 65, 85),
            MaximumSize = new Size(S(500), 0), Text = "正在加载界面…", Margin = new Padding(12), Font = new Font("Microsoft YaHei UI", 10F)
        };
        // Explicit colours: the form still carries the old dark theme's light ForeColor.
        webRetry = new Button
        {
            Name = "retryWebInterface", Text = "重新加载界面", Anchor = AnchorStyles.None, AutoSize = true, Visible = false,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(12, 107, 88), ForeColor = Color.White, Cursor = Cursors.Hand,
            Font = new Font("Microsoft YaHei UI", 9.5F), Padding = new Padding(S(14), S(5), S(14), S(5)), UseVisualStyleBackColor = false
        };
        webRetry.FlatAppearance.BorderSize = 0;
        webRetry.FlatAppearance.MouseOverBackColor = Color.FromArgb(10, 90, 74);
        webRetry.Click += delegate { RetryWebInterface(); };
        webStatus.Controls.Add(webStatusText, 0, 1);
        webStatus.Controls.Add(webRetry, 0, 2);
        Controls.Add(webStatus);
        webStatus.BringToFront();
        webStartupTimer.Tick += delegate { ShowWebProblem("界面加载超时。你可以重新加载界面。", "startup timeout: page did not acknowledge its first state"); };
    }

    private async void RetryWebInterface()
    {
        lastAutoReload = DateTime.MinValue;
        await StartWeb();
    }

    // The page is one local document, so the parts of the browser that serve web sites are left out.
    private const string BrowserSwitches = "--enable-features=NetworkServiceInProcess2 " +
        "--disable-features=SpareRendererForSitePerProcess,msSmartScreenProtection,OptimizationHints,MediaRouter " +
        "--disable-background-networking --disable-component-update --disable-domain-reliability --disable-sync --disable-extensions --no-pings";

    // The home page has just built its 3D model: let the browser hand back what that took, then carry on as usual.
    private async void Settle()
    {
        await Task.Delay(1500);
        SetPageMemory(true);
        await Task.Delay(400);
        if (ActiveForm == this) SetPageMemory(false);
    }

    // Behind another window, most of the page's memory is given back. It returns by itself as the page is used again.
    private void SetPageMemory(bool low)
    {
        try
        {
            if (webReady && web != null && web.CoreWebView2 != null)
                web.CoreWebView2.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
        catch (Exception ex) { WebLog.Add("memory: " + ex.Message); }
    }

    private async Task StartWeb()
    {
        if (IsDisposed || Disposing) return;
        webReady = false;
        webStartupTimer.Stop();
        webStatusText.Text = "正在加载界面…";
        webRetry.Visible = false;
        webStatus.Visible = true;
        webStatus.BringToFront();
        var previous = web;
        WebView2 view = null;
        web = null;
        recoveryPending = false;
        webStartupTimer.Start();
        try
        {
            if (previous != null)
            {
                Controls.Remove(previous);
                previous.Dispose();
            }
            view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
            web = view;
            Controls.Add(view);
            webStatus.BringToFront();
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(DataDir, "WebView2"), new CoreWebView2EnvironmentOptions(BrowserSwitches));
            if (IsDisposed || !ReferenceEquals(web, view)) return;
            await view.EnsureCoreWebView2Async(env);
            if (IsDisposed || !ReferenceEquals(web, view)) return;
            CoreWebView2 core = view.CoreWebView2;
            ApplyZoom(view);
            view.SizeChanged += delegate { if (WindowState != FormWindowState.Minimized) ApplyZoom(view); };
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("LOLOPTIMIZE_DEVTOOLS") == "1";
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            try { core.Settings.IsNonClientRegionSupportEnabled = true; } catch (Exception) { }
            core.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs e)
            {
                if (ReferenceEquals(web, view)) OnWebMessage(s,e);
            };
            core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            bool loaded = false;
            // The page is local; it never navigates anywhere else.
            core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) { if (loaded) e.Cancel = true; loaded = true; };
            core.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (ReferenceEquals(web,view) && !e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    ShowWebProblem("界面页面加载失败。你可以重新加载界面。", "navigation: " + e.WebErrorStatus);
            };
            core.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e)
            {
                if (!ReferenceEquals(web,view)) return;
                var kind=e.ProcessFailedKind;
                if (kind != CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                    kind != CoreWebView2ProcessFailedKind.RenderProcessExited &&
                    kind != CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) return;
                RecoverWebInterface("process: " + kind + ", reason " + e.Reason + ", exit 0x" + e.ExitCode.ToString("X8"));
            };
            view.NavigateToString(Resource("ui.html"));
        }
        catch (Exception ex)
        {
            if (IsDisposed || !ReferenceEquals(web,view)) return;
            var error=ex.GetBaseException();
            ShowWebProblem(error is WebView2RuntimeNotFoundException ? "未找到 Microsoft Edge WebView2 Runtime，安装后可重新加载界面。" : "WebView2 界面启动失败。你可以重新加载界面。",
                "initialization: " + error.GetType().Name + " (0x" + error.HResult.ToString("X8") + ")");
        }
    }

    private void ShowWebProblem(string message,string diagnostic)
    {
        if (IsDisposed || Disposing) return;
        Reveal();
        webStartupTimer.Stop();
        webStatusText.Text = message;
        webRetry.Visible = true;
        webStatus.Visible = true;
        webStatus.BringToFront();
        LogWebProblem(diagnostic);
    }

    private static void LogWebProblem(string diagnostic)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(Path.Combine(DataDir,"ui-startup-error.txt"),DateTimeOffset.Now.ToString("O") + " " + diagnostic);
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }

    // Last line of defence for the UI thread: record the error instead of the .NET crash dialog.
    internal static void LogUnexpected(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(Path.Combine(DataDir, "error.log"), DateTimeOffset.Now.ToString("O") + " " + ex + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception) { }
    }

    private static string Resource(string name)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (s == null) throw new FileNotFoundException("程序缺少界面资源 " + name);
            using (var r = new StreamReader(s)) return r.ReadToEnd();
        }
    }

    private string IconData()
    {
        try
        {
            using (Image source = LoadBrandImage())
            using (var small = new Bitmap(112, 112))
            {
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.DrawImage(source, 0, 0, 112, 112);
                }
                using (var buffer = new MemoryStream())
                {
                    small.Save(buffer, ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
                }
            }
        }
        catch (Exception) { return ""; }
    }

    // ---------- outbound ----------

    private void Post(object message)
    {
        if (!webReady || web == null || IsDisposed) return;
        // WebView2 may only be touched on the UI thread; background work used to lose its messages here.
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => Post(message))); } catch (InvalidOperationException) { }
            return;
        }
        // Even reading CoreWebView2 throws once its browser process is gone (0x8007139F), so all of it stays inside the try.
        try
        {
            var core = web.CoreWebView2;
            if (core != null) core.PostWebMessageAsJson(json.Serialize(message));
        }
        catch (Exception ex)
        {
            WebLog.Add("post: " + ex.Message);
            if (ex is System.Runtime.InteropServices.COMException) RecoverWebInterface("post: 0x" + ex.HResult.ToString("X8"));
        }
    }

    private bool recoveryPending;
    private DateTime lastAutoReload = DateTime.MinValue;

    // The browser process can exit underneath us (runtime update, GPU driver reset, crash). Rebuild once on our own;
    // only a second failure within a minute asks the user.
    internal void RecoverWebInterface(string diagnostic)
    {
        // ProcessFailed and a failed message post can describe the same dead view.
        if (IsDisposed || Disposing || recoveryPending) return;
        recoveryPending = true;
        webReady = false;
        if ((DateTime.Now - lastAutoReload).TotalSeconds > 60)
        {
            lastAutoReload = DateTime.Now;
            LogWebProblem(diagnostic + " (auto reload)");
            var failed = web;
            BeginInvoke(new Action(async delegate {
                if (ReferenceEquals(web, failed)) await StartWeb();
            }));
        }
        else ShowWebProblem("界面连续两次异常退出。你可以重新加载界面。", diagnostic);
    }

    private static Dictionary<string, object> Msg(string type)
    {
        return new Dictionary<string, object> { { "t", type } };
    }

    // Called by every status change; several changes within one message-loop turn become one update.
    private void Push()
    {
        if (!webReady || pushQueued || !IsHandleCreated) return;
        pushQueued = true;
        BeginInvoke(new Action(SendState));
    }

    private void UpdateOverview() { Push(); }

    private void SyncSide() { Push(); }

    private Image TrayLogo()
    {
        try { return LoadBrandImage(); }
        catch (Exception) { return null; }
    }

    private TrayState ReadTrayState()
    {
        Color dot = status.DotColor;
        return new TrayState
        {
            Status = TrayText(), Dot = dot == ThemePalette.AccentCyan ? Color.FromArgb(37, 140, 235) : dot,
            Running = running != null, CanStart = start.Enabled && !coachPaused, CanStop = stop.Enabled,
            Automatic = automatic.Checked, AutomaticEnabled = automatic.Enabled, Bind = bindThread.Checked, BindEnabled = bindThread.Enabled,
            Map = maps.SelectedIndex, MapEnabled = maps.Enabled, CloseToTray = ui.CloseToTray, Theme = ui.Theme == "dark" ? 1 : ui.Theme == "system" ? 2 : 0, Startup = startupState,
            Dark = ui.IsDark, Accent = ui.Accent, Language = ui.Language, Update = release == null ? "" : release.Version.ToString(3)
        };
    }

    private string startupState;
    private bool startupBusy;

    // Asking the task scheduler takes a moment, so the menu opens first and the switch follows.
    private void ReadStartup(bool change, bool value)
    {
        if (startupBusy) return;
        startupBusy = true;
        System.Threading.Tasks.Task.Run(delegate
        {
            string state = "unknown", problem = null;
            try { if (change) StartupTask.Change(value); }
            catch (Exception ex) { problem = ex.Message; }
            try { state = StartupTask.State(); }
            catch (Exception) { }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    startupState = state; startupBusy = false;
                    if (!change) return;
                    if (problem != null) Notify("无法更改开机自启：" + problem, true);
                    PostStartup();
                }));
            }
            catch (InvalidOperationException) { }
        });
    }

    private void SetUi(string key, object value)
    {
        ui.Set(key, value);
        try { ui.Save(); }
        catch (Exception ex) { Notify("无法保存界面设置：" + ex.Message, true); }
        var m = Msg("uiSaved");
        m["ui"] = ui.ToDictionary();
        Post(m);
    }

    private string TrayText()
    {
        int i = Array.IndexOf(new[] { "zh", "zh-Hant", "ja", "en" }, ui.Language);
        if (i < 0) i = 0;
        if (coachPaused) return new[] { "海斗助手兼容模式", "海鬥助手相容模式", "メイヘム互換モード", "Coach compatibility mode" }[i];
        if (running != null) return new[] { "正在预读 ", "正在預讀 ", "先読み中 ", "Preloading " }[i] + progressBar.Value + "%";
        string tone = Tone(status.DotColor);
        if (tone == "warn") return new[] { "需要注意，打开窗口查看", "需要注意，開啟視窗查看", "確認が必要です", "Needs attention" }[i];
        return automatic.Checked ? new[] { "等你开局", "等你開局", "試合を待っています", "Waiting for your match" }[i] :
            new[] { "自动预读已关闭", "自動預讀已關閉", "自動先読みはオフ", "Automatic preload is off" }[i];
    }

    private void TrayCommand(string id)
    {
        switch (id)
        {
            case "open": tray.Restore(); break;
            case "start": if (start.Enabled) BeginPreload(0); break;
            case "stop": if (stop.Enabled) StopPreload(); break;
            case "automatic": if (automatic.Enabled) automatic.Checked = !automatic.Checked; break;
            case "bind": if (bindThread.Enabled) bindThread.Checked = !bindThread.Checked; break;
            case "menu": ReadStartup(false, false); break;
            case "map:0": case "map:1": case "map:2": if (maps.Enabled) maps.SelectedIndex = id[4] - '0'; break;
            case "startup": if (!startupBusy) { bool on = startupState != "on"; startupState = on ? "on" : "off"; ReadStartup(true, on); } break;
            case "closeToTray": SetUi("closeToTray", !ui.CloseToTray); break;
            case "theme:0": SetUi("theme", "light"); break;
            case "theme:1": SetUi("theme", "dark"); break;
            case "theme:2": SetUi("theme", "system"); break;
            case "settings": tray.Restore(); ShowPage(6); break;
            case "update":
                tray.Restore();
                // With a version waiting the update window opens over the current page; otherwise Settings checks again.
                if (release != null) { if (webReady) Post(Msg("updateOpen")); else openUpdate = true; }
                else { ShowPage(6); CheckUpdate(true); }
                break;
            case "reload": tray.Restore(); RetryWebInterface(); break;
            case "taskbar": System.Diagnostics.Process.Start("ms-settings:taskbar"); break;
            case "exit": Close(); break;
        }
        Push();
    }

    private static string Tone(Color c)
    {
        if (c == ThemePalette.StatusGreen) return "ok";
        if (c == ThemePalette.StatusAmber) return "warn";
        if (c == ThemePalette.AccentCyan) return "busy";
        return "idle";
    }

    private void SendState()
    {
        pushQueued = false;
        var s = Msg("state");
        s["status"] = status.Text;
        s["tone"] = Tone(status.DotColor);
        s["badge"] = percentLabel.Text;
        s["pct"] = progressBar.Value;
        s["running"] = running != null;
        s["coachPaused"] = coachPaused;
        s["canStart"] = start.Enabled && !coachPaused;
        s["canStop"] = stop.Enabled;
        s["locked"] = !maps.Enabled;
        s["dir"] = directory.Text;
        s["dirValid"] = GameResources.IsGameDirectory(directory.Text);
        s["map"] = maps.SelectedIndex;
        s["shared"] = shared.Checked;
        s["shaders"] = shaders.Checked;
        s["heroes"] = heroes.Checked;
        s["automatic"] = automatic.Checked;
        s["guard"] = guard.Checked;
        s["bind"] = bindThread.Checked;
        s["boost"] = boostPriority.Checked;
        s["core"] = SelectedCoreIndex();
        s["affinity"] = affinityStatus.Text;
        s["affinityTone"] = Tone(affinityStatus.DotColor);
        s["autoEnabled"] = automatic.Enabled;
        s["bindEnabled"] = bindThread.Enabled;
        s["probing"] = probeRunning;
        s["coreMode"] = ui.CoreMode;
        s["probeCached"] = ui.CoreMode == "smart" && probeCached;
        Post(s);
    }

    private Dictionary<string, object> InitData()
    {
        var m = Msg("init");
        m["version"] = Version;
        m["icon"] = IconData();
        m["recommended"] = cpuTopology.RecommendedCore;
        m["cores"] = (cpuTopology.Choices ?? new CpuChoice[0]).Select(c => new Dictionary<string, object>
        {
            { "cpu", c.Index }, { "core", c.CoreIndex }, { "perf", c.IsPerformanceCore }, { "hybrid", c.IsHybrid }, { "smt", c.IsSmtSibling }
        }).ToList();
        m["configDir"] = DataDir;
        m["exePath"] = Application.ExecutablePath;
        m["page"] = page;
        m["ui"] = ui.ToDictionary();
        var screen = Screen.FromControl(this);
        m["windowSizes"] = WindowSizes(screen.WorkingArea);
        m["updateRepo"] = Updater.Feed == null ? "" : (Updater.Repo.Length > 0 ? Updater.Repo : "测试源");
        return m;
    }

    private void Notify(string text, bool warn)
    {
        if (!webReady)
        {
            // Nobody sees these in the tray; keep only the latest few for the next time the window opens.
            pendingToasts.RemoveAll(t => (string)t[0] == text);
            pendingToasts.Add(new object[] { text, warn });
            if (pendingToasts.Count > 3) pendingToasts.RemoveAt(0);
            return;
        }
        var m = Msg("toast");
        m["text"] = text;
        m["warn"] = warn;
        Post(m);
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index > 8) return;
        page = index;
        var m = Msg("nav");
        m["page"] = index;
        Post(m);
        RefreshPage(index);
    }

    private void RefreshPage(int index)
    {
        if (!webReady) return;
        if (index == 3) PostSystem();
        if (index == 7) PostGraphicsPreset();
        if (index == 3 || index == 8) PostAdvanced();
        if (index == 4 || index == 8) RefreshTools();
        if (index == 4) RefreshCoach();
        if (index == 1 || index == 6) ReportClients();
        if (index == 6) PostStartup();
        if (index == 0 || index == 5) RefreshReview();
    }

    private void TrackActiveClient()
    {
        if (IsDisposed || probeRunning || running != null || GameThreadAffinity.HasPendingRestores()) return;
        var active=ActiveClients.Detect();
        string key=active.Key;
        bool inGame=active.Games.Length!=0;
        bool gameChanged=wasInActiveGame!=inGame;
        bool shouldFollowLobby=key!=lastLobbyKey || (wasInActiveGame&&!inGame);
        lastLobbyKey=key;
        wasInActiveGame=inGame;
        string target=active.Target(shouldFollowLobby);
        if (target!=null && !String.Equals(target,directory.Text,StringComparison.OrdinalIgnoreCase))
            UseGameDirectory(target);
        else if(gameChanged && (page==3 || page==7 || page==8)) RefreshPage(page);
    }

    private void ReportClients()
    {
        var msg = Msg("clients");
        msg["activePath"] = directory.Text;
        msg["activeReady"] = GameResources.IsGameDirectory(directory.Text);
        foreach (string id in new[] { "riot", "cn" })
        {
            string path = ClientDiagnostics.Find(directory.Text,id=="riot");
            bool ready = GameResources.IsGameDirectory(path);
            msg[id] = new { path = path ?? "未发现常用目录，可在资源预读页手选", ready = ready,
                current = ready && String.Equals(path,directory.Text,StringComparison.OrdinalIgnoreCase) };
        }
        Post(msg);
    }

    private async void SearchGameDirectories()
    {
        string current = directory.Text;
        try
        {
            string suggested = await Task.Run(() => GameDirectoryLocator.Detect(current));
            if (IsDisposed) return;
            if (!GameResources.IsGameDirectory(directory.Text) && GameResources.IsGameDirectory(suggested) &&
                !probeRunning && running == null && !InstalledApps.Running(GameResources.ProcessName))
                UseGameDirectory(suggested);
            else
                ReportClients();
            var cn = ClientDiagnostics.Find(directory.Text, false);
            var riot = ClientDiagnostics.Find(directory.Text, true);
            string status = GameResources.IsGameDirectory(cn) && GameResources.IsGameDirectory(riot)
                ? "已找到国服和国际服。"
                : GameResources.IsGameDirectory(directory.Text) || GameResources.IsGameDirectory(cn) || GameResources.IsGameDirectory(riot)
                    ? "已更新客户端列表。" : "未找到可用客户端，请手动浏览。";
            Notify(status, !GameResources.IsGameDirectory(directory.Text));
        }
        catch (Exception ex) { if (!IsDisposed) Notify(ex.GetBaseException().Message, true); }
    }

    private void UseGameDirectory(string path)
    {
        directory.Text = path;
        SaveAffinityPreferences();
        UpdateMonitoring();
        Push();
        ReportClients();
        if (page == 3) PostSystem();
        if (page == 7) PostGraphicsPreset();
        if (page == 8) PostAdvanced();
        RefreshReview();
    }

    // ---------- inbound ----------

    private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        Dictionary<string, object> m;
        try { m = json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); }
        catch (Exception) { return; }
        if (m == null) return;
        // Run outside the WebView2 event: folder pickers, message boxes and the clipboard pump messages,
        // and WebView2 does not support nested message loops inside its own callbacks.
        BeginInvoke(new Action(delegate
        {
            try { Dispatch(Str(m, "t"), m); }
            catch (Exception ex) { Notify(ex.GetBaseException().Message, true); Push(); }
        }));
    }

    private static string Str(Dictionary<string, object> m, string key)
    {
        object v;
        return m.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
    }

    private static int Int(Dictionary<string, object> m, string key)
    {
        object v;
        return m.TryGetValue(key, out v) && v != null ? Convert.ToInt32(v) : -1;
    }

    private static bool Bool(Dictionary<string, object> m, string key)
    {
        object v;
        return m.TryGetValue(key, out v) && v is bool && (bool)v;
    }

    private void Dispatch(string type, Dictionary<string, object> m)
    {
        switch (type)
        {
            case "ready":
                webReady = true;
                Post(InitData());
                SendState();
                if (lastProbe != null) Post(lastProbe);
                foreach (object[] t in pendingToasts) Notify((string)t[0], (bool)t[1]);
                pendingToasts.Clear();
                RefreshPage(page);
                if (page != 0 && page != 5) RefreshReview();
                PostSelfCheck(false);
                if (ui.AutoUpdate && Updater.Feed != null && release == null && ui.DueForCheck()) CheckUpdate(false);
                else if (lastUpdate != null) Post(lastUpdate);
                else PostUpdate(Updater.Feed == null ? "unconfigured" : "idle", null);
                if (openUpdate && release != null) Post(Msg("updateOpen"));
                openUpdate = false;
                break;
            case "uiRendered":
                if (!webReady) break;
                webStartupTimer.Stop();
                webStatus.Visible = false;
                Reveal();
                break;
            case "update":
                string step = Str(m, "action");
                if (step == "check") CheckUpdate(true);
                else if (step == "download") DownloadUpdate();
                else if (step == "apply") ApplyUpdate();
                else if (step == "page" && release != null && release.Page.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) Process.Start(release.Page);
                break;
            case "log":
                WebLog.Add(Str(m, "text"));
                break;
            case "drag":
                DarkDwmHelper.BeginWindowDrag(Handle);
                break;
            case "resizeTop":
                if (WindowState == FormWindowState.Normal) DarkDwmHelper.BeginWindowDrag(Handle, 12);
                break;
            case "clients": ReportClients(); break;
            case "scanClients": SearchGameDirectories(); break;
            case "client":
                string clientId = Str(m, "id");
                if (clientId != "cn" && clientId != "riot") break;
                if (!browse.Enabled || running != null || probeRunning || GameThreadAffinity.HasPendingRestores() || InstalledApps.Running(GameResources.ProcessName))
                { Notify("请在对局外、预读和恢复完成后切换。",true); ReportClients(); break; }
                string nextPath = ClientDiagnostics.Find(directory.Text,clientId=="riot");
                if (!GameResources.IsGameDirectory(nextPath)) { Notify("安装未完成，保留当前目录。",true); ReportClients(); break; }
                UseGameDirectory(nextPath);
                Notify("已切换游戏目录。",false);
                break;
            case "nav":
                page = Math.Max(0, Math.Min(8, Int(m, "page")));
                RefreshPage(page);
                break;
            case "set":
                ToggleSwitch target = Toggle(Str(m, "key"));
                if (target != null && target.Enabled) target.Checked = Bool(m, "value");
                Push();
                break;
            case "map":
                int map = Int(m, "value");
                if (maps.Enabled && map >= 0 && map < maps.Items.Count) maps.SelectedIndex = map;
                Push();
                break;
            case "core":
                int cpu = Int(m, "value");
                SetCoreMode("manual", cpu);
                break;
            case "coreMode":
                SetCoreMode(Str(m, "value"), -1);
                break;
            case "start":
                if (start.Enabled) BeginPreload(0);
                break;
            case "stop":
                StopPreload();
                break;
            case "browse":
                if (browse.Enabled) ChooseDirectory(this, EventArgs.Empty);
                break;
            case "inspect":
                PostInspect();
                break;
            case "probe":
                RunProbe(false);
                break;
            case "adopt":
                if (!probeRunning && probeCore >= 0 && probeCore != SelectedCoreIndex()) SetCoreMode("manual", probeCore);
                Push();
                break;
            case "recalibrate":
                HandleRecalibrate();
                break;
            case "settle": Settle(); break;
            case "advanced": PostAdvanced(); break;
            case "liveNvidia": RefreshLiveNvidia(); break;
            case "liveNvidiaChange":
                string liveAction=Str(m,"action");
                if (liveAction=="batteryOn" || liveAction=="batteryOff" || liveAction=="batteryUndo" ||
                    liveAction=="latencyApp" || liveAction=="latencyAppUndo") ChangeLiveNvidia(liveAction,Int(m,"value"));
                break;
            case "selfCheck": PostSelfCheck(true); break;
            case "gpuFps":
                ApplyHardwareDriver(m,false);
                break;
            case "latency":
                ApplyHardwareDriver(m,true);
                break;
            case "act":
                if (AcceptSystemAction(m)) Act(Str(m, "id"));
                break;
            case "undo":
                if (AcceptSystemAction(m)) Undo(Str(m, "id"));
                break;
            case "graphicsPreset":
                ApplyGraphicsPreset(Str(m,"path"),Bool(m,"undo"),Int(m,"request"));
                break;
            case "presetDriver":
                ApplyPresetDriver(m);
                break;
            case "restoreAll":
                if (AcceptSystemAction(m,true)) RestoreAll();
                break;
            case "open":
                Open(Str(m, "id"));
                break;
            case "openUrl":
                // Only the project pages shown on the About card; never an address coming from elsewhere.
                string url = Str(m, "url");
                if (url == "https://github.com/Unde2Sky/LoL-Resource-Preloader" || url == "https://github.com/BlackWarderZZ/LoL-Optimizer" ||
                    url == "https://github.com/BlackWarderZZ/LoL-Optimizer/issues")
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                break;
            case "report": PostReport(Str(m, "id")); break;
            // The manual lists the rows of these pages, which come with their data.
            case "manual": PostSystem(); RefreshTools(); break;
            case "reload":
                RefreshReview();
                Notify("已重新读取对局日志。", false);
                break;
            case "ui":
                object value;
                m.TryGetValue("value", out value);
                if (new[] { "filterGuard", "coreMode", "probeBoot", "manualCore", "smartCore" }.Contains(Str(m, "key"))) break;
                ui.Set(Str(m, "key"), value);
                if (Str(m, "key") == "zoom") ApplyZoom(web);
                if (Str(m, "key") == "window") ApplyWindowSize();
                if (!ui.RecordFrames) StopFollowing();
                try { ui.Save(); if (Str(m, "key") != "seenVersion" && Str(m, "key") != "tourSeen") Notify("已保存。",false); }
                catch (Exception ex) { Notify("无法保存界面设置：" + ex.Message, true); }
                break;
            case "reset":
                RestorePageDefaults(Str(m,"page"));
                break;
            case "diag":
                try { Clipboard.SetText(DiagnosticText()); Notify("已复制诊断信息，可直接粘贴到反馈里。", false); }
                catch (Exception ex) { Notify("无法写入剪贴板：" + ex.Message, true); }
                break;
            case "startup":
                try { StartupTask.Change(Bool(m, "value")); Notify("已保存。", false); }
                finally { PostStartup(); }
                break;
            case "win":
                string action = Str(m, "action");
                if (action == "min") tray.HideToTray();
                else if (action == "maximize") WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                else if (action == "exit") Close();
                else if (action == "close")
                {
                    if (ui.CloseToTray) tray.HideToTray();
                    else Close();
                }
                break;
        }
    }

    // Window sizes to choose from, in screen pixels. Only those between the default size and the screen are offered.
    private static readonly Size[] Sizes = { new Size(1280, 800), new Size(1600, 900), new Size(1920, 1080), new Size(2560, 1440), new Size(3840, 2160) };

    private List<string> WindowSizes(Rectangle area)
    {
        return Sizes.Where(s => s.Width > S(1040) && s.Height > S(700) && s.Width <= area.Width && s.Height <= area.Height).Select(s => s.Width + "x" + s.Height).ToList();
    }

    private void ApplyWindowSize()
    {
        var area = Screen.FromControl(this).WorkingArea;
        bool maximize = ui.Window == "max";
        var size = new Size(S(1040), S(700));
        if (!maximize && WindowSizes(area).Contains(ui.Window))
        {
            string[] parts = ui.Window.Split('x');
            size = new Size(Int32.Parse(parts[0]), Int32.Parse(parts[1]));
        }
        size = new Size(Math.Min(size.Width, area.Width), Math.Min(size.Height, area.Height));
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        Bounds = new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
        // The size above is what the window goes back to.
        if (maximize) WindowState = FormWindowState.Maximized;
    }

    // A large window shows a larger interface, at about half the rate the window grows, in steps of 5 %.
    internal static double Fit(double width, double height)
    {
        double room = Math.Min(width / 1120, height / 760);
        return room <= 1 ? 1 : Math.Min(2.5, 1 + Math.Floor((room - 1) * .6 * 20) / 20);
    }

    private void ApplyZoom(WebView2 view)
    {
        if (view == null) return;
        try
        {
            double zoom = ui.Zoom / 100.0 * Fit(view.Width * 96.0 / DeviceDpi, view.Height * 96.0 / DeviceDpi);
            if (Math.Abs(view.ZoomFactor - zoom) > .001) view.ZoomFactor = zoom;
        }
        catch (Exception ex) { WebLog.Add("zoom: " + ex.Message); }
    }

    // Plain-text summary for bug reports. It holds hardware and paths, nothing about accounts.
    private string DiagnosticText()
    {
        var lines = new List<string>();
        lines.Add("LoL Optimizer " + Version);
        lines.Add("Windows: " + RegistryText(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName") + " " +
            RegistryText(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion") + " (build " + Environment.OSVersion.Version.Build + ")");
        lines.Add("CPU: " + RegistryText(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString").Trim() + " · " + Environment.ProcessorCount + " 线程");
        try
        {
            using (var adapters = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                if (adapters != null)
                    foreach (string name in adapters.GetSubKeyNames())
                        using (var key = adapters.OpenSubKey(name))
                        {
                            object desc = key == null ? null : key.GetValue("DriverDesc");
                            if (desc != null) lines.Add("GPU: " + desc + " · 驱动 " + key.GetValue("DriverVersion"));
                        }
        }
        catch (Exception) { }
        var screen = Screen.PrimaryScreen.Bounds;
        lines.Add("显示: " + screen.Width + "x" + screen.Height + " · DPI " + DeviceDpi);
        string runtime;
        try { runtime = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (Exception) { runtime = "未找到"; }
        lines.Add("WebView2: " + runtime);
        lines.Add("游戏目录: " + (directory.Text.Length > 0 ? directory.Text : "未选择") + (GameResources.IsGameDirectory(directory.Text) ? "" : "（无效）"));
        lines.Add("界面: " + ui.Language + " · " + ui.Theme + " · " + ui.Zoom + "%");
        lines.Add("程序: " + Application.ExecutablePath);
        return String.Join(Environment.NewLine, lines);
    }

    private static string RegistryText(string path, string name)
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path))
                return key == null ? "" : Convert.ToString(key.GetValue(name, ""));
        }
        catch (Exception) { return ""; }
    }

    private void RestorePageDefaults(string section)
    {
        if (section=="appearance")
        {
            ui.Theme="light"; ui.Accent="aurora"; ui.Motion="full"; ui.Zoom=100; ui.Window=""; ui.CloseToTray=true; ui.TrayOnStartup=true;
            ui.Save();
            ApplyZoom(web);
            ApplyWindowSize();
            var preferences=Msg("uiSaved");
            preferences["ui"]=ui.ToDictionary();
            Post(preferences);
            Notify("已恢复默认设置。",false);
        }
    }

    private ToggleSwitch Toggle(string key)
    {
        switch (key)
        {
            case "automatic": return automatic;
            case "bind": return bindThread;
            case "boost": return boostPriority;
            case "heroes": return heroes;
            case "shared": return shared;
            case "shaders": return shaders;
            case "guard": return guard;
            default: return null;
        }
    }

    private void Open(string id)
    {
        switch (id)
        {
            case "gameMode": Process.Start("ms-settings:gaming-gamemode"); break;
            case "display": Process.Start("ms-settings:display-advanced"); break;
            case "graphics": Process.Start("ms-settings:display-advancedgraphics"); break;
            case "config":
                Directory.CreateDirectory(DataDir);
                Process.Start("explorer.exe", "\"" + DataDir + "\"");
                break;
            case "program": Process.Start("explorer.exe", "/select,\"" + Application.ExecutablePath + "\""); break;
            case "license":
                string folder = Path.GetDirectoryName(Application.ExecutablePath);
                string file = new[] { "LICENSE.txt", "LICENSE", @"..\LICENSE" }.Select(f => Path.GetFullPath(Path.Combine(folder, f))).FirstOrDefault(File.Exists);
                if (file != null) Process.Start("notepad.exe", "\"" + file + "\"");
                else Process.Start("https://www.gnu.org/licenses/gpl-3.0.html");
                break;
        }
    }

    // ---------- resources page ----------

    private void PostInspect()
    {
        if (!GameResources.IsGameDirectory(directory.Text))
        {
            Post(Msg("inspectUnavailable"));
            Notify("请先定位游戏目录。", true);
            return;
        }
        string report = InspectResources();
        string[] lines = report.Split('\n');
        var msg = Msg("inspect");
        string summary = lines.Length > 2 ? lines[2] : report;
        Match counts = Regex.Match(summary, @"(\d+)/(\d+)");
        msg["summary"] = summary;
        msg["locale"] = MatchResources.ResourceLocale(directory.Text) ?? "";
        msg["ok"] = counts.Success ? int.Parse(counts.Groups[1].Value) : 0;
        msg["total"] = counts.Success ? int.Parse(counts.Groups[2].Value) : 0;
        var files = new List<Dictionary<string, object>>();
        for (int i = 4; i < lines.Length; i++)
        {
            int cut = lines[i].IndexOf("    ", StringComparison.Ordinal);
            if (cut <= 0) continue;
            string info = lines[i].Substring(cut).Trim();
            files.Add(new Dictionary<string, object> { { "name", lines[i].Substring(0, cut) }, { "info", info }, { "ok", info.EndsWith("MiB", StringComparison.Ordinal) } });
        }
        msg["files"] = files;
        Post(msg);
    }

    // ---------- system page ----------

    private bool? systemWindowed;
    private int systemRequest;
    private string systemDirectory;
    private string[] systemValues;

    private static string ReadOption(LocalOption option)
    {
        try { return option.Read(); }
        catch (Exception) { return null; }
    }

    private bool AcceptSystemAction(Dictionary<string,object> message,bool all=false)
    {
        string id=Str(message,"id");
        if(!all && id!="windowed" && id!="gpu" && id!="fso" && id!="dvr")return true;
        bool fresh=page==3 && systemValues!=null && Int(message,"request")==systemRequest && systemDirectory==directory.Text;
        if(fresh && !all)
        {
            int index=id=="dvr"?2:id=="fso"?0:1;
            var option=index==2?history:index==0?compat:gpu;
            fresh=ReadOption(option)==systemValues[index] && (id!="windowed" || systemWindowed==SystemTweaks.WindowedPreference());
        }
        if(fresh && !InstalledApps.Running(GameResources.ProcessName))return true;
        Notify(fresh?"请退出对局后再应用或还原。":"设置或游戏目录已变化，请核对后再操作。",true);
        PostSystem();
        return false;
    }

    private void PostSystem()
    {
        var m = Msg("system");
        var rows=SystemRows();
        systemDirectory=directory.Text;
        systemValues=new[]{ReadOption(compat),ReadOption(gpu),ReadOption(history)};
        m["request"]=++systemRequest;
        m["path"]=GameResources.IsGameDirectory(systemDirectory)?systemDirectory:"";
        m["playing"]=InstalledApps.Running(GameResources.ProcessName);
        m["rows"]=rows;
        m["video"]=MatchMachine.VideoSettings(systemDirectory);
        m["display"]=MatchLogs.DisplayOptions();
        m["gameMode"]=SystemTweaks.GameModePreference();
        m["globalWindowed"]=systemWindowed=SystemTweaks.WindowedPreference();
        m["storage"] = StorageRows(directory.Text);
        Post(m);
    }

    internal static List<Dictionary<string, object>> StorageRows(string selected)
    {
        string game = ClientDiagnostics.Find(selected, false);
        string cross = ClientDiagnostics.ComponentFolder(game, "Cross");
        var state = CrossRecording.Read(cross);
        bool paused = state == CrossRecording.State.Paused;
        var recording = AppRow(paused ? "restoreRecording" : "pauseRecording", "i-record",
            "只停录制，保留海斗助手", cross,
            paused ? "已停用 iCreate，海斗文件保留。退出大厅后可还原。" :
            state == CrossRecording.State.Conflict ? "更新已补回录制组件，旧备份保留，不覆盖。" :
            state == CrossRecording.State.Present ? "可单独停用 iCreate，保留海斗。退出大厅后操作。" :
            "未识别录制组件，未做更改。", paused ? "还原录制" : "停用录制");
        recording["enabled"] = paused || state == CrossRecording.State.Present;
        return new List<Dictionary<string, object>>
        {
            AppRow("storageCross", "i-gamepad", "WeGame Cross", cross,
                "包含海斗、录制和共享组件。清空目录会影响海斗。", "查看占用"),
            recording,
            AppRow("storageTft", "i-cube", "云顶之弈 TFT", ClientDiagnostics.ComponentFolder(game, "TFT"),
                "不推荐手动移除。客户端更新可能重新下载。", "查看占用")
        };
    }

    internal List<Dictionary<string, object>> SystemRows()
    {
        string exe = GameResources.IsGameDirectory(directory.Text) ? Path.Combine(directory.Text, GameResources.Executable) : "";
        compat = new LocalOption(LocalOption.Layers, exe, "Compatibility");
        gpu = new LocalOption(LocalOption.Graphics, exe, "Graphics");
        history = new LocalOption(LocalOption.Dvr, "HistoricalCaptureEnabled", "History");
        bool lol = exe.Length > 0;
        bool? global=SystemTweaks.WindowedPreference();
        return new List<Dictionary<string, object>>
        {
            SystemRow("fso", "i-window", "禁用全屏优化", compat, lol, () => SystemTweaks.Has(compat.Read()),
                v => v ? "已为所选 LOL 保存兼容性标记，退出工具后保留" : "未加标记 · 开启后下次启动游戏生效", null),
            SystemRow("windowed", "i-monitor", "窗口化游戏优化", gpu, lol, () => SystemTweaks.WindowedOn(gpu.Read(),global),
                v => SystemTweaks.Pick(LocalOption.Get(gpu.Read(), "SwapEffectUpgradeEnable"),
                    v ? "跟随系统设置 · 开启" : global==false ? "跟随系统设置 · 关闭" : "跟随系统设置",
                    "1","已保存所选 LOL 的窗口化优化偏好，重启游戏后读取","0","已为 LOL 单独关闭"),
                "只还原当前这一项"),
            SystemRow("gpu", "i-gpu", "高性能 GPU", gpu, lol, () => LocalOption.Get(gpu.Read(), "GpuPreference") == "2",
                v => v ? "已保存所选 LOL 的高性能 GPU 偏好，重启游戏后读取" : SystemTweaks.Pick(LocalOption.Get(gpu.Read(), "GpuPreference"), "未指定，由 Windows 决定", "1", "当前为省电显卡", "0", "由 Windows 决定"),
                "只还原当前这一项"),
            SystemRow("dvr", "i-record", "Windows 后台录制", history, true, () => history.Read() == "1",
                v => v ? "历史捕获偏好已保存 · 当前用户全局设置" : history.Read()=="0" ? "历史捕获关闭 · 当前用户全局设置" : "未指定历史捕获偏好，请在 Windows 核对", null)
        };
    }

    private static Dictionary<string, object> SystemRow(string id, string icon, string title, LocalOption option, bool usable,
        Func<bool> read, Func<bool, string> detail, string undoTip)
    {
        var row = new Dictionary<string, object> { { "id", id }, { "kind", "switch" }, { "icon", icon }, { "title", title }, { "undoTip", undoTip } };
        if (!usable)
        {
            row["on"] = false; row["enabled"] = false; row["saved"] = false;
            row["detail"] = "请先在「资源预读」选择游戏目录";
            return row;
        }
        try
        {
            bool on = read();
            row["on"] = on; row["enabled"] = true; row["saved"] = id=="windowed" ? option.SavedField("SwapEffectUpgradeEnable") :
                id=="gpu" ? option.SavedField("GpuPreference") : option.Saved;
            row["detail"] = detail(on);
        }
        catch (Exception)
        {
            row["on"] = false; row["enabled"] = false; row["saved"] = false;
            row["detail"] = "无法读取当前设置";
        }
        return row;
    }

    private void Tweak(Action action)
    {
        try { action(); Notify("设置已应用。",false); }
        catch (Exception ex) { Notify(ex.GetBaseException().Message, true); }
        PostSystem();
    }

    private void Undo(string id)
    {
        SystemRows();
        if (id == "osd") { Act("osdUndo"); return; }
        if (id == "fso") Tweak(() => compat.Restore());
        else if (id == "windowed" || id == "gpu") Tweak(() => gpu.RestoreField(id=="windowed"?"SwapEffectUpgradeEnable":"GpuPreference"));
        else if (id == "dvr") Tweak(() => history.Restore());
    }

    private void RestoreAll()
    {
        SystemRows();
        int done = 0;
        var failed = new List<string>();
        foreach (var option in new[] { compat, gpu, history })
        {
            if (!option.Saved) continue;
            try { option.Restore(); done++; }
            catch (Exception ex) { failed.Add(ex.Message); }
        }
        PostSystem();
        if (failed.Count > 0) Notify("已还原 " + done + " 项，" + failed.Count + " 项未还原：" + failed[0], true);
        else Notify(done == 0 ? "没有需要还原的修改。" : "已还原 " + done + " 项。", false);
    }

    private void Act(string id)
    {
        string mouseTool;
        if (MouseTools.TryGetValue(id,out mouseTool))
        {
            InstalledApps.Open(MouseVendors.Tool(mouseTool));
            return;
        }
        if (id=="powerHigh" || id=="powerBalanced" || id=="powerUndo")
        {
            try { ChangePlan(id); Notify("设置已应用。",false); }
            finally { PostAdvanced(); }
            return;
        }
        if(id=="fso" || id=="windowed" || id=="gpu" || id=="dvr")SystemRows();
        switch (id)
        {
            case "fso": Tweak(() => compat.Change(v => { string next = SystemTweaks.Flip(v); return next.Length == 0 ? null : next; })); break;
            case "windowed": Tweak(() => gpu.Change(v => LocalOption.Set(v, "SwapEffectUpgradeEnable", SystemTweaks.WindowedOn(v,systemWindowed) ? "0" : "1"))); break;
            case "gpu": Tweak(() => gpu.Change(v => LocalOption.Set(v, "GpuPreference", LocalOption.Get(v, "GpuPreference") == "2" ? "0" : "2"))); break;
            case "dvr": Tweak(() => history.Change(v => v == "1" ? "0" : "1")); break;
            case "polling":
                using (var sample = new MousePollingWindow(ui.Language)) sample.ShowDialog(this);
                break;
            case "synapse": InstalledApps.OpenSynapse(); break;
            case "powerPage": Process.Start("control.exe", "/name Microsoft.PowerOptions"); break;
            case "oemPower": OemPower.Open(); break;
            case "cpuSpeed": MeasureCpu(); break;
            case "powerModePage": Process.Start("ms-settings:powersleep"); break;
            case "nvBattery":
            case "nvLatency": InstalledApps.OpenNvidiaSettings(); break;
            case "filterOn": case "filterOff": SetFilterGuard(id == "filterOn"); break;
            case "pauseRecording": case "restoreRecording":
                ChangeCrossRecording(id == "restoreRecording");
                break;
            case "storageTft": case "storageCross":
                InspectComponent(id == "storageTft" ? "TFT" : "Cross");
                break;
            case "osd": case "osdUndo":
                try { ApplyOsd(id=="osdUndo"); Notify("设置已应用。",false); }
                catch (Exception ex) { Notify(ex.GetBaseException().Message, true); }
                RefreshTools();
                break;
            case "nvOpen": Hotkey("OpenIGO", 90); break;
            case "nvStats": Hotkey("PMOCOverlay", 82); break;
            case "nvFilters": Hotkey("OpenFreestyle", 114); break;
            case "nvApp": InstalledApps.OpenNvidiaSettings(); break;
            case "rtss": InstalledApps.Open(InstalledApps.Rtss()); break;
            case "afterburner": InstalledApps.Open(InstalledApps.Afterburner()); break;
            case "scan": RefreshTools(); if (page == 4) RefreshCoach(); break;
            case "cross":
                string crossDir = ClientDiagnostics.ComponentFolder(ClientDiagnostics.Find(directory.Text, false), "Cross");
                if (crossDir == null) throw new DirectoryNotFoundException("未找到 Cross 目录");
                Process.Start("explorer.exe", "\"" + crossDir + "\"");
                break;
            case "capture": Process.Start("ms-settings:gaming-gamedvr"); break;
        }
    }

    private void ChangeCrossRecording(bool restore)
    {
        string cross = ClientDiagnostics.ComponentFolder(ClientDiagnostics.Find(directory.Text, false), "Cross");
        string prompt = ui.Language == "en" ? (restore ? "Restore recording and highlights?" : "Pause recording and highlights? Only the iCreate folder will be renamed. Haidou files stay in place. Updates may restore recording.") :
            ui.Language == "ja" ? (restore ? "録画とハイライトを復元しますか？" : "録画とハイライトを停止しますか？iCreate のみ名前を変更し、海斗は残します。更新で元に戻る場合があります。") :
            ui.Language == "zh-Hant" ? (restore ? "還原錄製與精彩時刻？" : "停用錄製與精彩時刻？只重新命名 iCreate，保留海斗。遊戲更新可能補回。") :
            (restore ? "还原录制与精彩时刻？" : "停用录制与精彩时刻？仅重命名 iCreate 文件夹，保留海斗。游戏更新可能补回。");
        try
        {
            if (cross == null) throw new DirectoryNotFoundException("未找到 Cross 目录");
            if (MessageBox.Show(this, prompt + "\r\n\r\n" + cross, "WeGame · iCreate",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            CrossRecording.Change(cross, restore);
            Notify(restore ? "已还原录制组件。" : "已停用录制组件，保留海斗。", false);
        }
        catch (Exception ex) { Notify(ex.GetBaseException().Message, true); }
        finally { PostSystem(); }
    }

    private async void InspectComponent(string name)
    {
        string path = ClientDiagnostics.ComponentFolder(ClientDiagnostics.Find(directory.Text, false), name);
        if (path == null) { Notify("未找到国服 " + name + " 目录。", true); return; }
        Notify("正在读取 " + name + " 的文件大小…", false);
        try
        {
            long bytes = await Task.Run(() => ClientDiagnostics.ComponentBytes(path));
            if (IsDisposed) return;
            string info = path + "\r\n\r\n文件总大小 " + (bytes / 1073741824.0).ToString("F2") +
                " GiB。\r\n" + (name=="Cross"
                    ? "海斗和录制共用 Cross。保留海斗时请勿清空目录，可在系统优化中单独停用录制。"
                    : "不推荐手动移除。目录可能包含 ACE 组件，游戏更新也可能补回。") +
                "\r\n\r\n要在资源管理器中查看吗？";
            if (MessageBox.Show(this, info, name + " · 磁盘占用", MessageBoxButtons.YesNo,
                MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                Process.Start("explorer.exe", "\"" + path + "\"");
        }
        catch (Exception ex) { if (!IsDisposed) Notify(ex.GetBaseException().Message, true); }
    }

    private void Hotkey(string command, ushort key)
    {
        InstalledApps.NvidiaKey(this, command, key);
        Notify("已发送快捷键，请在 NVIDIA 覆盖层核对效果。", false);
    }

    // ---------- tools page (process and file probes run off the UI thread) ----------

    private bool coachLoading;
    private async void RefreshCoach()
    {
        if (coachLoading) return;
        coachLoading = true;
        string game = directory.Text;
        try
        {
            var data = Msg("coach");
            data["status"] = await Task.Run(() =>
            {
                var cn = ClientDiagnostics.Find(game, false);
                return CoachDiagnostics.Read(ClientDiagnostics.ComponentFolder(cn, "Cross"), CoachDiagnostics.LogDirectory);
            });
            if (page == 4 && webReady && !IsDisposed) Post(data);
        }
        catch (Exception ex) { WebLog.Add("coach: " + ex.GetType().Name); }
        finally { coachLoading = false; }
    }

    private async void RefreshTools()
    {
        if (toolsLoading) return;
        toolsLoading = true;
        string game = directory.Text;
        try
        {
            var data = await Task.Run(() => ToolsData(game));
            Post(data);
        }
        catch (Exception ex) { WebLog.Add("tools: " + ex.Message); }
        finally { toolsLoading = false; }
    }

    internal static Dictionary<string, object> ToolsData(string game)
    {
        bool rtss = InstalledApps.Running("RTSS"), overlay = InstalledApps.Running("NVIDIA Overlay");
        var osd = new Dictionary<string, object> { { "id", "osd" }, { "kind", "switch" }, { "icon", "i-monitor" }, { "title", "RTSS 监控显示" } };
        try
        {
            if (!rtss) throw new InvalidOperationException();
            bool on = SystemTweaks.Osd(null);
            osd["on"] = on; osd["enabled"] = true;
            osd["detail"] = (on ? "显示中" : "已隐藏") + " · 全局生效，影响所有被 RTSS 挂钩的程序";
        }
        catch (Exception)
        {
            osd["on"] = false; osd["enabled"] = false;
            osd["detail"] = rtss ? "RTSS 正在运行，但无法读取显隐接口" : "RTSS 未运行";
        }
        var overlayRows = new List<Dictionary<string, object>>
        {
            osd,
            KeyRow("nvOpen", "Alt + Z", "i-layers", "NVIDIA 覆盖面板", overlay, "OpenIGO", 90, "打开或收起面板；停用整个覆盖层请用 NVIDIA App"),
            KeyRow("nvStats", "Alt + R", "i-chart", "NVIDIA 性能统计", overlay, "PMOCOverlay", 82, "切换统计浮窗，再按一次恢复；不影响滤镜"),
            KeyRow("nvFilters", "Alt + F3", "i-filter", "NVIDIA 游戏滤镜", overlay, "OpenFreestyle", 114, "在受支持的游戏内打开滤镜面板，Esc 返回")
        };
        string nv = InstalledApps.NvidiaSettings(), rt = InstalledApps.Rtss();
        string cross = ClientDiagnostics.ComponentFolder(ClientDiagnostics.Find(game, false), "Cross");
        var apps = new List<Dictionary<string, object>>
        {
            AppRow("nvApp", "i-gpu", "NVIDIA 驱动设置", nv, "覆盖层总开关与驱动低延迟模式"),
            AppRow("afterburner","i-monitor","MSI Afterburner",InstalledApps.Afterburner(),
                InstalledApps.Running("MSIAfterburner")?"运行中 · 查看监控设置":"已安装 · 可打开监控设置"),
            AppRow("rtss", "i-monitor", "RTSS 程序设置", rt, (rtss ? "运行中" : "未运行") + " · 可按应用设置 OSD"),
            AppRow("cross", "i-gamepad", "国服 Cross 目录", cross, "定位文件夹，不删除文件 · " + (cross ?? "")),
            new Dictionary<string, object> { { "id", "capture" }, { "kind", "open" }, { "icon", "i-record" }, { "title", "Windows 游戏捕获设置" },
                { "detail", "系统设置 → 游戏 → 捕获，核对总开关" }, { "enabled", true } }
        };
        var m = Msg("tools");
        osd["saved"] = (bool)osd["enabled"] && File.Exists(Path.Combine(DataDir,"rtss-restore.txt"));
        var detected=ClientDiagnostics.ScanOverlays();
        m["detected"]=detected.Select(item => item.name).ToArray();
        m["otherOverlays"]=detected.Where(item=>item.name!="NVIDIA Overlay" && item.name!="MSI Afterburner" && item.name!="RTSS").ToArray();
        m["overlay"] = overlayRows;
        m["apps"] = apps;
        return m;
    }

    private static Dictionary<string, object> KeyRow(string id, string label, string icon, string title, bool overlay, string command, int key, string help)
    {
        bool match = overlay && InstalledApps.Shortcut(command, key);
        return new Dictionary<string, object>
        {
            { "id", id }, { "kind", "key" }, { "label", label }, { "icon", icon }, { "title", title }, { "enabled", match },
            { "detail", !overlay ? "NVIDIA Overlay 未运行" : match ? help : "本机快捷键与默认值不同，请在 NVIDIA App 中核对" }
        };
    }

    private static Dictionary<string, object> AppRow(string id, string icon, string title, string path, string help, string label = "打开")
    {
        return new Dictionary<string, object>
        {
            { "id", id }, { "kind", "open" }, { "icon", icon }, { "title", title }, { "enabled", path != null },
            { "detail", path == null ? "未找到安装位置" : help }, { "label", label }
        };
    }

    // ---------- updates ----------

    private void PostUpdate(string state, Dictionary<string, object> extra)
    {
        var m = Msg("update");
        m["state"] = state;
        m["current"] = Version;
        m["lastCheck"] = ui.LastCheck;
        if (release != null)
        {
            m["version"] = release.Version.ToString(3);
            m["notes"] = release.Notes;
            m["size"] = release.Size;
        }
        if (extra != null) foreach (var kv in extra) m[kv.Key] = kv.Value;
        lastUpdate = m;
        Post(m);
        ShowUpdateBadge();
    }

    // A rebuilt page picks up where the last one was, for example a finished download.
    private Dictionary<string, object> lastUpdate;
    private bool openUpdate;

    // The page checks when it opens, but the program may sit in the tray for days without one.
    private DateTime nextUpdateTry = DateTime.Now.AddSeconds(30);
    private void WatchUpdate()
    {
        if (DateTime.Now < nextUpdateTry) return;
        nextUpdateTry = DateTime.Now.AddMinutes(30);
        if (!ui.AutoUpdate || Updater.Feed == null || updateBusy || release != null || running != null || !ui.DueForCheck()) return;
        // Not during a match.
        try { if (MatchResources.FindCurrentProcess(directory.Text) != 0) return; }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
        CheckUpdate(false);
    }

    // A dot on the tray icon and the taskbar button for as long as an update is waiting, and one Windows message per version.
    private void ShowUpdateBadge()
    {
        string version = release == null ? "" : release.Version.ToString(3);
        tray.ShowUpdate(version.Length == 0 ? null : Updater.BadgeText(ui.Language, version));
        if (version.Length == 0 || ui.ToldVersion == version || (Visible && WindowState != FormWindowState.Minimized)) return;
        ui.ToldVersion = version;
        try { ui.Save(); } catch (Exception) { }
        tray.Tell(Updater.BadgeText(ui.Language, version), Updater.BadgeHint(ui.Language), delegate { TrayCommand("update"); });
    }

    private async void CheckUpdate(bool manual)
    {
        if (updateBusy || staged != null) return;
        if (Updater.Feed == null) { PostUpdate("unconfigured", null); return; }
        updateBusy = true;
        PostUpdate("checking", null);
        try
        {
            release = await Task.Run(() => Updater.Check());
            ui.LastCheck = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            ui.FoundVersion = Updater.IsNewer(release) ? release.Version.ToString(3) : "";
            try { ui.Save(); } catch (Exception) { }
            if (ui.FoundVersion.Length != 0)
            {
                PostUpdate("available", null);
                Notify("发现新版本 " + release.Version.ToString(3) + "，点右上角的「新版本」查看。", false);
            }
            else
            {
                release = null;
                PostUpdate("latest", null);
                if (manual) Notify("已是最新版本。", false);
            }
        }
        catch (Exception ex)
        {
            PostUpdate("error", new Dictionary<string, object> { { "error", ex.GetBaseException().Message } });
            if (manual) Notify("检查更新失败：" + ex.GetBaseException().Message, true);
        }
        finally { updateBusy = false; }
    }

    private async void DownloadUpdate()
    {
        if (updateBusy || release == null) return;
        updateBusy = true;
        var r = release;
        int last = -1;
        Action<int> report = pct =>
        {
            if (pct == last) return;
            last = pct;
            BeginInvoke(new Action(() => PostUpdate("downloading", new Dictionary<string, object> { { "pct", pct } })));
        };
        PostUpdate("downloading", new Dictionary<string, object> { { "pct", 0 } });
        try
        {
            staged = await Task.Run(() => Updater.Download(r, DataDir, report));
            PostUpdate("ready", null);
        }
        catch (Exception ex)
        {
            staged = null;
            PostUpdate("error", new Dictionary<string, object> { { "error", ex.GetBaseException().Message } });
            Notify("下载更新失败：" + ex.GetBaseException().Message, true);
        }
        finally { updateBusy = false; }
    }

    private void ApplyUpdate()
    {
        if (staged == null || !Directory.Exists(staged)) return;
        if (running != null) { Notify("正在预读，结束后再重启更新。", true); return; }
        if (RunningMatch() != "") { Notify("对局进行中，打完再重启更新。", true); return; }
        Updater.ApplyAndRestart(staged);
        Close();
    }

    private bool measuring;
    private async void MeasureCpu()
    {
        if (measuring) return;
        var m = Msg("cpuSpeed");
        int core = SelectedCoreIndex();
        m["core"] = core;
        measuring = true;
        try
        {
            if (RunningMatch() != "") Notify("对局进行中，打完再测。", true);
            else await Task.Run(() => { int states; m["ghz"] = CpuSpeed.Measure(core); m["rated"] = CpuSpeed.Rated(core, out states); m["states"] = states; });
        }
        catch (Exception ex) { WebLog.Add("speed: " + ex.Message); }
        finally { measuring = false; }
        Post(m);
    }

    // ---------- review page ----------

    // While a match runs, its log names the map and the side within a few seconds of the loading screen.
    private string sceneMatch = "";
    private int sceneReads;
    private void WatchSide()
    {
        if (!webReady || page != 0 || !Visible) return;
        string game = RunningMatch();
        if (game != sceneMatch) { sceneMatch = game; sceneReads = game == "" ? 1 : 12; }
        if (sceneReads > 0 && !reviewLoading) { sceneReads--; RefreshReview(); }
    }

    // Process key of the running game, or "".
    private string RunningMatch()
    {
        try
        {
            int pid = MatchResources.FindCurrentProcess(directory.Text);
            if (pid != 0) return MatchResources.ProcessKey(pid, directory.Text);
        }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
        return "";
    }

    private async void RefreshReview()
    {
        if (!webReady || reviewLoading) return;
        reviewLoading = true;
        string game = directory.Text, match = RunningMatch();
        DateTime started = match != "" ? MatchStart(match) : DateTime.MaxValue;
        try { Post(await Task.Run(() => ReviewSince(game, started))); }
        catch (Exception ex) { WebLog.Add("review: " + ex.Message); }
        finally { reviewLoading = false; }
    }

    // ProcessKey is "pid:start time in UTC ticks".
    private static DateTime MatchStart(string key)
    {
        long ticks;
        return Int64.TryParse(key.Substring(key.IndexOf(':') + 1), out ticks) ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime() : DateTime.MaxValue;
    }

    internal static Dictionary<string, object> ReviewData(string game) { return ReviewSince(game, DateTime.MaxValue); }

    internal static Dictionary<string, object> ReviewSince(string game, DateTime liveSince)
    {
        var m = Msg("review");
        m["display"] = MatchLogs.Display();
        List<MatchLogs.Match> matches;
        try { matches = MatchLogs.Recent(game, 12); }
        catch (Exception) { matches = new List<MatchLogs.Match>(); }
        // The folder of the running match is created right after its process starts.
        m["live"] = matches.Count != 0 && liveSince != DateTime.MaxValue && matches[0].Start >= liveSince.AddSeconds(-2);
        // A report needs the end of the match.
        var reports = matches.Select((x, i) => i == 0 && (bool)m["live"] ? null : MatchReports.Of(DataDir, x)).ToList();
        m["matches"] = matches.Select((x, i) =>
        {
            var row = new Dictionary<string, object> { { "id", x.Id }, { "when", x.Start.ToString("yyyy-MM-dd HH:mm") }, { "avg", x.Average }, { "max", x.Max }, { "focus", x.FocusLost }, { "side", x.Side }, { "map", x.Map } };
            if (x.Own != null && x.Own.Champion.Length != 0)
            {
                var c = ChampionArt.Find(x.Own.Champion);
                row["hero"] = new Dictionary<string, object> { { "names", new[] { c.Chinese, c.English, c.Japanese } }, { "art", ChampionArt.Portrait(game, x.Own.Champion, -1) } };
            }
            if (reports[i] != null) Describe(row, reports[i], MatchReports.Usual(reports, reports[i]));
            return row;
        }).ToList();
        // Everyone in the running match, otherwise only the champion of the last match the user played.
        bool running = (bool)m["live"];
        var shown = running ? matches[0] : matches.FirstOrDefault(x => x.Own != null);
        if (shown != null)
            m["heroes"] = shown.Roster.Where(s => s.Champion.Length != 0 && (running || s.Own)).Select(s =>
            {
                var c = ChampionArt.Find(s.Champion);
                return new Dictionary<string, object>
                {
                    { "id", s.Champion }, { "names", new[] { c.Chinese, c.English, c.Japanese } }, { "side", s.Side }, { "role", s.Role }, { "own", s.Own },
                    { "art", ChampionArt.Portrait(game, s.Champion, s.Own ? s.Skin : -1) }
                };
            }).ToList();
        return m;
    }
}

// Look-and-feel preferences of the page, kept apart from the preload settings in affinity.ini.
internal sealed class UiSettings
{
    private static readonly string[] Accents = { "aurora", "sea", "violet", "emerald", "ember", "rose", "ice" };
    private string path;
    internal string Accent = "aurora", Motion = "full", Theme = "light", LastCheck = "", SeenVersion = "";
    // Empty for the default size, "max", or "1600x900" in screen pixels.
    internal string Window = "";
    // The newer version seen last, and the one Windows has already announced.
    internal string FoundVersion = "", ToldVersion = "";
    internal string Language = "zh";
    internal int FpsCn = 240, FpsRiot = 240, Zoom = 100;
    internal bool CloseToTray = true, TrayOnStartup = true, AutoUpdate = true;
    internal bool FilterGuard;
    // Record the frames of every match for the report on the review page.
    internal bool RecordFrames = true;
    internal bool TourSeen;
    internal string CoreMode = "manual";
    internal int ManualCore = -1, SmartCore = -1;
    internal long ProbeBoot;

    internal bool IsDark
    {
        get
        {
            if (Theme == "dark") return true;
            if (Theme != "system") return false;
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0;
            }
            catch (Exception) { return false; }
        }
    }

    // Automatic checks run every three hours, and an update already found is looked up again after a restart.
    internal bool DueForCheck()
    {
        DateTime last;
        Version found;
        if (Version.TryParse(FoundVersion, out found) && new Version(found.Major, found.Minor, Math.Max(0, found.Build), 0) > Updater.Current) return true;
        return !DateTime.TryParse(LastCheck, out last) || (DateTime.Now - last).TotalHours >= 3;
    }

    internal static UiSettings Load(string file)
    {
        var s = new UiSettings { path = file };
        try
        {
            if (!File.Exists(file)) return s;
            foreach (string line in File.ReadAllLines(file))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) s.Set(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return s;
    }

    internal void Set(string key, object value)
    {
        string text = Convert.ToString(value);
        bool flag = value is bool ? (bool)value : String.Equals(text, "true", StringComparison.OrdinalIgnoreCase);
        switch (key)
        {
            case "accent": if (Accents.Contains(text)) Accent = text; break;
            case "motion": Motion = text == "reduced" ? "reduced" : "full"; break;
            case "language": Language = text=="en" || text=="ja" || text=="zh-Hant" ? text : "zh"; break;
            case "fpsCn":
            case "fpsRiot":
                int fps;
                if (Int32.TryParse(text,out fps) && fps>=20 && fps<=1000)
                {
                    if (key=="fpsCn") FpsCn=fps; else FpsRiot=fps;
                }
                break;
            case "theme": Theme = text == "dark" || text == "system" ? text : "light"; break;
            case "zoom":
                int zoom;
                if (Int32.TryParse(text, out zoom) && (zoom == 90 || zoom == 100 || zoom == 110 || zoom == 125)) Zoom = zoom;
                break;
            case "window": if (text == "" || text == "max" || System.Text.RegularExpressions.Regex.IsMatch(text, "^[1-9][0-9]{2,3}x[1-9][0-9]{2,3}$")) Window = text; break;
            case "autoUpdate": AutoUpdate = flag; break;
            case "lastCheck": LastCheck = text; break;
            case "foundVersion": FoundVersion = text; break;
            case "toldVersion": ToldVersion = text; break;
            case "seenVersion":
                System.Version seen;
                if (System.Version.TryParse(text, out seen)) SeenVersion = text;
                break;
            case "closeToTray": CloseToTray = flag; break;
            case "trayOnStartup": TrayOnStartup = flag; break;
            case "filterGuard": FilterGuard = flag; break;
            case "recordFrames": RecordFrames = flag; break;
            case "tourSeen": TourSeen = flag; break;
            case "coreMode": CoreMode = text == "smart" || text == "hardware" ? text : "manual"; break;
            case "manualCore":
            case "smartCore":
                int core;
                if (!Int32.TryParse(text, out core) || core < 0 || core >= 64) core = -1;
                if (key == "manualCore") ManualCore = core; else SmartCore = core;
                break;
            case "probeBoot": Int64.TryParse(text, out ProbeBoot); break;
        }
    }

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllLines(path, new[]
        {
            "coreMode=" + CoreMode, "manualCore=" + ManualCore, "smartCore=" + SmartCore, "probeBoot=" + ProbeBoot,
            "language=" + Language, "fpsCn=" + FpsCn, "fpsRiot=" + FpsRiot, "theme=" + Theme, "zoom=" + Zoom, "window=" + Window, "accent=" + Accent, "motion=" + Motion, "closeToTray=" + CloseToTray, "trayOnStartup=" + TrayOnStartup,
            "autoUpdate=" + AutoUpdate, "lastCheck=" + LastCheck, "filterGuard=" + FilterGuard, "seenVersion=" + SeenVersion, "foundVersion=" + FoundVersion, "toldVersion=" + ToldVersion, "recordFrames=" + RecordFrames, "tourSeen=" + TourSeen
        });
    }

    internal Dictionary<string, object> ToDictionary()
    {
        return new Dictionary<string, object>
        {
            { "language", Language }, { "theme", Theme }, { "zoom", Zoom }, { "window", Window }, { "accent", Accent }, { "motion", Motion }, { "closeToTray", CloseToTray }, { "trayOnStartup", TrayOnStartup },
            { "autoUpdate", AutoUpdate }, { "seenVersion", SeenVersion }, { "recordFrames", RecordFrames }, { "tourSeen", TourSeen }
        };
    }
}


