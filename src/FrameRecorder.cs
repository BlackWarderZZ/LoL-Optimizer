using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

// Every frame of one match. Times are in units of 100 ns.
internal sealed class FrameLog
{
    internal DateTime Start;
    // Step[i] is the time from the start of frame i to the start of the next one, Wait[i] the part of it spent inside Present.
    // The wait is where a frame limiter or a busy graphics card holds the game back.
    internal int[] Step, Wait;
    // One byte per Present. Low 7 bits are CPU (127 unknown), bit 7 means
    // a different thread than the previous Present on this swap chain.
    internal byte[] Cpu;
    internal List<Tuple<DateTime, int, int>> BindingEvents;
}

// Evidence for an already identified thread only. Never choose a new binding from
// the recorder. ETW delivers events in batches, so use event time, not delivery time.
internal sealed class RecentPresenter
{
    private readonly int pid;
    private readonly long[] times = new long[120];
    private int tid, next, count;
    private long last;
    // Written by the window timer only. Read once after the recorder is detached.
    internal int Confirmations, Conflicts, FullScans, LastConfirmedCpu = -1;
    internal readonly List<Tuple<DateTime, int, int>> Events = new List<Tuple<DateTime, int, int>>();
    private bool conflict;

    // UI thread only. Bound memory even when another tool keeps changing the mask.
    internal void Mark(int kind, int cpu)
    {
        if (Events.Count < 256) Events.Add(Tuple.Create(DateTime.UtcNow, kind, cpu));
        conflict = kind == 2;
    }

    internal void Checked(int cpu, bool matches, bool presenterConfirmed = true)
    {
        if (!matches)
        {
            if (!conflict) Mark(2, cpu);
            Conflicts++;
            return;
        }
        if (conflict) Mark(3, cpu);
        // The recorder can start after the first binding tick. Record the
        // first readback separately, without inventing a commit timestamp.
        if (Events.Count == 0) Mark(4, cpu);
        if (presenterConfirmed) { Confirmations++; LastConfirmedCpu = cpu; }
    }

    internal RecentPresenter(int pid) { this.pid = pid; }

    internal void Observe(int thread, long time)
    {
        lock (times)
        {
            if (thread != tid || time < last || time - last > TimeSpan.TicksPerSecond / 2)
                next = count = 0;
            tid = thread;
            last = times[next] = time;
            next = (next + 1) % times.Length;
            if (count < times.Length) count++;
        }
    }

    internal int Read(int process, long now, out long first)
    {
        lock (times)
        {
            first = times[next];
            if (process != pid || count != times.Length || now < last ||
                now - last > 6 * TimeSpan.TicksPerSecond || last - first > 5 * TimeSpan.TicksPerSecond)
                return 0;
            return tid;
        }
    }
}

// Listens to the "a frame was handed over" events Windows publishes for the game, from the start of a match to its end.
// The same events the thread calibration uses for a few seconds. Nothing is opened, read or changed in the game.
internal sealed class FrameRecorder : IDisposable
{
    // One fixed name: a session outlives a program that crashed, and the next start has to find and end it.
    internal const string Session = "LoLOptimizer_Frames";
    private const ushort PresentStop = 43, PresentMpoStop = 56;
    private const uint AlreadyExists = 183, TestPresent = 1;

    private sealed class Chain
    {
        internal long First, Last;
        internal uint LastTid;
        internal readonly List<byte> Cpu = new List<byte>();
        internal readonly List<int> Step = new List<int>(), Wait = new List<int>();
    }

    private readonly int pid;
    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();
    private readonly bool singleGroup = GetActiveProcessorGroupCount() == 1;
    internal readonly RecentPresenter Presenter;
    private readonly string name;
    private readonly Dictionary<ulong, Chain> chains = new Dictionary<ulong, Chain>();
    private readonly Dictionary<uint, Chain> inside = new Dictionary<uint, Chain>();
    // Windows calls these from the reader thread; the fields keep them alive until it ends.
    private readonly DxgiEtwCalibrator.BufferCallbackDelegate onBuffer;
    private readonly DxgiEtwCalibrator.EventRecordCallbackDelegate onEvent;
    private ulong session, trace = DxgiEtwCalibrator.InvalidProcessTraceHandle;
    private IntPtr loggerName;
    private Thread reader;
    private bool ended;

    [StructLayout(LayoutKind.Sequential)]
    private struct Filter { internal ulong Data; internal uint Size, Type; }

