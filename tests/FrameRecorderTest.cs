// Compares the frame recorder with a window that notes its own frames, and measures what recording costs.
// Needs administrator rights, as the recorder does. Usage: FrameRecorderTest.exe <LoL-Optimize.exe> <result.txt>
// The window is this program again: FrameRecorderTest.exe --draw <notes.bin> <capped|free> <seconds> <event name>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class FrameRecorderTest
{
    private const BindingFlags B = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const string Session = "LoLOptimizer_FrameTest";
    private static StreamWriter report;
    private static int failed;

    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDesc
    {
        internal uint Width, Height, RateTop, RateBottom, Format, Scanline, Scaling, Samples, Quality, Usage, Buffers;
        internal IntPtr Window;
        internal int Windowed;
        internal uint Effect, Flags;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter, int driver, IntPtr software, uint flags, IntPtr levels, uint count, uint sdk, ref SwapChainDesc desc, out IntPtr chain, out IntPtr device, out int level, out IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PresentCall(IntPtr self, uint sync, uint flags);

    private static void Say(string text) { report.WriteLine(text); report.Flush(); Console.WriteLine(text); }
    private static void Check(string name, bool ok, string detail) { if (!ok) failed++; Say((ok ? "PASS " : "FAIL ") + name + ": " + detail); }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args[0] == "--draw") return Draw(args[1], args[2] == "capped", Double.Parse(args[3]), args[4]);
        using (report = new StreamWriter(args[1]))
        {
            try { Run(Assembly.LoadFrom(args[0]).GetType("FrameRecorder")); }
            catch (Exception ex) { failed++; Say("FAIL " + ex); }
            Say("failed " + failed);
        }
        return failed;
    }

    private static int Draw(string notes, bool capped, double seconds, string go)
    {
        using (var form = new Form { Width = 320, Height = 200, Text = "Frame test", StartPosition = FormStartPosition.Manual, Left = 40, Top = 40, ShowInTaskbar = false })
        {
            form.Show();
            var desc = new SwapChainDesc { Width = 300, Height = 160, Format = 28, Samples = 1, Usage = 0x20, Buffers = 3, Window = form.Handle, Windowed = 1, Effect = 4 };
            IntPtr chain, device, context;
            int level, result = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 1, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, ref desc, out chain, out device, out level, out context);
            if (result < 0) return result;
            var present = (PresentCall)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(chain), 8 * IntPtr.Size), typeof(PresentCall));
            var times = new List<long>(2000000);
            using (var ready = EventWaitHandle.OpenExisting(go + "_ready")) using (var start = EventWaitHandle.OpenExisting(go)) { ready.Set(); start.WaitOne(); }
            long begin = Stopwatch.GetTimestamp(), end = begin + (long)(seconds * Stopwatch.Frequency);
            for (int n = 0; Stopwatch.GetTimestamp() < end; n++)
            {
                if (capped)
                {
                    // 200 frames per second, every 500th one 60 ms long.
                    long due = (times.Count == 0 ? begin : times[times.Count - 2]) + (long)((n % 500 == 499 ? .060 : .005) * Stopwatch.Frequency);
                    while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(20);
                    if (n % 50 == 0) present(chain, 0, 1); // a test call that shows nothing
                }
                times.Add(Stopwatch.GetTimestamp());
                present(chain, 0, 0);
                times.Add(Stopwatch.GetTimestamp());
                if (n % 64 == 0) Application.DoEvents();
            }
            using (var w = new BinaryWriter(File.Create(notes))) { w.Write(times.Count); foreach (long t in times) w.Write(t); }
        }
        return 0;
    }

    private sealed class Result { internal double[] Step, Wait, OwnStep, OwnWait; internal double Cpu, Seconds, Stop, MemoryMb; internal int Problem; }

    private static Result Record(Type type, bool record, bool capped, double seconds)
    {
        string notes = Path.GetTempFileName(), go = "FrameTest_" + Guid.NewGuid().ToString("N");
        var r = new Result();
        using (var ready = new EventWaitHandle(false, EventResetMode.AutoReset, go + "_ready")) using (var start = new EventWaitHandle(false, EventResetMode.AutoReset, go))
        using (var draw = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--draw \"" + notes + "\" " + (capped ? "capped " : "free ") + seconds + " " + go) { UseShellExecute = false }))
        {
            if (!ready.WaitOne(15000)) throw new InvalidOperationException("the test window did not start");
            var me = Process.GetCurrentProcess();
            GC.Collect();
            long memory = GC.GetTotalMemory(true);
            TimeSpan cpu = me.TotalProcessorTime;
            object recorder = null;
            if (record)
            {
                var start_ = new object[] { draw.Id, Session, 0 };
                recorder = type.GetMethod("Start", B).Invoke(null, start_);
                r.Problem = (int)start_[2];
                if (recorder == null) draw.Kill();
                if (recorder == null) throw new InvalidOperationException("recorder: Windows error " + r.Problem);
                Thread.Sleep(300);
            }
            var clock = Stopwatch.StartNew();
            start.Set();
            draw.WaitForExit();
            r.Seconds = clock.Elapsed.TotalSeconds;
            if (draw.ExitCode != 0) throw new InvalidOperationException("the test window failed: " + draw.ExitCode);
            if (record)
            {
                clock.Restart();
                object log = type.GetMethod("Stop", B).Invoke(recorder, null);
                r.Stop = clock.Elapsed.TotalMilliseconds;
                me.Refresh();
                r.Cpu = (me.TotalProcessorTime - cpu).TotalSeconds;
                r.MemoryMb = (GC.GetTotalMemory(false) - memory) / 1048576.0;
                if (log != null)
                {
                    r.Step = ((int[])log.GetType().GetField("Step", B).GetValue(log)).Select(t => t / 1e4).ToArray();
                    r.Wait = ((int[])log.GetType().GetField("Wait", B).GetValue(log)).Select(t => t / 1e4).ToArray();
                }
            }
        }
        using (var reader = new BinaryReader(File.OpenRead(notes)))
        {
            var times = new long[reader.ReadInt32()];
            for (int i = 0; i < times.Length; i++) times[i] = reader.ReadInt64();
            double ms = 1000.0 / Stopwatch.Frequency;
            r.OwnStep = Enumerable.Range(0, times.Length / 2 - 1).Select(i => (times[2 * i + 2] - times[2 * i]) * ms).ToArray();
            r.OwnWait = Enumerable.Range(0, times.Length / 2).Select(i => (times[2 * i + 1] - times[2 * i]) * ms).ToArray();
        }
        File.Delete(notes);
        return r;
    }

    private static double At(IEnumerable<double> values, double part) { var v = values.OrderBy(x => x).ToArray(); return v[(int)Math.Min(v.Length - 1, v.Length * part)]; }

    private static void Run(Type type)
    {
        var a = Record(type, true, true, 30);
        Check("events arrived", a.Step != null, a.Step == null ? "none" : a.Step.Length + 1 + " frames");
        if (a.Step == null) return;
        Check("no frame lost or added", a.Step.Length == a.OwnStep.Length, "recorded " + (a.Step.Length + 1) + ", drawn " + (a.OwnStep.Length + 1));
        int n = Math.Min(a.Step.Length, a.OwnStep.Length);
        var gap = Enumerable.Range(0, n).Select(i => Math.Abs(a.Step[i] - a.OwnStep[i])).ToArray();
        Check("length of every frame", At(gap, .99) < .1, String.Format("difference median {0:F4} ms, 99% below {1:F4} ms, most {2:F3} ms at frame {3}", At(gap, .5), At(gap, .99), gap.Max(), Array.IndexOf(gap, gap.Max())));
        Check("long frames", a.Step.Count(s => s > 50) == a.OwnStep.Count(s => s > 50) && a.Step.Any(s => s > 50), "recorded " + a.Step.Count(s => s > 50) + ", drawn " + a.OwnStep.Count(s => s > 50));
        var wait = Enumerable.Range(0, n).Select(i => Math.Abs(a.Wait[i] - a.OwnWait[i])).ToArray();
        Check("time inside Present", At(wait, .99) < .1, String.Format("difference median {0:F4} ms, 99% below {1:F4} ms", At(wait, .5), At(wait, .99)));
        Check("processor time of the recorder", a.Cpu / a.Seconds < .01, String.Format("{0:F3} s in {1:F0} s at 200 FPS = {2:F2}% of one core", a.Cpu, a.Seconds, 100 * a.Cpu / a.Seconds));
        Check("memory", a.MemoryMb < 4, String.Format("{0:F2} MB for {1} frames", a.MemoryMb, a.Step.Length));
        Say(String.Format("INFO stopping took {0:F0} ms", a.Stop));

        // A session left behind by a crash: the first recorder is never stopped.
        var left = new object[] { Process.GetCurrentProcess().Id, Session, 0 };
        object lost = type.GetMethod("Start", B).Invoke(null, left);
        var b = Record(type, true, true, 4);
        Check("takes over a session left behind", lost != null && b.Step != null && b.Step.Length == b.OwnStep.Length, "recorded " + (b.Step == null ? 0 : b.Step.Length + 1) + ", drawn " + (b.OwnStep.Length + 1));

        // What one frame costs the program that draws: as many frames as possible, with and without recording, in turns.
        var with = new List<double>();
        var without = new List<double>();
        for (int round = 0; round < 6; round++)
            foreach (bool on in round % 2 == 0 ? new[] { false, true } : new[] { true, false })
            {
                var r = Record(type, on, false, 5);
                (on ? with : without).Add(r.OwnStep.Average() * 1000);
                if (on && r.Step.Length != r.OwnStep.Length) Say("INFO at " + (1000 / r.OwnStep.Average()).ToString("F0") + " FPS recorded " + r.Step.Length + " of " + r.OwnStep.Length);
            }
        Say("INFO us per frame without: " + String.Join(" ", without.Select(v => v.ToString("F2"))));
        Say("INFO us per frame with:    " + String.Join(" ", with.Select(v => v.ToString("F2"))));
        double cost = At(with, .5) - At(without, .5);
        Check("cost per frame", cost < 10, String.Format("{0:F2} us, {1:F3}% of a frame at 240 FPS", cost, cost / 41.667));
        Check("no session is left", !Running(), "checked by name");
    }

    private static bool Running()
    {
        using (var p = Process.Start(new ProcessStartInfo("logman.exe", "query " + Session + " -ets") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0; }
    }
}
