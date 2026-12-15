using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// Read-only facts for the overview and review pages: primary display mode and r3dlog summaries.
internal static class MatchLogs
{
    internal sealed class Match
    {
        internal DateTime Start;
        internal double? Average, Max;
        internal int FocusLost;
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
        var folders = Directory.GetDirectories(dir)
            .Where(d => DateTime.TryParseExact(Path.GetFileName(d), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp))
            .OrderByDescending(d => d, StringComparer.Ordinal);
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
        return list;
    }

    private static double? Number(string line)
    {
        string text = line.Split(':').Last().Trim().Split(' ')[0];
        double value;
        return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : (double?)null;
    }
}