    // ENABLE_TRACE_PARAMETERS, version 2.
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct EnableParameters
    {
        [FieldOffset(0)] internal uint Version;
        [FieldOffset(32)] internal IntPtr Filters;
        [FieldOffset(40)] internal uint Count;
    }

    private unsafe FrameRecorder(int pid, string name)
    {
        this.pid = pid;
        Presenter = new RecentPresenter(pid);
        this.name = name;
        onBuffer = delegate { return 1; };
        onEvent = Read;
    }

    // Null when Windows refuses, for example without administrator rights; `problem` is then the Windows error number.
    internal static FrameRecorder Start(int pid, string name, out int problem)
    {
        var recorder = new FrameRecorder(pid, name);
        problem = (int)recorder.Open();
        if (problem == 0) return recorder;
        recorder.Dispose();
        return null;
    }

    private uint Open()
    {
        int size;
        IntPtr properties = DxgiEtwCalibrator.AllocTracePropertiesBuffer(out size);
        try
        {
            Marshal.WriteInt32(properties, 0x28, 1); // the precise clock
            // ProcessTrace may buffer more than one interval before delivery.
            // A 5 s flush often exhausted the presenter's 6 s freshness limit.
            Marshal.WriteInt32(properties, 0x44, 1);
            uint status = DxgiEtwCalibrator.StartTraceW(out session, name, properties);
            if (status == AlreadyExists)
            {
                EndSession(0);
                DxgiEtwCalibrator.ZeroMemory(properties, size);
                Marshal.FreeHGlobal(properties);
                properties = DxgiEtwCalibrator.AllocTracePropertiesBuffer(out size);
                Marshal.WriteInt32(properties, 0x28, 1);
                Marshal.WriteInt32(properties, 0x44, 1);
                status = DxgiEtwCalibrator.StartTraceW(out session, name, properties);
            }
            if (status != DxgiEtwCalibrator.ErrorSuccess) { session = 0; return status; }
        }
        finally { Marshal.FreeHGlobal(properties); }

        uint enabled = Enable();
        if (enabled != DxgiEtwCalibrator.ErrorSuccess) return enabled;

        loggerName = Marshal.StringToHGlobalUni(name);
        var log = new DxgiEtwCalibrator.EventTraceLogfileW
        {
            LoggerName = loggerName,
            ProcessTraceMode = DxgiEtwCalibrator.ProcessTraceModeRealTime | DxgiEtwCalibrator.ProcessTraceModeEventRecord,
            BufferCallback = Marshal.GetFunctionPointerForDelegate(onBuffer),
            EventRecordCallback = Marshal.GetFunctionPointerForDelegate(onEvent)
        };
        trace = DxgiEtwCalibrator.OpenTraceW(ref log);
        if (trace == DxgiEtwCalibrator.InvalidProcessTraceHandle) return (uint)Marshal.GetLastWin32Error();
        reader = new Thread(delegate() { DxgiEtwCalibrator.ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero); GC.KeepAlive(this); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "frames" };
        reader.Start();
        return 0;
    }

    // Windows drops the events of other programs and other kinds before they are written, so only about two per frame remain.
    private unsafe uint Enable()
    {
        Guid provider = DxgiEtwCalibrator.DxgiProvider;
        uint game = (uint)pid;
        ushort* kinds = stackalloc ushort[6];
        *(byte*)kinds = 1; // keep the listed ones
        kinds[1] = 4;
        kinds[2] = DxgiEtwCalibrator.DxgiPresentStartEventId; kinds[3] = PresentStop;
        kinds[4] = DxgiEtwCalibrator.DxgiPresentMpoStartEventId; kinds[5] = PresentMpoStop;
        Filter* filters = stackalloc Filter[2];
        filters[0] = new Filter { Data = (ulong)&game, Size = 4, Type = 0x80000004 };
        filters[1] = new Filter { Data = (ulong)kinds, Size = 12, Type = 0x80000200 };
        EnableParameters parameters = new EnableParameters { Version = 2, Filters = (IntPtr)filters, Count = 2 };
        uint status = DxgiEtwCalibrator.EnableTraceEx2(session, ref provider, DxgiEtwCalibrator.EventControlCodeEnableProvider, 5, DxgiEtwCalibrator.DxgiKeywordEvents, 0, 0, (IntPtr)(&parameters));
        // Windows versions without these filters still work: Read checks both again.
        return status == DxgiEtwCalibrator.ErrorSuccess ? status :
            DxgiEtwCalibrator.EnableTraceEx2(session, ref provider, DxgiEtwCalibrator.EventControlCodeEnableProvider, 5, DxgiEtwCalibrator.DxgiKeywordEvents, 0, 0, IntPtr.Zero);
    }

