using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

internal static class MatchResources
{
    internal sealed class Result { internal long Bytes; internal int Files, Heroes, Missing, Failed; internal bool HeroPermissionDenied; }
    private static readonly Regex Champion = new Regex(@"Champion\(([A-Za-z0-9_]+)\)", RegexOptions.Compiled);
    private static readonly Regex Launch = new Regex(@"^\s*(\d+\.\d+)\|.*?Launching with queue:.*?""mapId"":(\d+)", RegexOptions.Compiled);

    internal static string[] BaseFiles(string game, MapSelection map, bool shared, bool shaders)
    {
        var files = new List<string>(GameResources.Files(game, map, shared, shaders));
        string final = Path.Combine(game, @"DATA\FINAL");
        string maps = Path.Combine(final, @"Maps\Shipping");
        string locale = ResourceLocale(game);
        if (map != MapSelection.Rift) AddLocalized(files.Add, maps, "Map12", locale);
        if (map != MapSelection.Aram) AddLocalized(files.Add, maps, "Map11", locale);
        files.Add(Path.Combine(final, "Global.wad.client"));
        if (shaders) files.Add(Path.Combine(final, "ShaderCache.dx11.wad.client"));
        return files.ToArray();
    }

    // Same files as above, but for the map the game was launched on (see LaunchedMap); 0 keeps the chosen maps.
    internal static string[] BaseFiles(string game, MapSelection map, bool shared, bool shaders, int launchedMap)
    {
        if (launchedMap <= 0 || !GameResources.IsGameDirectory(game)) return BaseFiles(game, map, shared, shaders);
        string final = Path.Combine(game, @"DATA\FINAL");
        string maps = Path.Combine(final, @"Maps\Shipping");
        var files = new List<string> { MapFile(game, launchedMap) };
        if (shared) files.Add(Path.Combine(maps, "Common.wad.client"));
        if (shaders) files.Add(Path.Combine(final, @"Shaders\Shaders.wad.client"));
        AddLocalized(files.Add, maps, "Map" + launchedMap, ResourceLocale(game));
        files.Add(Path.Combine(final, "Global.wad.client"));
        if (shaders) files.Add(Path.Combine(final, "ShaderCache.dx11.wad.client"));
        return files.ToArray();
    }

    internal static string MapFile(string game, int map)
    {
        return Path.Combine(game, @"DATA\FINAL\Maps\Shipping\Map" + map + ".wad.client");
    }

    internal static string MapName(int map)
    {
        return map == 11 ? "峡谷" : map == 12 ? "大乱斗" : "地图 " + map;
    }

    // The map of the game being started, from the client's own log. When it starts the game the client writes
    // "Launching with queue: {...}" with the queue's map, 3–8 s before the game's log appears (all 43 launches in
    // the local logs, at most 65 KB written in the 15 s after one; replays write no such line). Only the number is
    // read. 0 when the newest client log has no launch from 120 s before to 10 s after the game process started.
    internal static int LaunchedMap(string game, DateTime processStart)
    {
        string full = Path.GetFullPath(game), root = Path.GetDirectoryName(full);
        string newestLog = null;
        DateTime newestStart = DateTime.MinValue;
        foreach (string folder in new[] { Path.Combine(full, @"Logs\LeagueClient Logs"), root == null ? null : Path.Combine(root, @"Logs\LeagueClient Logs") })
        {
            string[] logs;
            try
            {
                if (folder == null || !Directory.Exists(folder)) continue;
                logs = Directory.GetFiles(folder, "*_LeagueClient.log");
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (string log in logs)
            {
                DateTime began;
                string name = Path.GetFileName(log);
                if (name.Length < 19 || !DateTime.TryParseExact(name.Substring(0, 19), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out began)) continue;
                if (began > processStart.AddSeconds(10) || began <= newestStart) continue;
                newestLog = log; newestStart = began;
            }
        }
        if (newestLog == null) return 0;
        int map = 0;
        foreach (string line in Tail(newestLog, 512 * 1024))
        {
            if (line.IndexOf("Launching with queue:", StringComparison.Ordinal) < 0) continue;
            var launch = Launch.Match(line);
            double seconds;
            int id;
            if (!launch.Success || !Double.TryParse(launch.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds) ||
                !Int32.TryParse(launch.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out id)) continue;
            DateTime at = newestStart.AddSeconds(seconds);
            if (at >= processStart.AddSeconds(-120) && at <= processStart.AddSeconds(10)) map = id;
        }
        return map;
    }

    private static string[] Tail(string path, int bytes)
    {
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > bytes) file.Position = file.Length - bytes;
                using (var reader = new StreamReader(file)) return reader.ReadToEnd().Split('\n');
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new string[0];
    }

