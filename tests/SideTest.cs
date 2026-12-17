// Side, map and champion detection from match logs, and portraits from client packages, on made-up files. Usage: SideTest.exe <exe>
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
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

    // A client package, version 3, holding the given files unpacked.
    private static void Package(MethodInfo hash, string path, Dictionary<string, byte[]> files, byte kind)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var rows = files.Select(f => new { Key = (ulong)hash.Invoke(null, new object[] { "plugins/rcp-be-lol-game-data/global/default/" + f.Key }), f.Value }).OrderBy(f => f.Key).ToList();
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write(new byte[] { (byte)'R', (byte)'W', 3, 4 });
            w.Write(new byte[264]);
            w.Write((uint)rows.Count);
            uint at = 272 + 32 * (uint)rows.Count;
            foreach (var r in rows) { w.Write(r.Key); w.Write(at); w.Write((uint)r.Value.Length); w.Write((uint)r.Value.Length); w.Write(kind); w.Write(new byte[11]); at += (uint)r.Value.Length; }
            foreach (var r in rows) w.Write(r.Value);
        }
    }

    private static byte[] Picture(Color c)
    {
        using (var b = new Bitmap(64, 64)) using (var g = Graphics.FromImage(b)) using (var s = new MemoryStream()) { g.Clear(c); b.Save(s, ImageFormat.Png); return s.ToArray(); }
    }

    // Name of the main colour of a portrait, or null when there is none.
    private static string Shade(object portrait)
    {
        if (portrait == null) return null;
        using (var b = new Bitmap(new MemoryStream(Convert.FromBase64String(((string)portrait).Split(',')[1])))) { var c = b.GetPixel(b.Width / 2, b.Height / 2); return c.R > 200 ? "red" : c.G > 200 ? "green" : c.B > 200 ? "blue" : "other"; }
    }

    private static string Row(string team, string name, bool local, string role)
    {
        return "000000.7| ALWAYS|  ROST| CONNECTION READY | Team" + team + " 0) '" + name + "'" + (local ? " **LOCAL**" : "") + " - Champion(Ahri) SkinID(0) TeamBuilderRole(" + role + ") PUUID()";
    }

    private static int Main(string[] args)
    {
        var page = Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("PreloadWindow");
        var review = page.GetMethod("ReviewSince", B);
        string root = Path.Combine(Path.GetTempPath(), "LoL-Side-" + Guid.NewGuid().ToString("N")), game = Path.Combine(root, "Game");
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

            Func<Dictionary<string, object>, List<Dictionary<string, object>>> heroes = m => m.ContainsKey("heroes") ? ((IEnumerable)m["heroes"]).Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
            Check("match without a roster yet: no champions", 0, heroes(now).Count);
            var idle = heroes(read(DateTime.MaxValue));
            Check("no match: only the own champion of the last match", 1, idle.Count);
            Check("champion and side", "Ahri blue", idle[0]["id"] + " " + idle[0]["side"]);
            Check("champion name", "阿狸|Ahri|アーリ", String.Join("|", (string[])idle[0]["names"]));
            Log(game, day.AddHours(5), skin + "Milkshake_SRS", Row("Order", "Other#1", false, "TOP"), Row("Chaos", "Me#1", true, "MIDDLE"));
            var live = heroes(read(day.AddHours(5)));
            Check("running match: everyone", 2, live.Count);
            Check("running match: own one and lane", "False TOP, True MIDDLE", String.Join(", ", live.Select(h => h["own"] + " " + h["role"])));
            Check("no client files: no portrait", null, live[1]["art"]);

            var art = Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("ChampionArt");
            var hash = art.GetMethod("Hash", B);
            var portrait = art.GetMethod("Portrait", B);
            Func<string, string, int, string> shade = (g, id, worn) => Shade(portrait.Invoke(null, new object[] { g, id, worn }));
            Check("hash of an empty path", 0xEF46DB3751D8E999UL, hash.Invoke(null, new object[] { "" }));
            string tile = "assets/characters/ahri/skins/{0}/images/ahri_splash_tile_{1}.jpg";
            var files = new Dictionary<string, byte[]> { { "v1/champion-icons/103.png", Picture(Color.Red) }, { String.Format(tile, "base", 0), Picture(Color.Lime) }, { String.Format(tile, "skin07", 7), Picture(Color.Blue) } };
            foreach (string layout in new[] { @"LeagueClient\Plugins", "Plugins" })
            {
                string g = Path.Combine(root, layout.Length.ToString(), "Game");
                Package(hash, Path.Combine(Path.GetDirectoryName(g), layout, @"rcp-be-lol-game-data\default-assets.wad"), files, 0);
                Check(layout + ": face", "red", shade(g, "Ahri", -1));
                Check(layout + ": skin", "blue", shade(g, "Ahri", 7));
                Check(layout + ": unknown skin falls back to the base one", "green", shade(g, "Ahri", 99));
                Check(layout + ": unknown champion", null, shade(g, "Nobody", 0));
                Check(layout + ": odd name", null, shade(g, @"..\Ahri", 0));
            }
            string packed = Path.Combine(root, "packed", "Game"), broken = Path.Combine(root, "broken", "Game"), odd = Path.Combine(root, "odd", "Game");
            Package(hash, Path.Combine(root, @"packed\Plugins\rcp-be-lol-game-data\default-assets.wad"), files, 3);
            Check("compressed picture is skipped", null, shade(packed, "Ahri", 7));
            Package(hash, Path.Combine(root, @"odd\Plugins\rcp-be-lol-game-data\default-assets.wad"), files.ToDictionary(f => f.Key, f => new byte[] { 1, 2, 3 }), 0);
            Check("damaged picture is skipped", null, shade(odd, "Ahri", 7));
            string cut = Path.Combine(root, @"broken\Plugins\rcp-be-lol-game-data\default-assets.wad");
            Package(hash, cut, files, 0);
            using (var f = File.OpenWrite(cut)) f.SetLength(300);
            Check("package cut short is skipped", null, shade(broken, "Ahri", 7));
        }
        finally { Directory.Delete(root, true); }
        return failed == 0 ? 0 : 1;
    }
}