    private unsafe void Read(IntPtr record)
    {
        var header = (DxgiEtwCalibrator.EventHeader*)record;
        if (header->ProcessId != (uint)pid || header->ProviderId != DxgiEtwCalibrator.DxgiProvider) return;
        ushort id = header->EventId;
        Chain chain;
        if (id == PresentStop || id == PresentMpoStop)
        {
            if (!inside.TryGetValue(header->ThreadId, out chain)) return;
            inside.Remove(header->ThreadId);
            chain.Wait[chain.Wait.Count - 1] = Clip(header->TimeStamp - chain.Last);
            return;
        }
        if (id != DxgiEtwCalibrator.DxgiPresentStartEventId && id != DxgiEtwCalibrator.DxgiPresentMpoStartEventId) return;
        // The event carries the swap chain, then the flags. EVENT_RECORD: data length at 0x56, data at 0x60.
        ulong key = 0;
        byte* data = *(byte**)((byte*)record + 0x60);
        if (data != null && *(ushort*)((byte*)record + 0x56) >= 12)
        {
            key = *(ulong*)data;
            if ((*(uint*)(data + 8) & TestPresent) != 0) return;
        }
        long now = header->TimeStamp;
        Presenter.Observe((int)header->ThreadId, now);
        if (!chains.TryGetValue(key, out chain)) chains[key] = chain = new Chain { First = now };
        else chain.Step.Add(Clip(now - chain.Last));
        chain.Last = now;
        // EVENT_RECORD.BufferContext starts at offset 0x50 on x64. Group-local
        // processor numbers are ambiguous across groups, so omit them there.
        int processor = singleGroup ? *((byte*)record + 0x50) : 127;
        if (processor >= 64) processor = 127;
        if (chain.LastTid != 0 && chain.LastTid != header->ThreadId) processor |= 128;
        chain.Cpu.Add((byte)processor);
        chain.LastTid = header->ThreadId;
        chain.Wait.Add(-1);
        inside[header->ThreadId] = chain;
    }

    private static int Clip(long ticks) { return (int)Math.Max(0, Math.Min(Int32.MaxValue, ticks)); }

    private void EndSession(ulong handle)
    {
        int size;
        IntPtr properties = DxgiEtwCalibrator.AllocTracePropertiesBuffer(out size);
        try { DxgiEtwCalibrator.ControlTraceW(handle, handle == 0 ? name : null, properties, DxgiEtwCalibrator.EventTraceControlStop); }
        finally { Marshal.FreeHGlobal(properties); }
    }

    // Ends the recording and returns the frames of the picture the game drew most often, or null when there were none.
    internal FrameLog Stop()
    {
        if (!End()) return null;
        var chain = chains.Values.OrderByDescending(c => c.Step.Count).FirstOrDefault();
        if (chain == null || chain.Step.Count == 0) return null;
        return new FrameLog { Start = DateTime.FromFileTimeUtc(chain.First).ToLocalTime(), Step = chain.Step.ToArray(),
            Wait = chain.Wait.Take(chain.Step.Count).ToArray(), Cpu = chain.Cpu.ToArray(), BindingEvents = Presenter.Events };
    }

    // True when the reader has finished, so its lists may be read.
    private bool End()
    {
        if (ended) return reader == null || !reader.IsAlive;
        ended = true;
        if (session != 0) EndSession(session);
        session = 0;
        // Ending the session makes Windows deliver what is left; the reader then returns by itself.
        bool done = reader == null || reader.Join(4000);
        if (trace != DxgiEtwCalibrator.InvalidProcessTraceHandle) DxgiEtwCalibrator.CloseTrace(trace);
        trace = DxgiEtwCalibrator.InvalidProcessTraceHandle;
        if (!done) done = reader.Join(1500);
        if (done && loggerName != IntPtr.Zero) { Marshal.FreeHGlobal(loggerName); loggerName = IntPtr.Zero; }
        GC.KeepAlive(onBuffer);
        GC.KeepAlive(onEvent);
        return done;
    }

    public void Dispose() { End(); }
}
