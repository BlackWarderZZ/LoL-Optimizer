using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

// The CPU values cover the interval ending at t. GPU readings are device-wide samples near t.
internal sealed class MatchActivity
{
    public double t, span, background, lobby, cores;
    public string top;
    public double? watts;
    public int? mhz, temp, util;

    private static readonly int OwnId = CurrentId();
    private static int CurrentId() { using (var p = Process.GetCurrentProcess()) return p.Id; }

    internal static Dictionary<string, double> Usage(IEnumerable<ProcessTable.Entry> previous,
        IEnumerable<ProcessTable.Entry> current, DateTime start, DateTime end)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (previous == null || current == null || end <= start) return result;
        var old = previous.ToDictionary(e => e.Id);
        long since = start.ToFileTimeUtc();
        double elapsed = (end - start).Ticks;
        foreach (var e in current)
        {
            if (e.Id == 0 || e.Id == OwnId || String.Equals(e.Name, GameResources.ProcessName, StringComparison.OrdinalIgnoreCase)
                || String.Equals(e.Name, "LoL-Optimize", StringComparison.OrdinalIgnoreCase)) continue;
            ProcessTable.Entry was;
            long cpu = e.Cpu;
            if (old.TryGetValue(e.Id, out was) && e.Started == was.Started) cpu -= was.Cpu;
            else if (e.Started < since) continue; // No baseline for a process already running.
            if (cpu <= 0) continue;
            string name = String.IsNullOrEmpty(e.Name) ? "System" : e.Name;
            double sum;
            result.TryGetValue(name, out sum);
            result[name] = sum + cpu / elapsed;
        }
        return result;
    }

    internal static MatchActivity Summarize(Dictionary<string, double> usage, double seconds)
    {
        var first = usage.OrderByDescending(v => v.Value).FirstOrDefault();
        double clients = 0;
        foreach (string name in new[] { "LeagueClient", "LeagueClientUx", "LeagueClientUxRender" })
        {
            double value;
            if (usage.TryGetValue(name, out value)) clients += value;
        }
        return new MatchActivity { span = Math.Round(seconds, 3), background = Math.Round(usage.Values.Sum(), 2),
            top = first.Value >= .005 ? first.Key : null, cores = Math.Round(first.Value, 2), lobby = Math.Round(clients, 2) };
    }
}

// Read the installed driver's optional counters without starting a program on each tick.
internal sealed class MatchGpu : IDisposable
{
    private const CallingConvention C = CallingConvention.Cdecl;
    [StructLayout(LayoutKind.Sequential)]
    private struct Rates { public uint gpu, memory; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint mw);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlDeviceGetClockInfo(IntPtr device, uint kind, out uint mhz);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint degrees);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll", CallingConvention = C)] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Rates rates);

    private bool initialized, attempted;
    private IntPtr device;

    internal void Read(MatchActivity result)
    {
        try
        {
            if (!attempted)
            {
                attempted = true;
                if (nvmlInit_v2() != 0) return;
                initialized = true;
                uint count;
                IntPtr handle;
                if (nvmlDeviceGetCount_v2(out count) != 0 || count != 1 ||
                    nvmlDeviceGetHandleByIndex_v2(0, out handle) != 0) { Dispose(); return; }
                device = handle;
            }
            if (device == IntPtr.Zero) return;
            uint value;
            Rates rates;
            if (nvmlDeviceGetPowerUsage(device, out value) == 0) result.watts = Math.Round(value / 1000.0, 1);
            if (nvmlDeviceGetClockInfo(device, 0, out value) == 0) result.mhz = (int)value;
            if (nvmlDeviceGetTemperature(device, 0, out value) == 0) result.temp = (int)value;
            if (nvmlDeviceGetUtilizationRates(device, out rates) == 0 && rates.gpu <= 100) result.util = (int)rates.gpu;
        }
        catch (DllNotFoundException) { Dispose(); }
        catch (EntryPointNotFoundException) { Dispose(); }
        catch (BadImageFormatException) { Dispose(); }
    }

    public void Dispose()
    {
        device = IntPtr.Zero;
        if (!initialized) return;
        initialized = false;
        try { nvmlShutdown(); } catch (EntryPointNotFoundException) { }
    }
}
