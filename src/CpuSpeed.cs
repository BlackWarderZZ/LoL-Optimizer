using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

// How fast a processor core really runs under load. League of Legends mostly waits for one thread, so this number sets the
// frame rate in fights; laptops often hold it far below what the processor can do.
internal static class CpuSpeed
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);

    // Keeps one core busy for about 1.5 seconds and returns its speed in GHz, 0 when Windows does not report it.
    internal static double Measure(int core)
    {
        double speed = 0;
        var worker = new Thread(delegate()
        {
            if (core < 64) SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)(1UL << core));
            using (var counter = new MatchMachine(core))
            {
                Spin(300); // the core needs a moment to reach its full speed
                counter.Sample();
                Spin(1200);
                counter.Sample();
                if (counter.Clock.Count != 0) speed = counter.Clock.Last().Value;
            }
        }) { IsBackground = true };
        worker.Start();
        worker.Join();
        return speed;
    }

    private static void Spin(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds) Thread.SpinWait(200);
    }

    // The top speed the mainboard reports for this core, in GHz; Windows notes it at every start. 0 when unknown.
    // states: how many sleep states it offers, -1 when unknown. With only one (C1) idle cores count as busy, and Intel
    // processors then never go above the speed meant for all cores together.
    internal static double Rated(int core, out int states)
    {
        states = -1;
        try
        {
            var query = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-Kernel-Processor-Power'] and EventID=55]]") { ReverseDirection = true };
            using (var reader = new EventLogReader(query))
                for (int i = 0; i < 256; i++)
                    using (var e = reader.ReadEvent())
                    {
                        if (e == null) return 0;
                        var values = new Dictionary<string, string>();
                        var xml = new System.Xml.XmlDocument();
                        xml.LoadXml(e.ToXml());
                        foreach (System.Xml.XmlElement data in xml.GetElementsByTagName("Data")) values[data.GetAttribute("Name")] = data.InnerText;
                        if (values["Number"] != core.ToString(CultureInfo.InvariantCulture)) continue;
                        string count;
                        if (!values.TryGetValue("IdleStateCount", out count) || !Int32.TryParse(count, out states)) states = -1;
                        return Math.Round(Double.Parse(values["NominalFrequency"], CultureInfo.InvariantCulture) * Double.Parse(values["MaximumPerformancePercent"], CultureInfo.InvariantCulture) / 1e5, 1);
                    }
        }
        catch (EventLogException) { }
        catch (UnauthorizedAccessException) { }
        catch (KeyNotFoundException) { }
        catch (FormatException) { }
        return 0;
    }
}