    internal static string ResourceLocale(string game)
    {
        string root = Path.GetDirectoryName(Path.GetFullPath(game));
        if (String.IsNullOrEmpty(root)) return null;
        string maps = Path.Combine(game, @"DATA\FINAL\Maps\Shipping");
        var candidates = new List<string>();
        foreach (string config in new[] {
            Path.Combine(root, @"Config\LeagueClientSettings.yaml"),
            Path.Combine(root, @"LeagueClient\Config\LeagueClientSettings.yaml") })
        {
            try
            {
                if (!File.Exists(config)) continue;
                foreach (string line in File.ReadLines(config))
                {
                    var locale = Regex.Match(line, @"^\s*locale:\s*[""']?([a-z]{2}_[A-Z]{2})\b");
                    if (locale.Success) candidates.Add(locale.Groups[1].Value);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        candidates.Add(Directory.Exists(Path.Combine(root,"TCLS")) ? "zh_CN" : "en_US");
        candidates.Add("en_US");
        candidates.Add("zh_CN");
        foreach (string locale in candidates)
        {
            if (File.Exists(Path.Combine(maps,"Map11."+locale+".wad.client")) ||
                File.Exists(Path.Combine(maps,"Map12."+locale+".wad.client"))) return locale;
        }
        return null;
    }

    private static void AddLocalized(Action<string> add, string directory, string name, string locale)
    {
        if (locale == null) return;
        string path = Path.Combine(directory, name + "." + locale + ".wad.client");
        if (File.Exists(path)) add(path);
    }

    internal static int FindCurrentProcess(string game)
    {
        string expected = Path.GetFullPath(Path.Combine(game, GameResources.Executable));
        int found = 0;
        Win32Exception denied = null;
        foreach (var process in ProcessTable.ByName(GameResources.ProcessName))
        {
            using (process)
            {
                try
                {
                    var info = ProcessInspector.Read(process.Id);
                    if (info.Running && String.Equals(Path.GetFullPath(info.Path), expected, StringComparison.OrdinalIgnoreCase))
                    {
                        if (found != 0) return 0;
                        found = process.Id;
                    }
                }
                catch (Win32Exception ex) { if (ex.NativeErrorCode == 5) denied = ex; }
                catch (InvalidOperationException) { }
            }
        }
        if (found == 0 && denied != null) throw denied;
        return found;
    }

    internal static string ProcessKey(int pid, string game)
    {
        try
        {
            using (var p = Process.GetProcessById(pid))
            {
                var info = ProcessInspector.Read(p.Id);
                if (!info.Running || !String.Equals(Path.GetFullPath(info.Path), Path.GetFullPath(Path.Combine(game, GameResources.Executable)), StringComparison.OrdinalIgnoreCase)) return "";
                return p.Id + ":" + info.StartedUtc.Ticks;
            }
        }
        catch (ArgumentException) { return ""; }
        catch (InvalidOperationException) { return ""; }
        catch (Win32Exception ex) { if (ex.NativeErrorCode == 5) throw; return ""; }
    }

    internal static Result Run(string game, string[] baseFiles, int pid, CancellationToken cancel, bool protect, Action<string,int> progress)
    {
        var result = new Result();
        var processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var champions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        DateTime start = DateTime.MaxValue, startUtc = DateTime.MinValue;
        string selectedLog = null;
        var roster = new RosterReader();
        string locale = pid == 0 ? null : ResourceLocale(game);
        var rosterClock = Stopwatch.StartNew();
        long lastCheck = -1000, lastNewHero = 0;
        if (pid != 0)
        {
            try
            {
                using (Process process = Process.GetProcessById(pid))
                {
                    var info = ProcessInspector.Read(process.Id);
                    if (!info.Running || !String.Equals(Path.GetFullPath(info.Path), Path.GetFullPath(Path.Combine(game, GameResources.Executable)), StringComparison.OrdinalIgnoreCase)) pid = 0;
                    else { startUtc = info.StartedUtc; start = startUtc.ToLocalTime(); }
                }
            }
            catch (Win32Exception ex) { result.HeroPermissionDenied = ex.NativeErrorCode == 5; pid = 0; }
            catch (ArgumentException) { pid = 0; }
            catch (InvalidOperationException) { pid = 0; }
        }
        // One percentage for the whole run. It used to be per file, so the bar, the home page's fog and the stop
        // button's ring went back to 0 for every one of the 20 to 30 files. Before the hero list is known (about 2 s
        // in) ten heroes are assumed to be about 1 GB; the value never goes down, and stays below 100 until the end.
        long planned = 0;
        var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Action<string> plan = delegate(string path) { if (counted.Add(path)) planned += SizeOf(path); };
        foreach (string path in baseFiles) plan(path);
        int shown = 0;
        Func<int> percent = delegate
        {
            long expected = planned + (pid != 0 && champions.Count == 0 ? HeroGuess : 0);
            int value = expected <= 0 ? 99 : (int)Math.Min(99, result.Bytes * 100 / expected);
            if (value > shown) shown = value;
            return shown;
        };
        Action<string> queue = delegate(string path) { pending.Enqueue(path); plan(path); };
        Action poll = delegate
        {
            if (pid == 0 || rosterClock.ElapsedMilliseconds - lastCheck < 200) return;
            lastCheck = rosterClock.ElapsedMilliseconds;
            if (selectedLog == null) selectedLog = FindLog(game, start);
            if (selectedLog == null) return;
            foreach (string name in roster.Read(selectedLog))
            {
                if (!champions.Add(name)) continue;
                lastNewHero = rosterClock.ElapsedMilliseconds;
                string folder = Path.Combine(game, @"DATA\FINAL\Champions");
                string pack = ChampionPack(folder, name);
                queue(Path.Combine(folder, pack + ".wad.client"));
                AddLocalized(queue, folder, pack, locale);
            }
            result.Heroes = champions.Count;
        };
        Action drain = null;
        Action<string, bool> prefetch = delegate(string path, bool hero)
        {
            cancel.ThrowIfCancellationRequested();
            if (!processed.Add(path)) return;
            if (!File.Exists(path)) { result.Missing++; return; }
            long submitted = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    CachePreloader.Run(new[] { path }, cancel, protect, (name, done, total) =>
                    {
                        result.Bytes += done - submitted;
                        submitted = done;
                        if (!hero) { poll(); drain(); }
                        progress((hero ? "英雄资源 · " : "地图及共用 · ") + name, percent());
                    });
                    result.Files++;
                    return;
                }
                catch (IOException ex)
                {
                    // Retry a temporary sharing/lock violation once, never replay completed chunks.
                    int code = ex.HResult & 65535;
                    if (attempt != 0 || submitted != 0 || (code != 32 && code != 33)) break;
                    if (cancel.WaitHandle.WaitOne(300)) cancel.ThrowIfCancellationRequested();
                }
                catch (UnauthorizedAccessException) { break; }
                catch (Win32Exception) { break; }
            }
            result.Failed++;
        };
        drain = delegate
        {
            while (pending.Count != 0) prefetch(pending.Dequeue(), true);
        };
        foreach (string path in baseFiles)
        {
            cancel.ThrowIfCancellationRequested();
            poll(); drain();
            prefetch(path, false);
        }
        if (pid != 0)
        {
            while (rosterClock.ElapsedMilliseconds < 120000)
            {
                cancel.ThrowIfCancellationRequested();
                poll(); drain();
                if (champions.Count > 0 && rosterClock.ElapsedMilliseconds - lastNewHero >= 3000) break;
                try { var current = ProcessInspector.Read(pid); if (!current.Running || current.StartedUtc != startUtc) break; }
                catch (ArgumentException) { break; }
                catch (InvalidOperationException) { break; }
                catch (Win32Exception) { break; }
                progress("等待本局英雄名单…", percent());
                cancel.WaitHandle.WaitOne(200);
            }
        }
        return result;
    }

    private const long HeroGuess = 1L << 30;

    private static long SizeOf(string path)
    {
        try { var file = new FileInfo(path); return file.Exists ? file.Length : 0; }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
        catch (ArgumentException) { return 0; }
    }

    // Some modes rename champions ("Jade_Irelia" in the custom classic Rift on map 453) without shipping a pack of
    // that name; Ruby_ and Strawberry_ packs exist only as ja_JP / ko_KR voice files. Use the champion's own pack then,
    // instead of counting it as missing.
    internal static string ChampionPack(string folder, string name)
    {
        if (File.Exists(Path.Combine(folder, name + ".wad.client"))) return name;
        int cut = name.LastIndexOf('_');
        string plain = cut > 0 && cut < name.Length - 1 ? name.Substring(cut + 1) : null;
        return plain != null && File.Exists(Path.Combine(folder, plain + ".wad.client")) ? plain : name;
    }

    // Log folders are named after the moment the game started logging, and the folder keeps every match ever played:
    // with 3,196 of them, listing all took 3–5 ms, and this runs several times a second while a game loads (preload,
    // thread binding). Ask Windows only for the hours from the process start until now (0.02 ms), and remember the answer.
    private static readonly Dictionary<string, string> FoundLogs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal static string FindLog(string game, DateTime processStart)
    {
        string folder = GameResources.Find(game, @"Logs\GameLogs");
        if (!Directory.Exists(folder)) return null;
        string key = folder + "|" + processStart.Ticks.ToString(CultureInfo.InvariantCulture), kept;
        lock (FoundLogs) if (FoundLogs.TryGetValue(key, out kept) && File.Exists(kept)) return kept;
        DateTime from = processStart.AddSeconds(-2), to = DateTime.Now.AddSeconds(2);
        var candidates = new List<string>();
        if (to >= from && (to - from).TotalHours < 6)
        {
            for (var hour = new DateTime(from.Year, from.Month, from.Day, from.Hour, 0, 0); hour <= to; hour = hour.AddHours(1))
                candidates.AddRange(Directory.GetDirectories(folder, hour.ToString("yyyy-MM-dd'T'HH", CultureInfo.InvariantCulture) + "*"));
        }
        else candidates.AddRange(Directory.GetDirectories(folder));
        string chosen = null;
        DateTime chosenTime = DateTime.MaxValue;
        foreach (string dir in candidates)
        {
            DateTime stamp;
            if (!DateTime.TryParseExact(Path.GetFileName(dir), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp)) continue;
            if (stamp < processStart.AddSeconds(-2) || stamp > DateTime.Now.AddSeconds(2) || stamp >= chosenTime) continue;
            string[] files = Directory.GetFiles(dir, "*_r3dlog.txt");
            if (files.Length != 1) continue;
            chosen = files[0]; chosenTime = stamp;
        }
        if (chosen != null) lock (FoundLogs) { if (FoundLogs.Count > 32) FoundLogs.Clear(); FoundLogs[key] = chosen; }
        return chosen;
    }

    internal sealed class RosterReader
    {
        private long offset;
        private string remainder = "";
        internal IEnumerable<string> Read(string path)
        {
            var names = new List<string>();
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (file.Length < offset) { offset = 0; remainder = ""; }
                    file.Position = offset;
                    if (file.Length == offset) return names;
                    using (var reader = new StreamReader(file))
                    {
                        string text = remainder + reader.ReadToEnd();
                        offset = file.Position;
                        int end = text.LastIndexOf('\n') + 1;
                        remainder = text.Substring(end);
                        foreach (string line in text.Substring(0, end).Split('\n'))
                        {
                            if (line.IndexOf("ROST| CONNECTION READY", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            foreach (Match match in Champion.Matches(line)) names.Add(match.Groups[1].Value);
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return names;
        }
    }
}
