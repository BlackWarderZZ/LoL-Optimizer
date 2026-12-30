using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// What the computer was doing during a match: the speed of one processor core over time and the processor time of other programs.
internal sealed class MatchMachine : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Value value);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct Value { [FieldOffset(0)] internal int Status; [FieldOffset(8)] internal double Number; }
    private const uint AsDouble = 0x200, Above100 = 0x8000;

    private readonly object sync = new object();
    private readonly DateTime began = DateTime.UtcNow;
    private readonly List<ProcessTable.Entry> before;
    private IntPtr query, share, nominal;
    private readonly List<KeyValuePair<DateTime, double>> clock = new List<KeyValuePair<DateTime, double>>();
    // A copy: a sample started by the last tick may still be adding to the list.
    internal List<KeyValuePair<DateTime, double>> Clock { get { lock (sync) return clock.ToList(); } }

    // `core` counts logical processors from 0, within the first group.
    internal MatchMachine(int core)
    {
        before = ProcessTable.Snapshot();
        string at = "\\Processor Information(0," + core.ToString(CultureInfo.InvariantCulture) + ")\\";
        if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
        if (PdhAddEnglishCounterW(query, at + "% Processor Performance", IntPtr.Zero, out share) != 0 || PdhAddEnglishCounterW(query, at + "Processor Frequency", IntPtr.Zero, out nominal) != 0 || PdhCollectQueryData(query) != 0) Dispose();
    }

    // The average speed since the previous call, in GHz. Windows keeps the sums, so nothing is measured in between.
    internal void Sample()
    {
        lock (sync)
        {
            Value percent, mhz;
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return;
            if (PdhGetFormattedCounterValue(share, AsDouble | Above100, IntPtr.Zero, out percent) != 0 || PdhGetFormattedCounterValue(nominal, AsDouble, IntPtr.Zero, out mhz) != 0) return;
            if (percent.Number > 0 && mhz.Number > 0) clock.Add(new KeyValuePair<DateTime, double>(DateTime.Now, Math.Round(percent.Number * mhz.Number / 1e5, 2)));
        }
    }

    // Other programs by the processor time they used, in cores (1 = one core busy all the time). The game has already ended.
    internal List<object[]> Background()
    {
        double elapsed = (DateTime.UtcNow - began).Ticks;
        var old = new Dictionary<int, ProcessTable.Entry>();
        foreach (var e in before) old[e.Id] = e;
        return ProcessTable.Snapshot().Where(e => e.Id != 0).Select(e =>
        {
            ProcessTable.Entry was;
            return new { Name = e.Name.Length == 0 ? "System" : e.Name, Cpu = e.Cpu - (old.TryGetValue(e.Id, out was) && was.Started == e.Started ? was.Cpu : 0) };
        }).GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(g => new { Name = g.Key, Cores = g.Sum(e => e.Cpu) / elapsed }).OrderByDescending(g => g.Cores)
        .Where(g => g.Cores >= .005).Select(g => new object[] { g.Name, Math.Round(g.Cores, 3) }).ToList();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = IntPtr.Zero;
        }
    }

    // ---------- settings of the game and the NVIDIA filter, read after the match ----------

    private static string ReadShared(string file)
    {
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
    }

    // Saved game preferences only. Never infer active presentation mode or driver overrides.
    internal static Dictionary<string,int> VideoSettings(string game)
    {
        var values=new Dictionary<string,int>();
        if(!GameResources.IsGameDirectory(game))return values;
        try
        {
            var path=GameResources.Find(game,@"Config\game.cfg");
            if(new FileInfo(path).Length>1024*1024)return values;
            bool general=false;
            foreach(var line in ReadShared(path).Split('\n'))
            {
                var item=line.Trim();
                if(item.StartsWith("["))general=item.Equals("[General]",StringComparison.OrdinalIgnoreCase);
                if(!general)continue;
                var pair=item.Split('=');
                if(pair.Length!=2)continue;
                string key=pair[0].Trim();
                int n;
                if((key=="WindowMode" || key=="WaitForVerticalSync" || key=="Width" || key=="Height") &&
                    int.TryParse(pair[1],out n))values[key]=n;
            }
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
        return values;
    }

    // Quality of environment, effects, characters and shadows as in the game's settings, 0 to 4. Null when not found.
    internal static int[] Quality(string game)
    {
        try
        {
            string text = ReadShared(GameResources.Find(game, @"Config\game.cfg"));
            var found = new[] { "EnvironmentQuality", "EffectsQuality", "CharacterQuality", "ShadowQuality" }.Select(k => Regex.Match(text, @"^" + k + @"=(\d)\s*$", RegexOptions.Multiline)).ToArray();
            return found.All(m => m.Success) ? found.Select(m => Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray() : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal static string OverlayLog { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"NVIDIA Corporation\NVIDIA Overlay\console.log"); } }

    // Names of the NVIDIA game filters switched on last between two times, "" for none, null when the log does not say.
    internal static string Filter(string log, DateTime from, DateTime to)
    {
        string found = null;
        try
        {
            bool inside = false;
            foreach (string raw in ReadShared(log).Split('\n'))
            {
                string line = raw.TrimStart(' ', '\t', '}');
                DateTime at;
                if (line.Length > 23 && DateTime.TryParseExact(line.Substring(0, 23), "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out at)) inside = at >= from && at <= to;
                if (!inside) continue;
                if (line.Contains("No filters applied")) found = "";
                var names = Regex.Match(line, "^\"slotFilters\": \"([^\"]*)\"");
                if (names.Success) found = names.Groups[1].Value == "undefined" ? "" : names.Groups[1].Value;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return found;
    }
}
