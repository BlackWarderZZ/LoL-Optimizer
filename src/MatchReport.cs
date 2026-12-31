using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

// The frame rate of one match over time. Kept as one small JSON file per match; the public names are the names in that file.
// `on` notes which optimisations were active, so matches and replays with and without them can be compared later.
internal sealed class MatchReport
{
    public int format = 2;
    public string id, when, game, map, side, hero;
    public int skin;
    public bool replay;
    // "frames": every frame was recorded. "log": the game's own averages over 10 seconds, all there is without a recording.
    public string source;
    // Seconds of play, seconds per point, and the time of the first point.
    public double length, every, from;
    // Frames per second over the match, over its slowest 1% and 0.1% of frames, and in its slowest and fastest point.
    public double? avg, low1, low01, lowest, highest;
    // Milliseconds: the middle frame, the time of the graphics card per frame, and the wait for a limiter or the graphics card.
    public double? frame, gpu, wait;
    // How much lower the last quarter was than the first, in percent.
    public double? late;
    // Frames that stood out: seconds into the match and length in milliseconds.
    public int? hitches;
    public List<double[]> hitch;
    public int[] presentCpu;
    public int presenterChanges;
    // Seconds from the chart origin, action (0 off, 1 bind, 2 conflict, 3 clear, 4 already bound), requested CPU.
    public List<double[]> bindingEvents;
    // One value per point: frames per second, the longest frame in ms. Null while another window was in front.
    public List<double?> fps, peak, low5;
    // Keep the sample stream opaque to list and history scans. Only an expanded chart parses it.
    public string samples;
    public List<double[]> away;
    // Percent of the play time below 60, 100, 144 and 200 frames per second, and above.
    public List<double> share;
    // The first, middle and last third: average, and 1% low (from the log: the slowest ten seconds).
    public List<double?[]> parts;
    // Delay to the server in milliseconds, one value every ten seconds from `from` on, and lost packets in percent.
    public List<double?> ping;
    public double pingFrom;
    public double? delay, lost;
    // Speed of the watched processor core: seconds into the match and GHz.
    public List<double[]> clock;
    // Other programs and the cores they kept busy on average. The NVIDIA filters, "" for none and null when unknown.
    public List<object[]> load;
    public string filter;
    public Dictionary<string, object> on;
}

internal static class MatchReports
{
    internal const double HitchMs = 16.7;
    private const int Keep = 400;
    // The first moments after the loading screen are not play yet.
    internal const double Settle = 2;

