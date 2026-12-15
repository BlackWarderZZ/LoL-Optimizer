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
    internal int Core;
    private string report;
    internal string Report { get { return report; } }
    private static volatile uint sink;

    internal static CoreProbe Run(CpuChoice[] choices)
    {
        var cpus = choices.Where(c => (!c.IsHybrid || c.IsPerformanceCore) && !c.IsSmtSibling &&
            c.Index >= 0 && c.Index < 64).Take(12).Select(c => c.Index).ToArray();
        if (cpus.Length > 1) cpus = cpus.Where(x => x != 0).ToArray();
        var samples = cpus.ToDictionary(x => x, x => new List<long>());
        var random = new Random(17);
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (int cpu in cpus.OrderBy(x => random.Next()))
            {
                foreach (var game in Process.GetProcessesByName(GameResources.ProcessName))
                    using (game) throw new InvalidOperationException("请在对局结束后测试。");
                IntPtr thread = GetCurrentThread();
                UIntPtr old = SetThreadAffinityMask(thread, new UIntPtr(1UL << cpu));
                if (old == UIntPtr.Zero) continue;
                try
                {
                    for (int i = -3; i < 48; i++)
                    {
                        Thread.Sleep(2);
                        uint value = 17;
                        long start = Stopwatch.GetTimestamp();
                        for (int j = 0; j < 180000; j++) value = unchecked(value * 1664525 + 1013904223);
                        sink = value;
                        long ticks = Stopwatch.GetTimestamp() - start;
                        if (i >= 0) samples[cpu].Add(ticks);
                    }
                }
                finally
                {
                    if (SetThreadAffinityMask(thread, old) == UIntPtr.Zero)
                        throw new InvalidOperationException("无法恢复测试线程，测试已中止。");
                }
            }
        }
        var scores = samples.Where(x => x.Value.Count == 144)
            .Select(x => new { Cpu = x.Key, Time = x.Value.OrderBy(t => t).ElementAt(136) * 1e6 / Stopwatch.Frequency })
            .OrderBy(x => x.Time).ToArray();
        if (scores.Length == 0) throw new InvalidOperationException("没有可测试的核心。");
        // Prefer the topology ranking when the short synthetic probe is effectively tied.
        int selected = cpus.First(c => scores.Any(s => s.Cpu == c && s.Time <= scores[0].Time * 1.05));
        return new CoreProbe { Core = selected, report = String.Join("\n", scores.Select(x =>
            String.Format("CPU {0}    {1:F1} μs", x.Cpu, x.Time))) };
    }

    public override string ToString()
    {
        return "候选核计算耗时 P95，越低越好（非游戏帧时间）\n\n" + report +
            "\n\n相差 5% 内优先沿用拓扑推荐。是否选用 CPU " + Core + "？不会自动开启绑核。";
    }
}
