using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Only the fields below cross the WebView boundary. Logs can include account data.
internal sealed class CoachDiagnostics
{
    public bool? components, enabled;
    public string settingsAt, syncAt;
    public readonly List<Attempt> matches = new List<Attempt>(2);
    private DateTime settingsChanged;
    private bool armed;
    private DateTime partyAt, playingAt;
    private int gamePid;

    internal static string LogDirectory
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"LolAICoach\logs"); }
    }

    // Only during startup. A mode preference by itself is never a live game.
    internal static bool Protect(string logs, DateTime launch, int pid)
    {
        var d = new CoachDiagnostics();
        Optional(() => d.Scan(Tail(Path.Combine(logs, "AI_Coach.txt"), 256 * 1024), true));
        if (!d.armed || d.partyAt > launch.AddSeconds(10) || d.partyAt < launch.AddMinutes(-30)) return false;
        if (d.gamePid != 0) return pid == d.gamePid;
        if (d.playingAt != DateTime.MinValue) return Math.Abs((launch - d.playingAt).TotalSeconds) <= 90;
        return d.partyAt >= launch.AddMinutes(-5);
    }

    internal sealed class Attempt
    {
        public string at, requestAt;
        public bool? enabled;
        public bool started, overlayStarted, connected, timedOut, rtss;
        public int shownCards, failedCards;
        internal int pid;
        internal DateTime request, end = DateTime.MaxValue;
        internal bool Includes(DateTime t)
        {
            return requestAt != null && t >= request && t < end && (t - request).TotalSeconds <= 60;
        }
    }

    private const string Stamp = "yyyy-MM-dd HH:mm:ss";
    private const string Settings = "[Electron]Process Settings Data:";
    private const string Party = "[LCU]Entering party,";
    private static readonly Regex HexParty = new Regex(@"\[LCU\]Entering party, queueId:([0-9]+), mapId:12, mode:kiwi\s*$");
    private static readonly Regex Prepare = new Regex(@"\[Overlay\]Prepare overlay sent, gamePid:([0-9]+)\b");
    private static readonly Regex Connecting = new Regex(@"\[GameOverlay\] connecting to game pid ([0-9]+)\b");
    private static string Display(DateTime t) { return t.ToString(Stamp, CultureInfo.InvariantCulture); }

    private static IEnumerable<string> Tail(string file, int bytes)
    {
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bool partial = stream.Length > bytes;
            if (partial) stream.Seek(-bytes, SeekOrigin.End);
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                if (partial) reader.ReadLine();
                string line;
                while ((line = reader.ReadLine()) != null) yield return line;
            }
        }
    }

    private static bool Time(string line, int offset, out DateTime time)
    {
        time = default(DateTime);
        return line.Length >= offset + 19 && DateTime.TryParseExact(line.Substring(offset, 19),
            Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    private static void Optional(Action action)
    {
        try { action(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static CoachDiagnostics Read(string cross, string logs)
    {
        var d = new CoachDiagnostics();
        if (!String.IsNullOrEmpty(cross))
            d.components = File.Exists(Path.Combine(cross, @"coach\coach\LolAICoach.exe")) &&
                File.Exists(Path.Combine(cross, @"coach\agent\AICoachApp.exe")) &&
                File.Exists(Path.Combine(cross, @"coach\aicoach64.dll"));

        Optional(() => d.Scan(Tail(Path.Combine(logs, "AI_Coach.txt"), 1024 * 1024)));
        if (d.settingsAt != null || d.matches.Count > 0) Optional(() => d.Client(Tail(Path.Combine(logs, "coach_client.log"), 128 * 1024)));
        if (d.matches.Exists(m => m.requestAt != null)) Optional(() => d.Overlay(Tail(Path.Combine(logs, "overlay.txt"), 256 * 1024)));
        return d;
    }

    private void Scan(IEnumerable<string> lines, bool sessionOnly = false)
    {
        string check = null, lastSettings = null;
        bool started = false;
        bool? modeEnabled = null;
        Attempt current = null;
        DateTime time, entered = default(DateTime);
        foreach (string line in lines)
        {
            if (line.Length < 24 || line[0] != '[') continue;
            int at = line.IndexOf(Settings, StringComparison.Ordinal);
            if (sessionOnly && at >= 0) continue;
            if (at >= 0 && Time(line, 1, out time))
            {
                string next = line.Substring(at + Settings.Length);
                if (next != lastSettings) settingsChanged = time;
                lastSettings = next;
                settingsAt = Display(time);
                continue;
            }
            bool party = line.Contains(Party);
            if (party || line.Contains("[Game]Finished Running Game Coach") || line.Contains("phase=EndOfGame "))
            {
                if (current != null && Time(line, 1, out time)) current.end = time;
                current = null;
                armed = false;
                gamePid = 0;
                playingAt = DateTime.MinValue;
                check = null;
                started = false;
                modeEnabled = null;
                if (party)
                {
                    var m = HexParty.Match(line);
                    if (m.Success && Time(line, 1, out entered))
                    {
                        partyAt = entered;
                        check = "[App]检查当前模式coach开关,id:" + m.Groups[1].Value + ",enabled:";
                    }
                }
                continue;
            }
            if (check == null) continue;
            if (line.Contains("[App]当前用户未开启coach功能") || line.Contains(check + "false")) modeEnabled = false;
            if (line.Contains(check + "true")) modeEnabled = true;
            if (line.Contains("[Game]Start Running Game Coach")) started = true;
            armed = modeEnabled ?? started;
            if (current == null && line.Contains("[ChampSelect] phase=InProgress ") && Time(line, 1, out time))
            {
                if (time < entered || (time - entered).TotalMinutes > 30) { check = null; armed = false; continue; }
                playingAt = time;
                current = new Attempt { at = Display(time), enabled = modeEnabled, started = started };
                if (matches.Count == 2) matches.RemoveAt(1);
                matches.Insert(0, current);
            }
            if (current == null || !line.Contains("[Overlay]Prepare overlay sent,")) continue;
            int pid;
            if (Int32.TryParse(Prepare.Match(line).Groups[1].Value, out pid) && pid > 0 && Time(line, 1, out time))
            {
                gamePid = current.pid = pid;
                current.request = time;
                current.requestAt = Display(time);
            }
        }
        if (lastSettings == null || lastSettings.Length > 16384) return;
        try
        {
            var json = new JavaScriptSerializer { RecursionLimit = 8 };
            var values = json.Deserialize<Dictionary<string,object>>(lastSettings);
            object value;
            if (values != null && values.TryGetValue("aiCoachKiwiSwitch", out value))
            {
                string flag = Convert.ToString(value, CultureInfo.InvariantCulture);
                if (flag == "0" || flag == "1" || flag == "2") enabled = flag != "0";
            }
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    // A sync message is evidence about saving the page only, never proof of the cloud value.
    private void Client(IEnumerable<string> lines)
    {
        DateTime time, close = default(DateTime);
        Attempt connecting = null, session = null;
        DateTime? recommendation = null;
        DateTime connectingAt = default(DateTime);
        foreach (var line in lines)
        {
            if (!Time(line, 0, out time)) continue;
            if (line.Contains("[GameOverlay] connecting to game pid "))
            {
                int pid;
                session = null;
                recommendation = null;
                connectingAt = time;
                connecting = Int32.TryParse(Connecting.Match(line).Groups[1].Value, out pid)
                    ? matches.Find(m => m.pid == pid && m.Includes(time)) : null;
            }
            if (connecting != null && line.Contains("[Overlay]connect to game success"))
            {
                if (time >= connectingAt && connecting.Includes(time))
                {
                    connecting.connected = true;
                    session = connecting;
                }
                connecting = null;
            }
            // The client's timer may expire just after a short match has ended.
            if (connecting != null && line.Contains("[GameOverlay] connect failed: connect timeout"))
            {
                if (time >= connectingAt && (time - connectingAt).TotalSeconds <= 60)
                    connecting.timedOut = true;
                connecting = null;
            }
            // A successful initial paint can precede a failed first recommendation.
            if (session != null && time >= session.request && time < session.end &&
                (time - session.request).TotalHours < 2 && line.Contains("[tdm]reporting: coach_hextech_"))
            {
                if (line.Contains("coach_hextech_augment_recommend")) recommendation = time;
                else if (recommendation.HasValue && time >= recommendation && (time - recommendation.Value).TotalSeconds <= 5)
                {
                    if (line.Contains("coach_hextech_cards_render_fail")) { session.failedCards++; recommendation = null; }
                    else if (line.Contains("coach_hextech_cards_render_success")) { session.shownCards++; recommendation = null; }
                }
            }
            if (settingsAt == null || time < settingsChanged) continue;
            if (line.Contains("设置页关闭，触发settings同步")) { close = time; syncAt = null; }
            if (line.Contains("退出时settings同步到云端成功") && time >= close && time - close <= TimeSpan.FromSeconds(30))
            {
                syncAt = Display(time);
                close = default(DateTime);
            }
        }
    }

    private void Overlay(IEnumerable<string> lines)
    {
        Attempt active = null;
        foreach (var line in lines)
        {
            DateTime t;
            if (line.Contains("Overlay Started,") && Time(line, 1, out t))
            {
                active = matches.Find(m => m.Includes(t));
                if (active != null) active.overlayStarted = true;
            }
            if (active != null && line.Contains("third-party graphics hook detected: RTSSHooks") &&
                Time(line, 1, out t) && active.Includes(t)) active.rtss = true;
        }
    }
}
