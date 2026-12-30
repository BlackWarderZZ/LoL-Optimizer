// Match reports from made-up frames and made-up game logs. Usage: ReportTest.exe <exe>
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class ReportTest
{
    private const BindingFlags B = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static int failed;
    private static Assembly app;
    private static string game, data;

    private static void Check(string name, object expected, object actual)
    {
        bool ok = Equals(expected, actual);
        if (!ok) failed++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : ": expected " + (expected ?? "null") + ", got " + (actual ?? "null")));
    }
    private static void Near(string name, double expected, object actual, double room)
    {
        bool ok = actual != null && Math.Abs(Convert.ToDouble(actual) - expected) <= room;
        if (!ok) failed++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : ": expected about " + expected + ", got " + (actual ?? "null")));
    }

    private static string T(double seconds) { return seconds.ToString("000000.000", CultureInfo.InvariantCulture) + "| ALWAYS| "; }

    // Play runs from 10 s to 612 s after the start of the log; another window is in front from 112 s to 142 s.
    private static string Match(DateTime at, string map, bool finished, double averageMs)
    {
        string dir = Path.Combine(game, @"Logs\GameLogs", at.ToString("yyyy-MM-dd'T'HH-mm-ss"));
        Directory.CreateDirectory(dir);
        var log = new List<string>
        {
            T(0) + "Logging started at " + at.ToString("yyyy-MM-dd'T'HH:mm:ss.fff"), T(.1) + "Build Version: Version 16.24.1.2 (x)", T(.2) + "GameStartInfo GPP match Id = x, mapskin = " + map,
            T(.7) + " ROST| CONNECTION READY | TeamOrder 0) 'Secret Name#1' **LOCAL** - Champion(Ahri) SkinID(0) TeamBuilderRole(NONE) PUUID(secret-id)",
            T(10) + "GAMESTATE_GAMELOOP EndRender & EndFrame", T(112) + "X3D: Focus Lost", T(142) + "X3D: Focus Gained"
        };
        if (finished) log.AddRange(new[] { T(612) + "Switching Game State from GAMESTATE_GAMELOOP to GAMESTATE_PRE_EXIT", T(613) + "Average Frame Time: 5.50 ms", T(613) + "StdDev Frame Time: 1.00 ms", T(613) + "Max Frame Time: 99.0 ms", T(613) + "Ave GPU Frame Time: 1.50 ms", T(613) + "Max GPU Frame Time: 9.00 ms" });
        File.WriteAllLines(Path.Combine(dir, "x_r3dlog.txt"), log);
        File.WriteAllLines(Path.Combine(dir, "x_netstats.csv"), new[] { "game.time,game.frametime_average,network.rtt_average,network.packets_lost,network.packets_sent" }.Concat(
            Enumerable.Range(1, 60).Select(i => (i * 10).ToString() + "," + ((i > 45 ? 2 : 1) * averageMs / 1000).ToString(CultureInfo.InvariantCulture) + (i == 30 ? ",0.090,6,600" : ",0.014,0,600"))));
        return dir;
    }

    private static object Frames(DateTime start, double seconds, Func<double, double> ms)
    {
        var type = app.GetType("FrameLog");
        var step = new List<int>();
        for (double t = 0; t < seconds; ) { double s = ms(t); step.Add((int)(s * 10000)); t += s / 1000; }
        object log = Activator.CreateInstance(type, true);
        type.GetField("Start", B).SetValue(log, start);
        type.GetField("Step", B).SetValue(log, step.ToArray());
        type.GetField("Wait", B).SetValue(log, step.Select(s => 10000).ToArray());
        return log;
    }

    private static object Read(string folder) { return app.GetType("MatchLogs").GetMethod("Of", B).Invoke(null, new object[] { game, folder }); }
    private static object Build(string folder, object frames) { return app.GetType("MatchReports").GetMethod("Build", B).Invoke(null, new[] { Read(folder), frames }); }
    private static object Get(object report, string field) { return report == null ? null : report.GetType().GetField(field).GetValue(report); }
    private static List<double?> List(object report, string field) { return (List<double?>)Get(report, field); }

    private static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "LoL-Report-" + Guid.NewGuid().ToString("N"));
        game = Path.Combine(root, "Game");
        data = Path.Combine(root, "Data");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("LOLOPTIMIZE_DATA", data);
        app = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var day = new DateTime(2026, 1, 2, 10, 0, 0);
        try
        {
            string folder = Match(day, "Bloom", true, 5);
            // Counted from the first frame, 5 s into the log: play starts at 7. Long frames at 57, at 207 and 207.5 (one hitch), and at 120 in another window.
            var marks = new Dictionary<int, double> { { 57000, 60 }, { 207000, 40 }, { 207500, 50 }, { 120000, 500 } };
            var pending = new List<int>(marks.Keys.OrderBy(k => k));
            Func<double, double> course = t => { if (pending.Count != 0 && t * 1000 >= pending[0]) { double v = marks[pending[0]]; pending.RemoveAt(0); return v; } return t < 457 ? 5 : 10; };
            object recorded = Frames(day.AddSeconds(5), 615, course);
            int[] steps = (int[])recorded.GetType().GetField("Step", B).GetValue(recorded);
            int longest = Array.IndexOf(steps, 500000);
            byte[] cpus = Enumerable.Repeat((byte)12, steps.Length + 1).ToArray();
            cpus[longest + 1] = 128 + 14;
            recorded.GetType().GetField("Cpu", B).SetValue(recorded, cpus);
            recorded.GetType().GetField("BindingEvents", B).SetValue(recorded, new List<Tuple<DateTime, int, int>> {
                Tuple.Create(day.AddSeconds(212.5).ToUniversalTime(), 2, 12)
            });
            object r = Build(folder, recorded);
            Check("every frame recorded", "frames", Get(r, "source"));
            Near("length of play", 600, Get(r, "length"), .01);
            Check("a point per second", 600, List(r, "fps").Count);
            Near("frame rate at the start", 200, List(r, "fps")[10], .5);
            Near("five second low, fast section", 200, List(r, "low5")[2], .1);
            Near("five second low, slow section", 100, List(r, "low5")[118], .1);
            Check("five second low excludes away and return", true, List(r, "low5").Skip(20).Take(7).All(v => v == null));
            Check("local low captures isolated stalls", true, List(r, "low5").Take(12).Any(v => v < 150));
            Near("frame rate at the end", 100, List(r, "fps")[590], .5);
            Check("time in another window is left out", true, List(r, "fps").Skip(101).Take(28).All(f => f == null));
            Near("time in another window", 30, ((List<double[]>)Get(r, "away")).Sum(a => a[1] - a[0]), .01);
            Near("middle frame", 5, Get(r, "frame"), .001);
            // 450 s at 200 and 150 s at 100 frames per second, without about 31 s at 200.
            Near("average over all frames", 98800 / 569.0, Get(r, "avg"), .6);
            Near("1% low: the 10 ms frames and the long ones", 98, Get(r, "low1"), 2);
            Near("0.1% low", 1000 * 98 / (95 * 10 + 150.0), Get(r, "low01"), 3);
            Check("hitches: two within a second count once, none from another window", 2, Get(r, "hitches"));
            Near("a hitch keeps its longest frame", 50, ((List<double[]>)Get(r, "hitch"))[1][1], .01);
            Near("merged hitch points to the longest frame", 200.5, ((List<double[]>)Get(r, "hitch"))[1][0], .02);
            var longFrame = ((List<double[]>)Get(r, "hitch"))[1];
            Check("longest frame carries wait, both CPUs and thread switch", true,
                longFrame.Skip(2).SequenceEqual(new double[] { 1, 12, 14, 1 }));
            Check("one changed presenter", 1, Get(r, "presenterChanges"));
            Check("CPU 14 used once", 1, ((int[])Get(r, "presentCpu"))[14]);
            Near("conflict time shares the chart origin", 200.5, ((List<double[]>)Get(r, "bindingEvents"))[0][0], .001);
            Near("time of a hitch", 50, ((List<double[]>)Get(r, "hitch"))[0][0], .05);
            Near("wait inside Present", 1, Get(r, "wait"), .001);
            Near("time of the graphics card", 1.5, Get(r, "gpu"), .001);
            Near("the end is slower than the start", 50, Get(r, "late"), 2);
            var share = (List<double>)Get(r, "share");
            Near("share of time adds up", 100, share.Sum(), .3);
            Check("share of time: only the two ranges that occurred", "0 0 1 0 1", String.Join(" ", share.Select(v => v > 1 ? 1 : 0)));
            var parts = (List<double?[]>)Get(r, "parts");
            Near("first third: average", 200, parts[0][0], 2);
            Near("last third: average of 200 and 100", 125, parts[2][0], 8);
            Near("last third: 1% low", 100, parts[2][1], 1);
            Near("delay to the server", 14, Get(r, "delay"), .01);
            Near("lost packets in percent", 100 * 6 / 36000.0, Get(r, "lost"), .005);
            Near("a moment of high delay", 90, List(r, "ping")[29], .01);
            Check("game version", "16.24.1.2", Get(r, "game"));

            object plain = Build(folder, null);
            Check("without a recording: the game's log", "log", Get(plain, "source"));
            Near("log: frame rate at the start", 200, List(plain, "fps")[3], .1);
            Check("log: no local low", null, Get(plain, "low5"));
            Check("log: no 1% low", null, Get(plain, "low1"));
            Check("log: phases and their slowest ten seconds", "200 200 100", String.Join(" ", new[] { ((List<double?[]>)Get(plain, "parts"))[0][0], ((List<double?[]>)Get(plain, "parts"))[0][1], ((List<double?[]>)Get(plain, "parts"))[2][1] }.Select(v => Math.Round(v.Value))));
            Near("log: delay", 14, Get(plain, "delay"), .01);
            Check("log: no hitches", null, Get(plain, "hitches"));
            Check("log: no invented CPU samples", null, Get(plain, "presentCpu"));
            Check("log: points in another window are left out", true, List(plain, "fps")[10] == null && List(plain, "fps")[11] == null);
            Check("a recording of the last minutes only: the game's log", "log", Get(Build(folder, Frames(day.AddSeconds(450), 160, t => 5)), "source"));
            Check("a recording of a few seconds: the game's log", "log", Get(Build(folder, Frames(day.AddSeconds(12), 20, t => 5)), "source"));
            string crashed = Match(day.AddHours(1), "Bloom", false, 5);
            Near("no end in the log: the recording gives the length", 593, Get(Build(crashed, Frames(day.AddHours(1).AddSeconds(5), 600, t => 5)), "length"), .1);
            string tiny = Path.Combine(game, @"Logs\GameLogs\2026-01-02T12-00-00");
            Directory.CreateDirectory(tiny);
            File.WriteAllText(Path.Combine(tiny, "x_r3dlog.txt"), T(0) + "Logging started at 2026-01-02T12:00:00.000");
            Check("a match without any data: no report", null, Build(tiny, null));

            // What happens after a match, up to the list on the page.
            var page = app.GetType("PreloadWindow");
            var with = new Dictionary<string, object> { { "app", "1.0" }, { "bound", true }, { "core", 14 } };
            page.GetMethods(B).First(m => m.Name == "SaveMatch" && m.GetParameters()[2].ParameterType.Name == "FrameLog").Invoke(null, new object[] { game, day.AddSeconds(-1), Frames(day.AddSeconds(5), 615, t => 5), with, null });
            string file = Path.Combine(data, "matches", "2026-01-02T10-00-00.json");
            string saved = File.Exists(file) ? File.ReadAllText(file) : "";
            Check("saved under the name of the match", true, saved.Length > 1000);
            Check("what was switched on is noted", true, saved.Contains("\"bound\":true") && saved.Contains("\"core\":14"));
            Check("no player name or id is kept", false, saved.Contains("Secret") || saved.Contains("secret"));
            for (int i = 1; i < 5; i++) Match(day.AddDays(-i), "Bloom", true, 5 + i);
            Match(day.AddDays(-9), "Milkshake_SRS", true, 4);
            Func<DateTime, List<Dictionary<string, object>>> list = since => ((IEnumerable)((Dictionary<string, object>)page.GetMethod("ReviewSince", B).Invoke(null, new object[] { game, since }))["matches"]).Cast<Dictionary<string, object>>().ToList();
            var rows = list(DateTime.MaxValue);
            var row = rows.First(x => (string)x["id"] == "2026-01-02T10-00-00");
            Check("list: the saved report is used", "frames", row["source"]);
            Near("list: 1% low", 200, row["low1"], .5);
            Check("list: short curve", true, ((IList)row["spark"]).Count <= 48);
            // The other matches on this map: 5, 6, 7, 8 and 9 ms, of which 25% twice as long.
            Near("list: usual frame rate on this map", 1000 / (7 * 1.263), row["usual"], 2);
            Check("list: too few matches on the other map", null, rows.First(x => (string)x["map"] == "rift")["usual"]);
            Check("list: lowest value", true, row["lowest"] != null);
            var machine = app.GetType("MatchMachine");
            Directory.CreateDirectory(Path.Combine(game, "Config"));
            File.WriteAllText(Path.Combine(game, @"Config\game.cfg"), "[Performance]\r\nShadowQuality=0\r\nEnvironmentQuality=4\r\nEffectsQuality=2\r\nCharacterQuality=3\r\n");
            Check("quality from the game's settings", "4 2 3 0", String.Join(" ", (int[])machine.GetMethod("Quality", B).Invoke(null, new object[] { game })));
            Check("no settings file: unknown", null, machine.GetMethod("Quality", B).Invoke(null, new object[] { root }));
            string overlay = Path.Combine(root, "console.log");
            File.WriteAllLines(overlay, new[] { "2026-01-02 10:00:07.000 INFO  filters applied ", "\t\t\"slotFilters\": \"Sharpen+\",", "\t\t\"newSlotFilters\": \"undefined\",", "}2026-01-02 11:00:07.000 INFO  No filters applied, skipping telemetry ", "2026-01-02 12:00:07.000 INFO  other" });
            Func<int, object> filter = h => machine.GetMethod("Filter", B).Invoke(null, new object[] { overlay, day.AddHours(h), day.AddHours(h).AddMinutes(30) });
            Check("filter of a match", "Sharpen+", filter(0));
            Check("a match without filters", "", filter(1));
            Check("nothing in the log: unknown", null, filter(2));
            var table = app.GetType("ProcessTable").GetMethod("ByName", B);
            var me = System.Diagnostics.Process.GetCurrentProcess();
            Func<string, int> count = n => ((System.Diagnostics.Process[])table.Invoke(null, new object[] { n })).Count(p => p.ProcessName == n);
            Check("finds a program by name", true, count(me.ProcessName) >= 1);
            Check("no such program", 0, count("no such program"));
            int cmds = System.Diagnostics.Process.GetProcessesByName("PING").Length;
            using (var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                Check("finds a program started later", cmds + 1, count("PING"));
                child.Kill();
                child.WaitForExit();
            }
            Check("an ended program is gone", cmds, count("PING"));
            Check("the running match has no report yet", false, list(day.AddHours(2))[0].ContainsKey("fps"));
            File.WriteAllText(file, "{\"id\":");
            Check("a damaged report: the game's log", "log", list(DateTime.MaxValue).First(x => (string)x["id"] == "2026-01-02T10-00-00")["source"]);
            for (int i = 0; i < 410; i++) File.WriteAllText(Path.Combine(data, "matches", "2025-01-01T00-00-" + i.ToString("0000") + ".json"), "{}");
            app.GetType("MatchReports").GetMethod("Save", B).Invoke(null, new object[] { data, r });
            Check("the oldest reports are removed", 400, Directory.GetFiles(Path.Combine(data, "matches")).Length);
            Check("the newest one stays", true, File.Exists(file));
        }
        finally { Directory.Delete(root, true); }
        return failed == 0 ? 0 : 1;
    }
}
