using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

// Finds programs by name for the checks that run all the time, also during a match. Process.GetProcessesByName reads
// the details of every program and all its threads on each call; here only the numbers are read, and the names again when a new one appears.
internal static class ProcessTable
{
    internal sealed class Entry
    {
        internal int Id;
        internal string Name;
        // Processor time used so far and the start, in 100 ns.
        internal long Cpu, Started;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool K32EnumProcesses([Out] int[] ids, int bytes, out int used);
    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, IntPtr data, int size, out int needed);
    private const int SystemProcessInformation = 5, TooSmall = unchecked((int)0xC0000004);

    private static readonly object Sync = new object();
    private static Dictionary<int, string> names = new Dictionary<int, string>();
    private static int[] ids = new int[2048];
    // A number freed and used again by a new program leaves the set unchanged, so the names are read again now and then anyway.
    private static DateTime fresh;

    internal static Process[] ByName(string name)
    {
        int[] found;
        lock (Sync)
        {
            int used;
            while (true)
            {
                if (!K32EnumProcesses(ids, ids.Length * 4, out used)) throw new Win32Exception();
                if (used < ids.Length * 4) break;
                ids = new int[ids.Length * 2];
            }
            int count = used / 4, known = 0;
            for (int i = 0; i < count; i++) if (names.ContainsKey(ids[i])) known++;
            // Ended programs are dropped as well, so that a number used again counts as new.
            if (known != count || names.Count != count || DateTime.UtcNow - fresh > TimeSpan.FromSeconds(10)) { names = Snapshot().ToDictionary(e => e.Id, e => e.Name); fresh = DateTime.UtcNow; }
            found = names.Where(n => String.Equals(n.Value, name, StringComparison.OrdinalIgnoreCase)).Select(n => n.Key).ToArray();
        }
        var list = new List<Process>();
        foreach (int id in found)
        {
            try { list.Add(Process.GetProcessById(id)); }
            catch (ArgumentException) { } // ended in the meantime
        }
        return list.ToArray();
    }

    internal static unsafe List<Entry> Snapshot()
    {
        int size = 1 << 20, needed;
        while (true)
        {
            IntPtr data = Marshal.AllocHGlobal(size);
            try
            {
                int status = NtQuerySystemInformation(SystemProcessInformation, data, size, out needed);
                if (status == TooSmall) { size = Math.Max(size * 2, needed + 65536); continue; }
                if (status != 0) throw new Win32Exception("NtQuerySystemInformation 0x" + status.ToString("X8"));
                var list = new List<Entry>();
                for (byte* p = (byte*)data; ; p += *(int*)p)
                {
                    // SYSTEM_PROCESS_INFORMATION, x64.
                    int length = *(ushort*)(p + 0x38) / 2;
                    char* text = *(char**)(p + 0x40);
                    string name = text == null ? "" : new string(text, 0, length);
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                    list.Add(new Entry { Id = (int)*(long*)(p + 0x50), Name = name, Started = *(long*)(p + 0x20), Cpu = *(long*)(p + 0x28) + *(long*)(p + 0x30) });
                    if (*(int*)p == 0) return list;
                }
            }
            finally { Marshal.FreeHGlobal(data); }
        }
    }
}
