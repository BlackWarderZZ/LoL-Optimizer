using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// Read-only facts for the overview and review pages: primary display mode and r3dlog summaries.
internal static class MatchLogs
{
    internal sealed class Match
    {
        internal DateTime Start;
        // The folder of the match, and its name, which identifies the match.
        internal string Folder;
        internal string Id { get { return Path.GetFileName(Folder); } }
        internal double? Average, Max, Gpu;
        internal int FocusLost;
        internal string Version;
        // When the log began, and the play between the loading screen and the exit, in seconds after that. Away: times in another window.
        internal DateTime? LogStart;
        internal double? PlayFrom, PlayTo;
        internal readonly List<double[]> Away = new List<double[]>();
        // "blue" or "red", "rift" or "aram"; null when the log does not say.
        internal string Side, Map;
        internal bool Replay;
        internal readonly List<Seat> Roster = new List<Seat>();
        internal Seat Own { get { return Roster.FirstOrDefault(s => s.Own); } }
    }

    // One player of a match. Names stay in memory; the page only gets champion, skin, side and role.
    internal sealed class Seat
    {
        internal string Name, Side, Champion, Role;
        internal int Skin;
        internal bool Own;
    }

    // DEVMODEW display fields (Windows x64).
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct Mode
    {
        [FieldOffset(68)] internal ushort Size;
        [FieldOffset(168)] internal uint Bits;
        [FieldOffset(172)] internal uint Width;
        [FieldOffset(176)] internal uint Height;
        [FieldOffset(180)] internal uint Flags;
        [FieldOffset(184)] internal uint Hz;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int index, ref Mode mode);

    // Width, height and refresh rate of the primary display, or null when Windows does not report them.
    internal static int[] Display()
    {
        var mode = new Mode { Size = 220 };
        if (!EnumDisplaySettings(null, -1, ref mode) || mode.Hz <= 1) return null;
        return new[] { (int)mode.Width, (int)mode.Height, (int)mode.Hz };
    }

    // Same resolution, color depth and scan type only. Do not change the display mode.
    internal static int[] DisplayOptions()
    {
        var current = new Mode { Size=220 };
        if (!EnumDisplaySettings(null,-1,ref current) || current.Hz<=1) return null;
        uint highest=current.Hz;
        for(int i=0; i<4096; i++)
        {
            var mode=new Mode { Size=220 };
            if(!EnumDisplaySettings(null,i,ref mode)) break;
            if(mode.Width==current.Width && mode.Height==current.Height && mode.Bits==current.Bits &&
                (mode.Flags & 2)==(current.Flags & 2)) highest=Math.Max(highest,mode.Hz);
        }
        return new[]{(int)current.Width,(int)current.Height,(int)current.Hz,(int)highest};
    }

    internal static List<Match> Recent(string game, int take)
    {
        var list = new List<Match>();
        if (String.IsNullOrWhiteSpace(game)) return list;
        List<string> folders = Folders(game);
        // Keep looking past folders without a log (crashed or replay sessions) until `take` matches are found.
        foreach (string folder in folders)
        {
            if (list.Count >= take) break;
            var match = Read(folder);
            if (match != null) list.Add(match);
        }
        FindOwnSide(list, folders);
        return list;
    }

