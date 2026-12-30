// Uses only the test process and its own main thread. No game or administrator rights required.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

internal static class AffinityTest
{
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessorNumber();
    [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr thread, out long created, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationThread(IntPtr thread, int kind, out IntPtr value, int length, IntPtr returned);
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static FieldInfo Field(string name)
    {
        return typeof(GameThreadAffinity).GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
    }

    static void TestPresenterChange(int pid, string dir, int cpu, UIntPtr original)
    {
        int otherTid = 0;
        using (var ready = new ManualResetEvent(false))
        using (var done = new ManualResetEvent(false))
        {
            var other = new Thread(() => { otherTid = (int)GetCurrentThreadId(); ready.Set(); done.WaitOne(); });
            other.Start();
            try
            {
                Check(ready.WaitOne(3000), "alternate presenter running");
                var evidence = new RecentPresenter(pid);
                string status = GameThreadAffinity.Tick(dir, cpu, false);
                Check(status.StartsWith("已绑定出帧线程 " + GetCurrentThreadId() + " "), "original presenter alive");
                int captures = 0;
                int firstTid = (int)GetCurrentThreadId();
                long now = DateTime.UtcNow.ToFileTimeUtc();
                GameThreadAffinity.EtwCaptureOverride = delegate
                {
                    int attempt = Interlocked.Increment(ref captures);
                    return new EtwCalibrationResult { Status = EtwStatus.Succeeded,
                        ThreadId = attempt == 1 ? firstTid : otherTid, FirstEventFileTimeUtc = now };
                };
                for (int i = 119; i >= 0; i--) evidence.Observe(otherTid, now - i);
                status = GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(SpinWait.SpinUntil(() => Field("reverifyTask").GetValue(null) == null, 3000) &&
                      captures == 1, "cached presenter change triggers independent verification");
                Check(!status.StartsWith("已绑定") && (int)Field("directEtwTid").GetValue(null) == 0,
                    "recorder alone cannot authorize switching");
                GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(Field("reverifyTask").GetValue(null) == null && captures == 1, "conflicting evidence backs off");
                Field("directEtwLastVerifyUtc").SetValue(null, DateTime.MinValue);
                GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(SpinWait.SpinUntil(() => Field("reverifyTask").GetValue(null) == null, 3000) &&
                      captures == 2, "retry after backoff");
                Check(SetThreadAffinityMask(GetCurrentThread(), original) == original, "old live thread restored");
                status = GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(status.StartsWith("已通过 ETW 实时绑定出帧线程 " + otherTid + " "), "switch to confirmed presenter");
            }
            finally
            {
                GameThreadAffinity.EtwCaptureOverride = null;
                GameThreadAffinity.Cancel();
                done.Set();
                other.Join();
            }
        }
    }
    static void TestTopology()
    {
        var hybrid = Enumerable.Range(0, 24).Select(i => new CpuCoreDescriptor {
            EfficiencyClass = (byte)(i < 8 ? 1 : 0),
            Group0Mask = i < 8 ? 3UL << (2 * i) : 1UL << (i + 8)
        }).ToArray();
        var intel = CpuTopology.Build(hybrid, null);
        Check(intel.RecommendedCore == 14 && intel.PhysicalCoreCount == 24 &&
            intel.Choices.Count(c => c.IsPerformanceCore && !c.IsSmtSibling) == 8, "8P SMT + 16E");
        var plain = Enumerable.Range(0, 8).Select(i => new CpuCoreDescriptor { Group0Mask = 1UL << i }).ToArray();
        Check(CpuTopology.Build(plain, null).Choices.All(c => !c.IsSmtSibling && !c.IsHybrid), "8 cores without SMT");
        var smt = Enumerable.Range(0, 16).Select(i => new CpuCoreDescriptor { Group0Mask = (1UL << i) | (1UL << (i + 16)) }).ToArray();
        var dual = CpuTopology.Build(smt, new[] {
            new CpuCacheDescriptor { Level = 3, CacheSizeBytes = 96 << 20, Group0Mask = 0x00ff00ff },
            new CpuCacheDescriptor { Level = 3, CacheSizeBytes = 32 << 20, Group0Mask = 0xff00ff00 }
        });
        Check(dual.RecommendedCore == 7 && dual.Choices.Count(c => c.HasLargeL3) == 16 &&
            dual.Choices.Single(c => c.Index == 23).CoreIndex == dual.Choices[0].CoreIndex,
            "dual CCD asymmetric L3 and nonadjacent SMT");
        var sparse = CpuTopology.Build(new[] { new CpuCoreDescriptor { Group0Mask = 1UL << 63 },
            new CpuCoreDescriptor { Group0Mask = 3 } }, null);
        Check(sparse.ContainsCore(63) && !sparse.ContainsCore(2) && !sparse.ContainsCore(64), "sparse group 0 and upper boundary");
    }

    static void TestProbe()
    {
        var runs = new System.Collections.Generic.Dictionary<int,double[]> {
            {12,new double[]{100,100,100,100,100}}, {2,new double[]{95,96,95,94,96}} };
        Check(CoreProbe.Rank(runs,12).Core == 12, "near ties retain current CPU");
        runs[2] = new double[]{80,80,80,150,150};
        Check(CoreProbe.Rank(runs,12).Core == 12, "three wins cannot replace a core");
        runs[2] = new double[]{80,80,80,80,150};
        Check(CoreProbe.Rank(runs,12).Core == 2, "four strong wins pass the first comparison");
        var suggestion = CoreProbe.Rank(runs,12);
        suggestion.Confirm(new CoreProbe { Core = 4 }, 12);
        Check(suggestion.Core == 12, "different retest winner keeps current target");
        runs[4] = new double[]{81,81,81,81,81};
        suggestion = CoreProbe.Rank(runs,12);
        runs[2] = new double[]{90,90,90,150,150};
        suggestion.Confirm(CoreProbe.Rank(runs,12),12);
        Check(suggestion.Core == 4, "same strong candidate qualifies twice even when first place changes");
        runs.Remove(4);
        runs[2] = new double[]{80,80,80,80,150};
        Check(PreloadWindow.SameBoot(1000,1001) && !PreloadWindow.SameBoot(1000,1200) &&
            !PreloadWindow.SameBoot(0,1000), "boot cache invalidation");
        string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            for (int i = 0; i < 6; i++)
            {
                int target = i < 3 ? 12 : 2;
                var r = new MatchReport { id = "test" + i, source = "frames", length = 600, avg = 200,
                    game = "test", map = "aram", low1 = target == 12 ? 160 : 130, low01 = 100,
                    hitches = 2, presentCpu = new int[64], replay = i == 5,
                    on = new System.Collections.Generic.Dictionary<string,object> {
                        {"core",target},{"bound",true},{"maskConflicts",0},{"display",new[]{3840,2160,180}},
                        {"quality",new[]{4,4,4,0}},{"cap",240},{"latency",2},{"preload",true},{"boost",false}
                    }};
                r.presentCpu[target] = 90000;
                MatchReports.Save(temp,r);
                if (i != 5) continue;
                suggestion = CoreProbe.Rank(runs,12);
                MatchReports.CheckCoreHistory(temp,suggestion,12,CancellationToken.None);
                Check(suggestion.Core == 2 && suggestion.Summary.Contains("暂无"), "replays cannot validate real-match history");
                r.replay = false;
                MatchReports.Save(temp,r);
                MatchReports.CheckCoreHistory(temp,suggestion,12,CancellationToken.None);
                Check(suggestion.Core == 12 && suggestion.Summary.Contains("实战"), "worse 1% low vetoes synthetic win");
                var better = new CoreProbe { Core=12, Summary="test" };
                MatchReports.CheckCoreHistory(temp,better,2,CancellationToken.None);
                Check(better.Core == 12 && better.Summary.Contains("通过"), "comparable stable low frames pass");
                r.on["driver"] = "621.72";
                MatchReports.Save(temp,r);
                suggestion = CoreProbe.Rank(runs,12);
                MatchReports.CheckCoreHistory(temp,suggestion,12,CancellationToken.None);
                Check(suggestion.Core == 2 && suggestion.Summary.Contains("暂无"), "driver versions separate match groups");
                Check(MatchReports.RecentGraphics(temp).Count() == 6, "recent graphics reads old and new reports");
            }
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp,true);
        }
        runs.Remove(12);
        Check(CoreProbe.Rank(runs,12).Core == 12, "missing reference never changes target");
        var choices = CpuTopology.Detect().Choices;
        var cpu = choices[0].Index;
        var token = new CancellationTokenSource();
        token.Cancel();
        try { CoreProbe.Measure(choices,cpu,token.Token,0); throw new Exception("ignored cancellation"); }
        catch (OperationCanceledException) { Check(true,"cancelled comparison"); }
    }

    static void Main()
    {
        TestProbe();
        TestTopology();
        using (var self = Process.GetCurrentProcess())
        {
            var thread = GetCurrentThread();
            IntPtr address;
            Check(NtQueryInformationThread(thread, 9, out address, IntPtr.Size, IntPtr.Zero) == 0, "test thread entry");
            var module = self.Modules.Cast<ProcessModule>().Single(m => address.ToInt64() >= m.BaseAddress.ToInt64() &&
                address.ToInt64() < m.BaseAddress.ToInt64() + m.ModuleMemorySize);
            string exe = self.MainModule.FileName, dir = Path.GetDirectoryName(exe);
            GameThreadAffinity.TestOwnProcess = true;
            GameThreadAffinity.StorePath = Path.Combine(dir, Guid.NewGuid().ToString() + ".ini");
            VerifiedBuildStore.ExtraBuiltInSeedForTest = new VerifiedBuildRecord {
                Version = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "",
                Sha256 = VerifiedBuildStore.ComputeFileSha256Cached(exe), Source = "etw",
                ModuleName = module.ModuleName, StartRva = address.ToInt64() - module.BaseAddress.ToInt64()
            };
            ulong allowed = (ulong)self.ProcessorAffinity.ToInt64();
            int[] cpus = Enumerable.Range(0, 64).Where(c => (allowed & (1UL << c)) != 0).ToArray();
            if (cpus.Length < 2) { Console.WriteLine("SKIP need two processors"); return; }
            int cpu = cpus[0], other = cpus[1];
            var target = new UIntPtr(1UL << cpu);
            var original = SetThreadAffinityMask(thread, target);
            Check(original != UIntPtr.Zero && SetThreadAffinityMask(thread, original) == target, "test affinity access");
            try
            {
                foreach (int index in cpus)
                {
                    var result = GameThreadAffinity.Tick(dir, index, false);
                    Check(result.StartsWith("已绑定出帧线程 ") && GetCurrentProcessorNumber() == index &&
                        SetThreadAffinityMask(thread, new UIntPtr(1UL << index)).ToUInt64() == (1UL << index),
                        "live test thread runs on CPU " + index);
                }
                GameThreadAffinity.Cancel();
                Check(SetThreadAffinityMask(thread, original) == original, "restore after all logical cores");
                var evidence = new RecentPresenter(self.Id);
                int tid = (int)GetCurrentThreadId();
                long now = DateTime.UtcNow.ToFileTimeUtc(), first;
                for (int i = 119; i >= 1; i--) evidence.Observe(tid, now - i * 50000L);
                Check(evidence.Read(self.Id, now, out first) == 0, "119 events insufficient");
                evidence.Observe(tid, now);
                Check(evidence.Read(self.Id + 1, now, out first) == 0, "wrong PID rejected");
                Check(evidence.Read(self.Id, now - 1, out first) == 0, "future events rejected");
                Check(evidence.Read(self.Id, now + 70000000, out first) == 0, "stale events rejected");
                Check(evidence.Read(self.Id, now, out first) == tid && first == now - 119 * 50000L, "recent presenter identified");
                evidence.Observe(tid + 1, now + 1);
                Check(evidence.Read(self.Id, now + 1, out first) == 0, "mixed thread events rejected");
                string status = GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(status.StartsWith("已绑定出帧线程 " + GetCurrentThreadId() + " "), status);
                int scans = GameThreadAffinity.ThreadStartScanAttempts;
                int binds = GameThreadAffinity.BindOpenAttempts;
                now = DateTime.UtcNow.ToFileTimeUtc();
                for (int i = 119; i >= 0; i--) evidence.Observe(tid, now - i);
                for (int i = 0; i < 10; ++i) GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(GameThreadAffinity.ThreadStartScanAttempts == scans && evidence.Confirmations == 10 &&
                      GameThreadAffinity.BindOpenAttempts == binds, "10 verified ticks without rescanning or rebinding");
                GameThreadAffinity.Tick(dir, cpu, false);
                Check(GameThreadAffinity.ThreadStartScanAttempts > scans, "no recorder keeps full validation");
                var external = new UIntPtr(1UL << other);
                Check(SetThreadAffinityMask(thread, external) == target, "simulate external change");
                var late = new RecentPresenter(self.Id);
                status = GameThreadAffinity.TickWithFrames(dir, cpu, false, late);
                GameThreadAffinity.TickWithFrames(dir, cpu, false, late);
                Check(!status.StartsWith("已绑定") && late.FullScans == 2 && late.Conflicts == 2 &&
                      late.Events.Count == 1 && late.Events[0].Item2 == 2, "stale evidence still records one conflict transition");
                Check(SetThreadAffinityMask(thread, target) == external, "restore test target");
                GameThreadAffinity.TickWithFrames(dir, cpu, false, late);
                Check(late.Confirmations == 0 && late.Events.Count == 2 && late.Events[1].Item2 == 3,
                    "mask recovery without claiming Present evidence");
                var startedLate = new RecentPresenter(self.Id);
                GameThreadAffinity.TickWithFrames(dir, cpu, false, startedLate);
                Check(startedLate.Events.Count == 1 && startedLate.Events[0].Item2 == 4,
                    "late recorder distinguishes existing binding from new binding");
                Check(SetThreadAffinityMask(thread, external) == target, "repeat external change");
                status = GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(!status.StartsWith("已绑定") && evidence.Conflicts == 1, "detect conflict with recorder");
                status = GameThreadAffinity.Tick(dir, cpu, false);
                Check(!status.StartsWith("已绑定"), "external override must not show success: " + status);
                GameThreadAffinity.Cancel();
                Check(SetThreadAffinityMask(thread, original) == external, "leave external affinity intact");
                GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                status = GameThreadAffinity.TickWithFrames(dir, other, false, evidence);
                Check(status.Contains("至 CPU " + other + "（") && SetThreadAffinityMask(thread, external) == external,
                    "manual core switch takes effect immediately");
                GameThreadAffinity.Cancel();
                Check(SetThreadAffinityMask(thread, original) == original, "restore original mask after switching");

                // Force the second binding path in this process. No real ETW session is started.
                GameThreadAffinity.Tick(dir, cpu, false);
                long created, exit, kernel, user;
                Check(GetThreadTimes(thread, out created, out exit, out kernel, out user), "thread creation time");
                Field("directEtwTid").SetValue(null, tid);
                Field("directEtwCreationTime").SetValue(null, created);
                Field("directEtwLastVerifyUtc").SetValue(null, DateTime.MinValue);
                int captures = 0;
                GameThreadAffinity.EtwCaptureOverride = delegate
                {
                    Interlocked.Increment(ref captures);
                    throw new InvalidOperationException("simulated trace failure");
                };
                long seq = (long)Field("reverifySeq").GetValue(null);
                status = GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(status.StartsWith("已通过 ETW") && (long)Field("reverifySeq").GetValue(null) == seq,
                    "active recorder replaces redundant direct ETW session");
                GameThreadAffinity.Tick(dir, cpu, false);
                Check(SpinWait.SpinUntil(() => Field("reverifyTask").GetValue(null) == null, 3000) &&
                    captures == 1, "direct ETW fallback attempted");
                GameThreadAffinity.Tick(dir, cpu, false);
                Check((long)Field("reverifySeq").GetValue(null) == seq + 1, "trace failure backs off");
                Check(SetThreadAffinityMask(thread, external) == target, "direct binding applied");
                status = GameThreadAffinity.TickWithFrames(dir, cpu, false, evidence);
                Check(!status.StartsWith("已通过 ETW") && evidence.Conflicts == 2, "direct binding conflict");
                GameThreadAffinity.Cancel();
                SetThreadAffinityMask(thread, original);
                TestPresenterChange(self.Id, dir, cpu, original);
            }
            finally
            {
                GameThreadAffinity.EtwCaptureOverride = null;
                GameThreadAffinity.Cancel();
                SetThreadAffinityMask(thread, original);
            }
        }
    }
}