    private static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }; }
    internal static string EncodeSamples(List<MatchActivity> points)
    {
        return points.Count == 0 ? null : Json().Serialize(points);
    }
    private static string Folder(string data) { return Path.Combine(data, "matches"); }

    // `frames` may be null; the report is then made from what the game wrote down itself. Null when the match was too short for either.
    internal static MatchReport Build(MatchLogs.Match match, FrameLog frames)
    {
        var r = new MatchReport
        {
            id = match.Id, when = match.Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), game = match.Version, map = match.Map, side = match.Side, replay = match.Replay,
            gpu = match.Gpu, hero = match.Own == null ? null : match.Own.Champion, skin = match.Own == null ? 0 : match.Own.Skin, away = new List<double[]>()
        };
        double from = (match.PlayFrom ?? 0) + Settle;
        r.length = Math.Max(0, (match.PlayTo ?? Double.PositiveInfinity) - from);
        foreach (var a in match.Away)
            if (a[1] > from && a[0] < from + r.length) r.away.Add(new[] { Math.Max(0, a[0] - from), Math.Min(r.length, a[1] - from) });
        bool made = frames != null && match.LogStart != null && FromFrames(r, frames, (frames.Start - match.LogStart.Value).TotalSeconds - from);
        if (made && frames.BindingEvents != null)
        {
            DateTime zero = match.LogStart.Value.AddSeconds(from);
            r.bindingEvents = frames.BindingEvents.Select(e => new[] {
                Math.Round((e.Item1.ToLocalTime() - zero).TotalSeconds, 3), (double)e.Item2, e.Item3
            }).ToList();
        }
        var stats = Stats(match.Folder);
        if (!made && !FromLog(r, stats)) return null;
        Network(r, stats);
        // A match still running, or one that crashed, has no end in its log.
        foreach (var a in r.away) a[1] = Math.Min(a[1], r.length);
        r.late = Late(r);
        return r;
    }

    private static bool Away(MatchReport r, double from, double to) { return r.away.Any(a => to > a[0] && from < a[1]); }

    // `at` is the time of the first frame, in seconds of play.
    private static bool FromFrames(MatchReport r, FrameLog log, double at)
    {
        if (Double.IsInfinity(r.length)) r.length = Math.Max(0, at + log.Step.Sum(s => (double)s) / 1e7);
        int seconds = (int)Math.Ceiling(r.length);
        if (seconds < 60 || seconds > 4 * 3600) return false;
        var count = new int[seconds];
        var time = new double[seconds];
        var peak = new double[seconds];
        var kept = new List<float>(log.Step.Length);
        var windows = new int[(seconds + 4) / 5];
        var slow = new List<double[]>();
        var cpuCounts = new int[64];
        bool hasCpu = log.Cpu != null && log.Cpu.Length == log.Step.Length + 1;
        int switches = 0;
        double waited = 0, total = 0;
        var parts = new[] { new List<float>(), new List<float>(), new List<float>() };
        var share = new double[Steps.Length + 1];
        for (int i = 0; i < log.Step.Length; i++)
        {
            double step = log.Step[i] / 1e7, end = at + step;
            // The frame rate takes a moment to come back after the window does.
            if (at >= 0 && end < r.length && !r.away.Any(a => end > a[0] - .3 && at < a[1] + 1))
            {
                int s = (int)at;
                count[s]++;
                time[s] += step;
                peak[s] = Math.Max(peak[s], step);
                kept.Add((float)(step * 1000));
                windows[s / 5]++;
                parts[Math.Min(2, (int)(at * 3 / r.length))].Add((float)(step * 1000));
                total += step;
                int wait = log.Wait[i];
                if (wait >= 0 && wait <= log.Step[i]) waited += wait / 1e7;
                int before = hasCpu ? log.Cpu[i] & 127 : 127;
                int after = hasCpu ? log.Cpu[i + 1] & 127 : 127;
                bool changed = hasCpu && (log.Cpu[i + 1] & 128) != 0;
                if (before < 64) cpuCounts[before]++;
                if (changed) switches++;
                if (step * 1000 > HitchMs)
                    slow.Add(new[] { Math.Round(at, 3), Math.Round(step * 1000, 1),
                        wait < 0 || wait > log.Step[i] ? -1 : Math.Round(wait / 1e4, 2),
                        before < 64 ? before : -1, after < 64 ? after : -1, changed ? 1 : 0 });
                // Seconds inside one long frame show that frame.
                for (int k = s + 1; k < (int)end && k < seconds; k++) { count[k]++; time[k] += step; peak[k] = step; }
            }
            at = end;
        }
        // A recording that began late in the match says less than the game's own log.
        if (total < Math.Max(60, (r.length - r.away.Sum(a => Math.Min(a[1], r.length) - a[0])) / 2)) return false;
        r.source = "frames";
        r.presentCpu = cpuCounts.Sum() > 0 ? cpuCounts : null;
        r.presenterChanges = switches;
        r.every = 1;
        r.fps = new List<double?>();
        r.peak = new List<double?>();
        for (int s = 0; s < seconds; s++)
        {
            // Half a second is enough to name a frame rate; less is left out.
            bool known = time[s] >= .5;
            r.fps.Add(known ? Math.Round(count[s] / time[s], 1) : (double?)null);
            r.peak.Add(known ? Math.Round(peak[s] * 1000, 1) : (double?)null);
            if (known) share[Step(count[s] / time[s])]++;
        }
        // Keep chronological order until we have computed each local low from the actual frame intervals.
        r.low5 = new List<double?>();
        int offset = 0;
        foreach (int size in windows)
        {
            int start = r.low5.Count * 5;
            double? low = null;
            if (size >= 100 && start + 5 <= r.length && !Away(r, start - 1, start + 5.3)
                && r.fps.GetRange(start, 5).All(v => v.HasValue))
            {
                var local = kept.GetRange(offset, size);
                local.Sort();
                low = Low(local, 100);
            }
            r.low5.Add(low);
            offset += size;
        }
        kept.Sort();
        r.share = share.Select(n => Math.Round(100 * n / share.Sum(), 1)).ToList();
        r.parts = parts.Select(p =>
        {
            p.Sort();
            return p.Count < 100 ? new double?[] { null, null } : new double?[] { Math.Round(1000.0 * p.Count / p.Sum(v => (double)v), 1), Low(p, 100) };
        }).ToList();
        r.frame = Math.Round(kept[kept.Count / 2], 2);
        r.wait = Math.Round(waited / kept.Count * 1000, 2);
        r.avg = Math.Round(kept.Count / total, 1);
        r.low1 = Low(kept, 100);
        r.low01 = Low(kept, 1000);
        Range(r);
        // At a low frame rate 16.7 ms is nothing unusual, so a hitch also has to be well above the usual frame.
        r.hitch = new List<double[]>();
        double groupStart = -1;
        foreach (var s in slow.Where(s => s[1] > r.frame * 2.5))
        {
            // Several long frames within a second are felt as one.
            if (s[0] - groupStart >= 1)
            {
                groupStart = s[0];
                r.hitch.Add(s);
            }
            else if (s[1] > r.hitch.Last()[1]) r.hitch[r.hitch.Count - 1] = s;
        }
        r.hitches = r.hitch.Count;
        r.hitch = r.hitch.OrderByDescending(s => s[1]).Take(200).OrderBy(s => s[0]).ToList();
        return true;
    }

    // The frame rate over the slowest part of the frames, the usual meaning of "1% low".
    private static double Low(List<float> sorted, int part)
    {
        int n = Math.Max(1, sorted.Count / part);
        double sum = 0;
        for (int i = sorted.Count - n; i < sorted.Count; i++) sum += sorted[i];
        return Math.Round(1000 * n / sum, 1);
    }

    private static readonly double[] Steps = { 60, 100, 144, 200 };
    // A frame limit of 200 gives 199.9, which belongs to 200.
    private static int Step(double fps) { return Steps.Count(s => fps >= s * .98); }

    private static void Range(MatchReport r)
    {
        r.lowest = r.fps.Min();
        r.highest = r.fps.Max();
    }

    private sealed class Row { internal double Time, Ms; internal double? Delay; internal double Lost, Sent; }

    // The game notes its own averages every ten seconds. The first row is the loading screen.
    private static List<Row> Stats(string folder)
    {
        var rows = new List<Row>();
        string file = Directory.GetFiles(folder, "*_netstats.csv").FirstOrDefault();
        if (file == null) return rows;
        try
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                string[] head = (reader.ReadLine() ?? "").Split(',');
                int[] at = new[] { "game.time", "game.frametime_average", "network.rtt_average", "network.packets_lost", "network.packets_sent" }.Select(n => Array.IndexOf(head, n)).ToArray();
                if (at[0] < 0 || at[1] < 0) return rows;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] cells = line.Split(',');
                    var v = at.Select(i =>
                    {
                        double n;
                        return i >= 0 && i < cells.Length && Double.TryParse(cells[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : (double?)null;
                    }).ToArray();
                    if (v[0] > 5 && v[1] > .0005) rows.Add(new Row { Time = v[0].Value, Ms = v[1].Value * 1000, Delay = v[2] > 0 ? v[2] * 1000 : null, Lost = v[3] ?? 0, Sent = v[4] ?? 0 });
                }
            }
        }
        catch (IOException) { rows.Clear(); }
        catch (UnauthorizedAccessException) { rows.Clear(); }
        return rows;
    }

    private static int Slot(List<Row> rows, Row row) { return (int)Math.Round((row.Time - rows[0].Time) / 10); }
    // Each row covers the ten seconds before it. The clock of the match starts with the play.
    private static double First(List<Row> rows) { return Math.Max(0, Math.Round(rows[0].Time - 10 - Settle, 1)); }

    private static void Network(MatchReport r, List<Row> rows)
    {
        var known = rows.Where(x => x.Delay != null).ToList();
        if (r.replay || known.Count < 6) return;
        r.pingFrom = First(rows);
        r.ping = new List<double?>();
        foreach (var row in rows)
        {
            int at = Slot(rows, row);
            while (r.ping.Count < at) r.ping.Add(null);
            if (r.ping.Count == at) r.ping.Add(row.Delay == null ? (double?)null : Math.Round(row.Delay.Value, 1));
        }
        var sorted = known.Select(x => x.Delay.Value).OrderBy(v => v).ToList();
        r.delay = Math.Round(sorted[sorted.Count / 2], 1);
        double sent = rows.Sum(x => x.Sent);
        r.lost = sent > 0 ? Math.Round(100 * rows.Sum(x => x.Lost) / sent, 2) : (double?)null;
    }

    private static bool FromLog(MatchReport r, List<Row> rows)
    {
        if (rows.Count < 6) return false;
        r.source = "log";
        r.every = 10;
        r.from = First(rows);
        if (Double.IsInfinity(r.length) || r.length == 0) r.length = Math.Round(rows.Last().Time, 1);
        r.fps = new List<double?>();
        var seen = new List<double[]>();
        foreach (var row in rows)
        {
            int at = Slot(rows, row);
            while (r.fps.Count < at) r.fps.Add(null);
            if (r.fps.Count > at) continue;
            double start = r.from + at * 10;
            bool shown = !Away(r, start, start + 10);
            r.fps.Add(shown ? Math.Round(1000 / row.Ms, 1) : (double?)null);
            if (shown) seen.Add(new[] { start, row.Ms });
        }
        if (seen.Count < 3) return false;
        r.avg = Math.Round(1000 * seen.Count / seen.Sum(s => s[1]), 1);
        r.share = Enumerable.Range(0, Steps.Length + 1).Select(i => Math.Round(100.0 * seen.Count(s => Step(1000 / s[1]) == i) / seen.Count, 1)).ToList();
        r.parts = Enumerable.Range(0, 3).Select(i => seen.Where(s => Math.Min(2, (int)(s[0] * 3 / Math.Max(1, r.length))) == i).Select(s => s[1]).ToList())
            .Select(p => p.Count == 0 ? new double?[] { null, null } : new double?[] { Math.Round(1000 * p.Count / p.Sum(), 1), Math.Round(1000 / p.Max(), 1) }).ToList();
        Range(r);
        return true;
    }

    private static double? Late(MatchReport r)
    {
        var known = r.fps.Where(f => f != null).Select(f => f.Value).ToList();
        int part = known.Count / 4;
        if (r.length < 480 || part == 0) return null;
        double first = known.Take(part).Average(), last = known.Skip(known.Count - part).Average();
        return Math.Round(100 * (1 - last / first), 0);
    }

    // ---------- files ----------

    internal static void Save(string data, MatchReport r)
    {
        string dir = Folder(data);
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, r.id + ".json"), part = file + ".part";
        File.WriteAllText(part, Json().Serialize(r), new UTF8Encoding(false));
        if (File.Exists(file)) File.Delete(file);
        File.Move(part, file);
        foreach (string old in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Keep)) File.Delete(old);
    }

    private static MatchReport Load(string data, string id)
    {
        string file = Path.Combine(Folder(data), id + ".json");
        try { return File.Exists(file) ? Json().Deserialize<MatchReport>(File.ReadAllText(file)) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        // A damaged file is as good as none: the game's log is used instead.
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    // What was saved when the match ended, otherwise what the game's log still tells. Null for a match without either.
    internal static MatchReport Of(string data, MatchLogs.Match match) { return Load(data, match.Id) ?? Build(match, null); }

    // Only expose comparison fields, never player or client data. Preserve missing values on old reports.
    internal static IEnumerable<object> RecentGraphics(string data)
    {
        if (!Directory.Exists(Folder(data))) yield break;
        foreach (string file in Directory.EnumerateFiles(Folder(data), "*.json").OrderByDescending(p => p,StringComparer.Ordinal).Take(40))
        {
            var r = Load(data, Path.GetFileNameWithoutExtension(file));
            if (r == null || r.replay || r.source != "frames" || !(r.avg > 0) || r.length < 60) continue;
            object driver = null, cap = null, latency = null;
            if (r.on != null)
            {
                r.on.TryGetValue("driver", out driver);
                r.on.TryGetValue("cap", out cap);
                r.on.TryGetValue("latency", out latency);
            }
            yield return new { r.when, r.map, r.length, r.avg, r.low1, r.low01, r.hitches, driver, cap, latency };
        }
    }

    // History is a veto, never a way to select a CPU that failed the live test.
    // Only compare matching game versions, maps, display and performance options.
    internal static void CheckCoreHistory(string data, CoreProbe score, int current, System.Threading.CancellationToken token)
    {
        score.Summary += " · 暂无可比实战";
        if (!Directory.Exists(Folder(data))) return;
        var groups = new Dictionary<string,List<MatchReport>>();
        var json = Json();
        foreach (string path in Directory.EnumerateFiles(Folder(data), "*.json")
            .OrderByDescending(p => p, StringComparer.Ordinal).Take(40))
        {
            token.ThrowIfCancellationRequested();
            var r = Load(data, Path.GetFileNameWithoutExtension(path));
            if (r == null || r.replay || r.source != "frames" || r.length < 480 || !(r.low1 > 0) ||
                !(r.low01 > 0) || !(r.hitches >= 0) || r.on == null || r.presentCpu == null ||
                r.presenterChanges != 0 || String.IsNullOrEmpty(r.map) || String.IsNullOrEmpty(r.game)) continue;
            var on = r.on;
            if (!on.ContainsKey("core") || !(on["core"] is int) || !on.ContainsKey("bound") ||
                !Object.Equals(on["bound"], true) || !on.ContainsKey("maskConflicts") || !Object.Equals(on["maskConflicts"],0)) continue;
            int cpu = (int)on["core"];
            if ((cpu != current && cpu != score.Core) || cpu < 0 || cpu >= r.presentCpu.Length ||
                r.presentCpu[cpu] < 1000 || r.presentCpu[cpu] < .99 * r.presentCpu.Sum(n => (long)n)) continue;
            var keys = new[] { "display", "quality", "cap", "latency", "preload", "boost" };
            if (keys.Any(k => !on.ContainsKey(k) || on[k] == null)) continue;
            object driver;
            on.TryGetValue("driver",out driver);
            object closeLobby;
            on.TryGetValue("closeLobby",out closeLobby);
            string key = json.Serialize(new object[] { r.game, r.map, driver, r.filter, closeLobby, keys.Select(k => on[k]).ToArray() });
            List<MatchReport> set;
            if (!groups.TryGetValue(key, out set)) groups[key] = set = new List<MatchReport>();
            set.Add(r);
        }
        bool compared = false;
        foreach (var set in groups.Values)
        {
            var a = set.Where(r => (int)r.on["core"] == current).Take(3).ToArray();
            var b = set.Where(r => (int)r.on["core"] == score.Core).Take(3).ToArray();
            if (a.Length < 3 || b.Length < 3) continue;
            compared = true;
            Func<MatchReport,double> rate = r => r.hitches.Value * 600.0 / r.length;
            if (b.OrderBy(r => r.low1).ElementAt(1).low1 <= a.OrderBy(r => r.low1).ElementAt(1).low1 ||
                b.OrderBy(r => r.low01).ElementAt(1).low01 < a.OrderBy(r => r.low01).ElementAt(1).low01 ||
                b.Select(rate).OrderBy(x => x).ElementAt(1) > a.Select(rate).OrderBy(x => x).ElementAt(1))
            {
                score.Core = current;
                score.Summary = "实战数据不支持换核，保留当前核心。";
                return;
            }
        }
        if (compared) score.Summary = score.Summary.Replace("暂无可比实战", "实战对照通过");
    }

    // The usual frame rate on the same map: the middle of up to ten other matches. Null with fewer than three.
    // Matches that were called off early never reach the heavy part and would raise it.
    internal static double? Usual(IEnumerable<MatchReport> all, MatchReport r)
    {
        var others = all.Where(o => o != null && o.id != r.id && !o.replay && o.map == r.map && o.length >= 480 && o.avg != null).Take(10).Select(o => o.avg.Value).OrderBy(v => v).ToList();
        return others.Count < 3 ? (double?)null : others[others.Count / 2];
    }
}