    // Newest first.
    private static List<string> Folders(string game)
    {
        string dir = GameResources.Find(game, @"Logs\GameLogs");
        DateTime stamp;
        return !Directory.Exists(dir) ? new List<string>() : Directory.GetDirectories(dir)
            .Where(d => DateTime.TryParseExact(Path.GetFileName(d), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
            .OrderByDescending(d => d, StringComparer.Ordinal).ToList();
    }

    // One match by its folder, or null without a readable log.
    internal static Match Of(string game, string folder)
    {
        var match = Directory.Exists(folder) ? Read(folder) : null;
        if (match != null) FindOwnSide(new List<Match> { match }, Folders(game));
        return match;
    }

    // Logs of finished matches do not change, and the list is read again and again while a match loads.
    private static readonly Dictionary<string, Tuple<DateTime, long, Match>> Parsed = new Dictionary<string, Tuple<DateTime, long, Match>>(StringComparer.OrdinalIgnoreCase);

    private static Match Read(string folder)
    {
        string log = Directory.GetFiles(folder, "*_r3dlog.txt").FirstOrDefault();
        if (log == null) return null;
        var info = new FileInfo(log);
        Tuple<DateTime, long, Match> kept;
        lock (Parsed) if (Parsed.TryGetValue(log, out kept) && kept.Item1 == info.LastWriteTimeUtc && kept.Item2 == info.Length) return kept.Item3;
        var match = ReadFresh(folder, log);
        if (match != null) lock (Parsed) { if (Parsed.Count > 80) Parsed.Clear(); Parsed[log] = Tuple.Create(info.LastWriteTimeUtc, info.Length, match); }
        return match;
    }

    private static Match ReadFresh(string folder, string log)
    {
        var match = new Match { Folder = folder, Start = DateTime.ParseExact(Path.GetFileName(folder), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture) };
        try
        {
            using (var file = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    ReadIdentity(line, match);
                    ReadCourse(line, match);
                }
            }
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        return match;
    }

    // Lines start with the seconds since the log began: "000012.191| ALWAYS| ...".
    private static void ReadCourse(string line, Match match)
    {
        double at;
        int bar = line.IndexOf('|');
        if (bar < 1 || !Double.TryParse(line.Substring(0, bar), NumberStyles.Float, CultureInfo.InvariantCulture, out at)) return;
        if (line.Contains("X3D: Focus Lost"))
        {
            match.FocusLost++;
            if (match.Away.Count == 0 || !Double.IsInfinity(match.Away.Last()[1])) match.Away.Add(new[] { at, Double.PositiveInfinity });
        }
        else if (line.Contains("X3D: Focus Gained")) { if (match.Away.Count != 0) match.Away.Last()[1] = at; }
        else if (line.Contains("Max GPU Frame Time:") || line.Contains("StdDev")) return;
        else if (line.Contains("Ave GPU Frame Time:")) match.Gpu = Number(line);
        else if (line.Contains("Average Frame Time:")) match.Average = Number(line);
        else if (line.Contains("Max Frame Time:")) match.Max = Number(line);
        else if (line.Contains("GAMESTATE_GAMELOOP EndRender")) match.PlayFrom = match.PlayFrom ?? at;
        else if (line.Contains("to GAMESTATE_PRE_EXIT") || line.Contains("to GAMESTATE_EXIT")) match.PlayTo = match.PlayTo ?? at;
        else if (line.Contains("Build Version: Version ")) match.Version = line.Substring(line.IndexOf("Version: Version ", StringComparison.Ordinal) + 17).Split(' ')[0];
        else if (line.Contains("Logging started at "))
        {
            DateTime began;
            if (DateTime.TryParse(line.Substring(line.IndexOf(" at ", StringComparison.Ordinal) + 4).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out began)) match.LogStart = began;
        }
    }

    private static readonly Regex Player = new Regex(@"CONNECTION READY \| Team(Order|Chaos) \d+\) '([^']*)'( \*\*LOCAL\*\*)?(?: - Champion\((\w+)\) SkinID\((\d+)\))?.*?(?:TeamBuilderRole\((\w+)\)|$)", RegexOptions.Compiled);
    // The user's own name, seen in a match they played. Replays do not mark it. Kept in memory only.
    private static string ownName;

    internal static void ReadIdentity(string line, Match match)
    {
        if (line.Contains("Replay filepath:")) match.Replay = true;
        int at = line.IndexOf("mapskin = ", StringComparison.Ordinal);
        if (at >= 0)
        {
            // Rift skins end in SRS ("Milkshake_SRS"); the Abyss ones do not ("Bloom").
            string skin = line.Substring(at + 10).Trim();
            if (skin.Length != 0) match.Map = skin.EndsWith("SRS", StringComparison.OrdinalIgnoreCase) || skin.StartsWith("SR", StringComparison.OrdinalIgnoreCase) ? "rift" : "aram";
            return;
        }
        if (line.IndexOf("CONNECTION READY", StringComparison.Ordinal) < 0) return;
        var player = Player.Match(line);
        if (!player.Success) return;
        string side = player.Groups[1].Value == "Order" ? "blue" : "red";
        // Lanes are only assigned on the Rift.
        string role = player.Groups[6].Value;
        int worn;
        Int32.TryParse(player.Groups[5].Value, out worn);
        match.Roster.Add(new Seat { Name = player.Groups[2].Value, Side = side, Champion = player.Groups[4].Value, Skin = worn, Role = role, Own = player.Groups[3].Success });
        if (role.Length != 0 && role != "NONE") match.Map = "rift";
        if (player.Groups[3].Success) { match.Side = side; ownName = player.Groups[2].Value; }
    }

    private static void FindOwnSide(List<Match> matches, IEnumerable<string> older)
    {
        if (!matches.Any(m => m.Side == null && m.Roster.Count != 0)) return;
        if (ownName == null)
            foreach (string folder in older.Take(60))
            {
                try
                {
                    string log = Directory.GetFiles(folder, "*_r3dlog.txt").FirstOrDefault();
                    if (log == null) continue;
                    var match = new Match();
                    using (var file = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(file))
                        for (int i = 0; i < 400; i++)
                        {
                            string line = reader.ReadLine();
                            if (line == null) break;
                            ReadIdentity(line, match);
                        }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (ownName != null) break;
            }
        if (ownName == null) return;
        foreach (var match in matches.Where(m => m.Side == null))
        {
            var seat = match.Roster.FirstOrDefault(p => p.Name == ownName);
            if (seat == null) continue;
            seat.Own = true;
            match.Side = seat.Side;
        }
    }

    private static double? Number(string line)
    {
        string text = line.Split(':').Last().Trim().Split(' ')[0];
        double value;
        return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : (double?)null;
    }
}
