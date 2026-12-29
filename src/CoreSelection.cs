using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class PreloadWindow
{
    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private CancellationTokenSource probeCancel;
    private Dictionary<string, object> lastProbe;
    private readonly Stopwatch probeUptime = Stopwatch.StartNew();
    private long previousIdle, previousTotal;
    private int quietIntervals;
    private bool probeCached, probeAttempted;

    internal static long BootSeconds()
    {
        return DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond - (long)(GetTickCount64() / 1000);
    }

    internal static bool SameBoot(long saved, long boot)
    {
        return saved > 0 && saved >= boot - 10 && saved <= boot + 10;
    }

    private void SetCoreMode(string mode, int core)
    {
        if (mode != "manual" && mode != "hardware" && mode != "smart") return;
        if (core >= 0 && !cpuTopology.ContainsCore(core)) return;
        CancelProbe();
        probeCore = -1;
        lastProbe = null;
        var clear = Msg("probe");
        clear["state"] = "clear";
        Post(clear);
        int selected = SelectedCoreIndex();
        if (ui.CoreMode == "manual") ui.ManualCore = selected;
        if (mode == "manual")
        {
            if (core < 0) core = cpuTopology.ContainsCore(ui.ManualCore) ? ui.ManualCore : selected;
            ui.ManualCore = core;
        }
        if (mode == "hardware") core = cpuTopology.RecommendedCore;
        ui.CoreMode = mode;
        if (core >= 0 && core != selected) SelectCore(core);
        previousTotal = 0;
        quietIntervals = 0;
        probeCached = false;
        probeAttempted = false;
        if (mode == "smart") ReuseSmartCore();
        try { ui.Save(); }
        catch (Exception ex) { Notify("无法保存界面设置：" + ex.Message, true); }
        Push();
    }

    private bool ProbeBlocked()
    {
        return running != null || updateBusy || followed != "" || GameThreadAffinity.HasPendingRestores()
            || InstalledApps.Running(GameResources.ProcessName);
    }

    private bool ReuseSmartCore()
    {
        if (!SameBoot(ui.ProbeBoot, BootSeconds()) || !cpuTopology.ContainsCore(ui.SmartCore)) return false;
        if (SelectedCoreIndex() != ui.SmartCore)
        {
            if (ProbeBlocked()) return true; // retry after the match
            SelectCore(ui.SmartCore);
        }
        probeCached = true;
        Push();
        return true;
    }

    // Reuse the existing 2.5 s timer. No idle polling once the boot has a result.
    private void CheckAutoProbe()
    {
        if (ui.CoreMode != "smart" || probeAttempted || probeCached || probeRunning || IsDisposed) return;
        if (ReuseSmartCore()) return;
        if (probeUptime.ElapsedMilliseconds < 10000 || GetTickCount64() < 45000) return;
        long idle, kernel, user;
        if (ProbeBlocked() || !GetSystemTimes(out idle, out kernel, out user))
        {
            quietIntervals = 0;
            previousTotal = 0;
            return;
        }
        long total = kernel + user, delta = total - previousTotal;
        quietIntervals = previousTotal > 0 && delta > 0 && (idle - previousIdle) >= .80 * delta ? quietIntervals + 1 : 0;
        previousTotal = total;
        previousIdle = idle;
        if (quietIntervals >= 2) RunProbe(true);
    }

    private void CancelProbe()
    {
        if (probeCancel != null) probeCancel.Cancel();
    }

    private async void RunProbe(bool auto)
    {
        if (probeRunning) return;
        if (ProbeBlocked())
        {
            if (!auto) Notify("请在对局外、预读和恢复完成后运行测试。", true);
            return;
        }
        if (auto) probeAttempted = true;
        int current = SelectedCoreIndex();
        int seed = Environment.TickCount;
        var cancel = new CancellationTokenSource();
        probeCancel = cancel;
        probeRunning = true;
        probeCore = -1;
        Push();
        var started = Msg("probe");
        started["state"] = "running";
        started["auto"] = auto;
        Post(lastProbe = started);
        var result = Msg("probe");
        result["auto"] = auto;
        try
        {
            var score = await Task.Factory.StartNew(delegate {
                var first = CoreProbe.Measure(cpuTopology.Choices, current, cancel.Token, seed);
                if (first.Core != current)
                {
                    var repeat = CoreProbe.Measure(cpuTopology.Choices, current, cancel.Token, unchecked(seed + 173));
                    first.Confirm(repeat, current);
                    if (first.Core != current)
                        MatchReports.CheckCoreHistory(DataDir, first, current, cancel.Token);
                }
                return first;
            }, cancel.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (IsDisposed || Disposing) return;
            if (cancel.IsCancellationRequested || SelectedCoreIndex() != current || ProbeBlocked() ||
                (auto && ui.CoreMode != "smart")) throw new OperationCanceledException();
            if (auto)
            {
                if (score.Core != current) SelectCore(score.Core);
                ui.SmartCore = score.Core;
                ui.ProbeBoot = BootSeconds();
                probeCached = true;
                try { ui.Save(); }
                catch (Exception ex) { Notify("无法保存界面设置：" + ex.Message, true); }
            }
            probeCore = score.Core;
            result["state"] = "done";
            result["core"] = score.Core;
            result["summary"] = score.Summary;
            result["report"] = score.Report;
        }
        catch (OperationCanceledException)
        {
            result["state"] = "clear";
            quietIntervals = 0;
            previousTotal = 0;
            if (auto) probeAttempted = false;
        }
        catch (Exception ex)
        {
            result["state"] = "error";
            result["summary"] = ex.GetBaseException().Message;
        }
        finally
        {
            probeCancel = null;
            cancel.Dispose();
            probeRunning = false;
            if (!IsDisposed && !Disposing) Push();
        }
        lastProbe = (string)result["state"] == "clear" ? null : result;
        Post(result);
    }
}
