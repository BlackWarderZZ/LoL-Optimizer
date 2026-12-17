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
        internal double? Average, Max;
        internal int FocusLost;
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
        [FieldOffset(172)] internal uint Width;
        [FieldOffset(176)] internal uint Height;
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

    internal static List<Match> Recent(string game, int take)
    {
        var list = new List<Match>();
        if (String.IsNullOrWhiteSpace(game)) return list;
        string dir = Path.Combine(game, @"Logs\GameLogs");
        if (!Directory.Exists(dir)) return list;
        DateTime stamp;
        List<string> folders = Directory.GetDirectories(dir)
            .Where(d => DateTime.TryParseExact(Path.GetFileName(d), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
            .OrderByDescending(d => d, StringComparer.Ordinal).ToList();
        // Keep looking past folders without a log (crashed or replay sessions) until `take` matches are found.
        foreach (string folder in folders)
        {
            if (list.Count >= take) break;
            string log = Directory.GetFiles(folder, "*_r3dlog.txt").FirstOrDefault();
            if (log == null) continue;
            var match = new Match { Start = DateTime.ParseExact(Path.GetFileName(folder), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture) };
            try
            {
                using (var file = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        ReadIdentity(line, match);
                        if (line.Contains("X3D: Focus Lost")) match.FocusLost++;
                        if (line.Contains("Average Frame Time:")) match.Average = Number(line);
                        if (line.Contains("Max Frame Time:")) match.Max = Number(line);
                    }
                }
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            list.Add(match);
        }
        FindOwnSide(list, folders);
        return list;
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
