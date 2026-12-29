using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class LowMemoryException : Exception { }

internal static class MemoryGuard
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Status
    {
        internal uint Length, Load;
        internal ulong Total, Available, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref Status status);

    internal static bool Low(ulong total, ulong free)
    {
        return free < Math.Max(1024UL * 1024 * 1024, total / 10);
    }

    internal static void Check()
    {
        var s = new Status { Length = (uint)Marshal.SizeOf(typeof(Status)) };
        if (!GlobalMemoryStatusEx(ref s) || Low(s.Total, s.Available)) throw new LowMemoryException();
    }
}

internal sealed class CoreProbe
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")]
    private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentProcessorNumber();
    internal int Core;
    internal string Report, Summary;
    private readonly Dictionary<int,double> qualified = new Dictionary<int,double>();
    private static volatile uint sink;

    // Compare against the actual selection, including CPU 0, a sibling or an E-core
    // explicitly chosen by the user. Never silently substitute a missing reference.
    internal static CoreProbe Measure(CpuChoice[] choices, int current, CancellationToken token, int seed)
    {
        token.ThrowIfCancellationRequested();
        var cpus = choices.Where(c => (!c.IsHybrid || c.IsPerformanceCore) && !c.IsSmtSibling &&
            c.Index > 0 && c.Index < 64).Select(c => c.Index).Take(12).ToList();
        if (!cpus.Contains(current) && current >= 0 && current < 64 && choices.Any(c => c.Index == current))
            cpus.Add(current);
        if (cpus.Count < 2) throw new InvalidOperationException("可用核心不足，已保留原目标。");
        var samples = cpus.ToDictionary(c => c, c => new double[5]);
        var random = new Random(seed);
        var thread = GetCurrentThread();
        var clock = Stopwatch.StartNew();
        for (int pass = 0; pass < 5; pass++)
        {
            // One small block per CPU. Do not put the CPU to sleep between timed samples.
            foreach (int cpu in cpus.OrderBy(c => random.Next()))
            {
                token.ThrowIfCancellationRequested();
                if (clock.ElapsedMilliseconds > 8000) throw new InvalidOperationException("系统繁忙，已保留原目标。");
                if (InstalledApps.Running(GameResources.ProcessName)) throw new OperationCanceledException();
                var ticks = new long[32];
                UIntPtr old = SetThreadAffinityMask(thread, new UIntPtr(1UL << cpu));
                if (old == UIntPtr.Zero) continue;
                try
                {
                    for (int i = -5; i < ticks.Length; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        uint value = 17;
                        long start = Stopwatch.GetTimestamp();
                        for (int j = 0; j < 180000; j++) value = unchecked(value * 1664525 + 1013904223);
                        sink = value;
                        long elapsed = Stopwatch.GetTimestamp() - start;
                        if (i >= 0) ticks[i] = GetCurrentProcessorNumber() == cpu ? elapsed : 0;
                    }
                }
                finally
                {
                    if (SetThreadAffinityMask(thread, old) == UIntPtr.Zero)
                        throw new InvalidOperationException("无法恢复测试线程，测试已中止。");
                }
                Array.Sort(ticks);
                if (ticks[0] > 0) samples[cpu][pass] = ticks[30] * 1e6 / Stopwatch.Frequency;
            }
        }
        return Rank(samples, current);
    }

    internal void Confirm(CoreProbe repeat, int current)
    {
        Report += "\n\n" + repeat.Report;
        // The two fastest CPUs may trade places. Only the same candidate
        // beating the reference in BOTH batches is eligible. Minimize its worse P95.
        var shared = qualified.Keys.Where(cpu => repeat.qualified.ContainsKey(cpu))
            .Select(cpu => new { Cpu = cpu, Worst = Math.Max(qualified[cpu], repeat.qualified[cpu]) })
            .OrderBy(x => x.Worst).ThenBy(x => x.Cpu).FirstOrDefault();
        if (shared != null)
        {
            Core = shared.Cpu;
            Summary = "P95 " + shared.Worst.ToString("F1") + " μs";
            return;
        }
        Core = current;
        Summary = "复测未确认优势，保留当前核心。";
    }

    internal static CoreProbe Rank(Dictionary<int,double[]> samples, int current)
    {
        var scores = samples.Where(x => x.Value.Length == 5 && x.Value.All(t => t > 0 && !double.IsInfinity(t)))
            .Select(x => new { Cpu = x.Key, Median = x.Value.OrderBy(t => t).ElementAt(2), Times = x.Value })
            .OrderBy(x => x.Median).ThenBy(x => x.Cpu).ToArray();
        var baseline = scores.FirstOrDefault(x => x.Cpu == current);
        var eligible = scores.Where(x => baseline != null && x.Cpu != current &&
            x.Median <= baseline.Median * .92 &&
            Enumerable.Range(0,5).Count(i => x.Times[i] <= baseline.Times[i] * .92) >= 4).ToArray();
        var best = eligible.FirstOrDefault();
        var result = new CoreProbe {
            Core = best == null ? current : best.Cpu,
            Summary = baseline == null || scores.Length < 2 ? "可用核心不足，已保留原目标。" :
                best == null ? "没有稳定领先的核心。" : "P95 " + best.Median.ToString("F1") + " μs",
            Report = String.Join("\n", scores.Select(x => String.Format("CPU {0,-2}    {1,6:F1} μs    {2}",
                x.Cpu, x.Median, String.Join("  ", x.Times.Select(t => t.ToString("F1"))))))
        };
        foreach (var item in eligible) result.qualified.Add(item.Cpu, item.Median);
        return result;
    }
}
