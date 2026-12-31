using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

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
        before = previous = Snapshot();
        previousTime = began;
        string at = "\\Processor Information(0," + core.ToString(CultureInfo.InvariantCulture) + ")\\";
        if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
        if (PdhAddEnglishCounterW(query, at + "% Processor Performance", IntPtr.Zero, out share) != 0 || PdhAddEnglishCounterW(query, at + "Processor Frequency", IntPtr.Zero, out nominal) != 0 || PdhCollectQueryData(query) != 0) { PdhCloseQuery(query); query = IntPtr.Zero; }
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

    private readonly MatchGpu gpu = new MatchGpu();
    private readonly List<KeyValuePair<DateTime, MatchActivity>> activity = new List<KeyValuePair<DateTime, MatchActivity>>();
    private List<ProcessTable.Entry> previous;
    private DateTime previousTime;
    private int pending;
    private bool disposed;

    private static List<ProcessTable.Entry> Snapshot()
    {
        try { return ProcessTable.Snapshot(); }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    // Skip ticks instead of accumulating work if the driver is slow.
    internal void QueueSample(bool includeClock, Action<string> log)
    {
        if (Interlocked.Exchange(ref pending, 1) != 0) return;
        Task.Run(() =>
        {
            try { SampleActivity(includeClock); }
            catch (Exception ex) { log("match sample: " + ex.Message); }
            finally { Interlocked.Exchange(ref pending, 0); }
        });
    }

    internal void SampleActivity(bool includeClock)
    {
        lock (sync)
        {
            if (disposed || activity.Count >= 5760) return;
            if (includeClock) Sample();
            var current = Snapshot();
            var now = DateTime.UtcNow;
            double span = (now - previousTime).TotalSeconds;
            if (previous != null && current != null && span >= .5 && span <= 5)
            {
                var point = MatchActivity.Summarize(MatchActivity.Usage(previous, current, previousTime, now), span);
                gpu.Read(point);
                if ((DateTime.UtcNow - now).TotalSeconds < .5)
                    activity.Add(new KeyValuePair<DateTime, MatchActivity>(now, point));
            }
            previous = current;
            previousTime = now;
        }
    }

    internal List<MatchActivity> Activity(DateTime zero, double length, List<double[]> away)
    {
        var result = new List<MatchActivity>();
        lock (sync)
        {
            foreach (var pair in activity)
            {
                var point = pair.Value;
                point.t = Math.Round((pair.Key.ToLocalTime() - zero).TotalSeconds, 3);
                double start = point.t - point.span;
                if (start >= 0 && point.t <= length && !away.Any(a => point.t > a[0] - .3 && start < a[1] + 1))
                    result.Add(point);
            }
        }
        return result;
    }

    // A game process can still be present at the last snapshot.
    internal List<object[]> Background()
    {
        var current = Snapshot();
        if (before == null || current == null) return null;
        return MatchActivity.Usage(before, current, began, DateTime.UtcNow).Where(p => p.Value >= .005)
            .OrderByDescending(p => p.Value).Select(p => new object[] { p.Key, Math.Round(p.Value, 3) }).ToList();
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            gpu.Dispose();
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

    // Read the active installation only. The preference does not tell us whether the lobby really exited.
    internal static bool? CloseLobby(string game)
    {
        if (String.IsNullOrEmpty(game)) return null;
        try
        {
            string root = Path.GetDirectoryName(game.TrimEnd('\\','/'));
            if (String.IsNullOrEmpty(root)) return null;
            string path = Path.Combine(root, @"LeagueClient\Config\LCULocalPreferences.yaml");
            if (!File.Exists(path)) path = Path.Combine(root, @"Config\LCULocalPreferences.yaml");
            if (!File.Exists(path) || new FileInfo(path).Length > 128 * 1024) return null;
            bool section = false, data = false;
            bool? result = null;
            foreach (string line in ReadShared(path).Split('\n'))
            {
                var value = line.Trim();
                if (value.Length == 0 || value.StartsWith("#")) continue;
                int indent = line.Length - line.TrimStart().Length;
                if (indent == 0) { section = value == "lol-user-experience:"; data = false; }
                else if (indent == 4) data = section && value == "data:";
                else if (data && indent == 8 && value.StartsWith("closeLeagueClientDuringGame:", StringComparison.Ordinal))
                {
                    bool flag;
                    if (result.HasValue || !Boolean.TryParse(value.Substring(value.IndexOf(':') + 1).Trim(), out flag)) return null;
                    result = flag;
                }
            }
            return result;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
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
