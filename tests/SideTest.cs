// Side and map detection from match logs, on made-up logs. Usage: SideTest.exe <exe>
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

internal static class SideTest
{
    private const BindingFlags B = BindingFlags.Static | BindingFlags.NonPublic;
    private static int failed;
    private static void Check(string name, object expected, object actual)
    {
        bool ok = Equals(expected, actual);
        if (!ok) failed++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : ": expected " + (expected ?? "null") + ", got " + (actual ?? "null")));
    }

    private static void Log(string game, DateTime at, params string[] lines)
    {
        string dir = Path.Combine(game, @"Logs\GameLogs", at.ToString("yyyy-MM-dd'T'HH-mm-ss"));
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "x_r3dlog.txt"), lines);
    }

    private static string Row(string team, string name, bool local, string role)
    {
        return "000000.7| ALWAYS|  ROST| CONNECTION READY | Team" + team + " 0) '" + name + "'" + (local ? " **LOCAL**" : "") + " - Champion(Ahri) SkinID(0) TeamBuilderRole(" + role + ") PUUID()";
    }

    private static int Main(string[] args)
    {
        var page = Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("PreloadWindow");
        var review = page.GetMethod("ReviewSince", B);
        string game = Path.Combine(Path.GetTempPath(), "LoL-Side-" + Guid.NewGuid().ToString("N"));
        var day = new DateTime(2026, 1, 2, 10, 0, 0);
        const string skin = "000000.7| ALWAYS| GameStartInfo GPP match Id = x, mapskin = ";
        Log(game, day, skin + "Milkshake_SRS", Row("Order", "Other#1", false, "TOP"), Row("Chaos", "Me#1", true, "MIDDLE"));
        Log(game, day.AddHours(1), "000000.1| ALWAYS|   CFG| Replay filepath: x.rofl", skin + "Bloom", Row("Order", "Me#1", false, "NONE"), Row("Chaos", "Other#1", false, "NONE"));
        Log(game, day.AddHours(2), skin + "Bloom", Row("Order", "Other#1", false, "NONE"), Row("Chaos", "Other#2", false, "NONE"));
        Log(game, day.AddHours(3), "000000.1| ALWAYS| Logging started");
        try
        {
            Func<DateTime, Dictionary<string, object>> read = since => (Dictionary<string, object>)review.Invoke(null, new object[] { game, since });
            var now = read(day.AddHours(3));
            var list = new List<Dictionary<string, object>>();
            foreach (object m in (IEnumerable)now["matches"]) list.Add((Dictionary<string, object>)m);
            Check("own match on the Rift: side", "red", list[3]["side"]);
            Check("own match on the Rift: map", "rift", list[3]["map"]);
            Check("replay: side found by name", "blue", list[2]["side"]);
            Check("replay: Howling Abyss", "aram", list[2]["map"]);
            Check("someone else's replay: no side", null, list[1]["side"]);
            Check("log without a roster yet: no side", null, list[0]["side"]);
            Check("log without a roster yet: no map", null, list[0]["map"]);
            Check("folder created after the process start is the running match", true, now["live"]);
            Check("older folder is not the running match", false, read(day.AddHours(4))["live"]);
            Check("nothing running", false, read(DateTime.MaxValue)["live"]);
        }
        finally { Directory.Delete(game, true); }
        return failed == 0 ? 0 : 1;
    }
}
