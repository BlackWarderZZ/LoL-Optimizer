using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

// Only the fields below cross the WebView boundary. Logs can include account data.
internal sealed class CoachDiagnostics
{
    public bool? components, enabled;
    public string settingsAt, syncAt, matchAt, match, requestAt;
    public bool overlayStarted;

    private const string Stamp = "yyyy-MM-dd HH:mm:ss";
    private const string Settings = "[Electron]Process Settings Data:";
    private const string Party = "[LCU]Entering party,";
    private const string HexParty = "[LCU]Entering party, queueId:2400, mapId:12, mode:kiwi";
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
        if (d.settingsAt != null) Optional(() => d.Sync(Tail(Path.Combine(logs, "coach_client.log"), 128 * 1024)));
        if (d.requestAt != null) Optional(() => d.Overlay(Tail(Path.Combine(logs, "overlay.txt"), 256 * 1024)));
        return d;
    }

    private void Scan(IEnumerable<string> lines)
    {
        bool hex = false, inGame = false, started = false, off = false;
        string lastSettings = null;
        DateTime time, entered = default(DateTime);
        foreach (string line in lines)
        {
            if (line.Length < 24 || line[0] != '[') continue;
            int at = line.IndexOf(Settings, StringComparison.Ordinal);
            if (at >= 0 && Time(line, 1, out time))
            {
                settingsAt = Display(time);
                lastSettings = line.Substring(at + Settings.Length);
                continue;
            }
            if (line.Contains(Party))
            {
                hex = line.EndsWith(HexParty, StringComparison.Ordinal) && Time(line, 1, out entered);
                inGame = started = off = false;
                continue;
            }
            if (!hex) continue;
            if (line.Contains("[App]当前用户未开启coach功能") || line.Contains("[App]检查当前模式coach开关,id:2400,enabled:false")) off = true;
            if (line.Contains("[Game]Start Running Game Coach")) { started = true; off = false; }
            if (line.Contains("[ChampSelect] phase=InProgress ") && !inGame && Time(line, 1, out time))
            {
                if (time < entered || (time - entered).TotalMinutes > 30) { hex = false; continue; }
                inGame = true;
                matchAt = Display(time);
                match = off ? "off" : started ? "started" : "unknown";
            }
            if (inGame && line.Contains("[Overlay]Prepare overlay sent,") && Time(line, 1, out time))
            {
                requestAt = Display(time);
                match = "requested";
            }
            if (line.Contains("[Game]Finished Running Game Coach") || line.Contains("phase=EndOfGame ")) hex = false;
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
                if (flag == "0" || flag == "1") enabled = flag == "1";
            }
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
    }

    // A sync message is evidence about saving the page only, never proof of the cloud value.
    private void Sync(IEnumerable<string> lines)
    {
        DateTime time, close = default(DateTime);
        foreach (var line in lines)
        {
            if (!Time(line, 0, out time) || String.CompareOrdinal(Display(time), settingsAt) < 0) continue;
            if (line.Contains("设置页关闭，触发settings同步")) { close = time; syncAt = null; }
            if (line.Contains("退出时settings同步到云端成功") && time >= close && time - close <= TimeSpan.FromSeconds(30))
                syncAt = Display(time);
        }
    }

    private void Overlay(IEnumerable<string> lines)
    {
        DateTime request = DateTime.ParseExact(requestAt, Stamp, CultureInfo.InvariantCulture);
        foreach (var line in lines)
        {
            DateTime t;
            if (line.Contains("Overlay Started,") && Time(line, 1, out t) && t >= request && (t - request).TotalSeconds <= 60)
            {
                overlayStarted = true;
                return;
            }
        }
    }
}
