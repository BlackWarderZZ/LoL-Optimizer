using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.IO.Compression;
using System.Security.Cryptography;

class Checks
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentThread();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GetThreadInformation(IntPtr thread, int informationClass, out int information, int size);
    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    static extern int NtQueryInformationThread(IntPtr thread, int informationClass, out int information, int size, IntPtr returned);

    // Memory priority (1 very low .. 5 normal) and I/O priority (0 very low, 1 low, 2 normal) of the calling thread.
    static int[] ThreadPriorities()
    {
        int memory, io;
        GetThreadInformation(GetCurrentThread(), 0, out memory, 4);
        NtQueryInformationThread(GetCurrentThread(), 22, out io, 4, IntPtr.Zero);
        return new[] { memory, io };
    }

    static void Check(bool x, string name)
    {
        if (!x)
            throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static void CheckCoach(string dir)
    {
        var d = CoachDiagnostics.Read(null, dir);
        Check(d.enabled == null && d.matches.Count == 0 && d.components == null, "no CN logs or installation stays unknown");
        string main = Path.Combine(dir, "AI_Coach.txt"), overlay = Path.Combine(dir, "overlay.txt");
        string settings = "[2026-12-30 22:18:01.000] [Electron]Process Settings Data:";
        string history = "[2026-12-25 20:03:30.000] [LCU]Entering party, queueId:2400, mapId:12, mode:kiwi\n" +
            "[2026-12-25 20:03:31.000] [Game]Start Running Game Coach\n" +
            "[2026-12-25 20:04:52.000] [ChampSelect] phase=InProgress timer=\n" +
            "[2026-12-25 20:05:01.000] [Overlay]Prepare overlay sent, gamePid:1\n";
        File.WriteAllText(main, history);
        File.WriteAllText(overlay, "[2026-12-25 20:06:02.000] Overlay Started, Version:1\n");
        d = CoachDiagnostics.Read(dir, dir);
        Check(d.components == false && d.matches[0].requestAt != null && !d.matches[0].overlayStarted, "late overlay and incomplete files do not prove startup");
        File.AppendAllText(overlay, "[2026-12-25 20:05:06.000] Overlay Started, Version:1\n");
        File.AppendAllText(main,
            "[2026-12-30 22:17:00.000] [LCU]Entering party, queueId:2400, mapId:12, mode:kiwi\n" +
            "[2026-12-30 22:17:01.000] [App]当前用户未开启coach功能\n" +
            "[2026-12-30 22:17:31.000] [ChampSelect] phase=InProgress timer=\n" +
            "[2026-12-30 22:17:32.000] [LCU]Entering party, queueId:3100, mapId:12, mode:default\n" +
            "[2026-12-30 22:17:33.000] [ChampSelect] phase=InProgress timer=\n" +
            "[2026-12-30 22:17:34.000] [Overlay]Prepare overlay sent, gamePid:2\n" +
            settings + "{\"aiCoachKiwiSwitch\":\"1\",\"aiCoachSwitch\":\"0\",\"other\":\"TestSecret\"}\n");
        File.WriteAllText(Path.Combine(dir, "coach_client.log"),
            "2026-12-30 22:18:03 [Page]设置页关闭，触发settings同步\n2026-12-30 22:18:04 [User]退出时settings同步到云端成功\n");
        d = CoachDiagnostics.Read(null, dir);
        Check(d.enabled == true && d.syncAt != null && d.matches[0].enabled == false && d.matches[0].at == "2026-12-30 22:17:31",
            "new settings separate from previous match and other queues");
        Check(d.matches[0].requestAt == null && d.matches[1].overlayStarted && d.matches[1].requestAt == "2026-12-25 20:05:01", "overlay paired only to its own request");
        Check(!new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d).Contains("TestSecret"), "no raw coach data in web payload");
        File.AppendAllText(main, settings.Replace("22:18:01", "22:19:00") + "{\"aiCoachKiwiSwitch\":\"0\",\"aiCoachSwitch\":1}\n");
        d = CoachDiagnostics.Read(null,dir);
        Check(d.enabled == false && d.syncAt == null, "per-mode switch off and stale sync ignored");
        string kiwi = settings.Replace("22:18:01","22:20:00")+"{\"aiCoachKiwiSwitch\":\"2\"}\n";
        File.AppendAllText(main, kiwi + kiwi.Replace("22:20:00","22:20:09") +
            "[2026-12-30 22:20:09.000] [LCU]Entering party, queueId:3270, mapId:12, mode:kiwi\n" +
            "[2026-12-30 22:20:09.100] [App]检查当前模式coach开关,id:3270,enabled:true\n" +
            "[2026-12-30 22:20:10.000] [ChampSelect] phase=InProgress timer=\n" +
            "[2026-12-30 22:20:11.000] [Overlay]Prepare overlay sent, gamePid:43212\n" +
            "[2026-12-30 22:20:21.000] [Game]Finished Running Game Coach\n");
        string client = Path.Combine(dir, "coach_client.log");
        File.AppendAllText(client, "2026-12-30 22:20:01 [Page]设置页关闭，触发settings同步\n" +
            "2026-12-30 22:20:02 [User]退出时settings同步到云端成功\n" +
            "2026-12-30 22:20:11 [GameOverlay] connecting to game pid 432123\n" +
            "2026-12-30 22:20:12 [Overlay]connect to game success\n");
        File.AppendAllText(overlay, "[2026-12-30 22:20:23.000] Overlay Started, Version:1\n");
        d = CoachDiagnostics.Read(null,dir);
        Check(d.enabled == true && d.syncAt == "2026-12-30 22:20:02", "kiwi 2 enabled and repeated read retains page sync");
        Check(d.matches.Count == 2 && d.matches[0].enabled == true && d.matches[0].requestAt == "2026-12-30 22:20:11" &&
            !d.matches[0].connected && !d.matches[0].overlayStarted, "3270 request excludes different PID and post-match startup");
        File.AppendAllText(client, "2026-12-30 22:20:13 [GameOverlay] connecting to game pid 43212\n" +
            "2026-12-30 22:20:14 [Overlay]connect to game success\n");
        File.AppendAllText(overlay, "[2026-12-30 22:20:14.000] Overlay Started, Version:1\n" +
            "[2026-12-30 22:20:14.001] third-party graphics hook detected: RTSSHooks64.dll\n");
        d = CoachDiagnostics.Read(null,dir);
        Check(d.matches[0].connected && d.matches[0].rtss && !d.matches[1].rtss &&
            !new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d).Contains("43212"), "match-specific connection and RTSS warning, no PID in payload");
        File.WriteAllText(client, "2026-12-30 22:20:11 [GameOverlay] connecting to game pid 43212\n" +
            "2026-12-30 22:20:41 [GameOverlay] connect failed: connect timeout after 30000ms\n");
        d = CoachDiagnostics.Read(null, dir);
        Check(d.matches[0].timedOut && !d.matches[0].connected && !d.matches[1].timedOut,
            "explicit timeout after match exit belongs to the pending connection");
        File.AppendAllText(main, settings+"{\"aiCoachKiwiSwitch\":\"9\"}\n");
        Check(CoachDiagnostics.Read(null,dir).enabled == null, "unrecognized tri-state value is never guessed");
        File.AppendAllText(main, settings+"{broken\n");
        Check(CoachDiagnostics.Read(null,dir).enabled == null, "truncated settings remain unknown");
        string active = "[2027-01-01 01:26:31.000] [LCU]Entering party, queueId:3270, mapId:12, mode:kiwi\n" +
            "[2027-01-01 01:26:32.000] [App]检查当前模式coach开关,id:3270,enabled:true\n" +
            "[2027-01-01 01:26:32.000] [Game]Start Running Game Coach\n";
        var launch = new DateTime(2027,1,1,1,27,12);
        File.WriteAllText(main, active);
        Check(CoachDiagnostics.Protect(dir, launch, 305), "coach armed before loading blocks match work");
        Check(!CoachDiagnostics.Protect(dir, launch.AddMinutes(-4),305) && !CoachDiagnostics.Protect(dir, launch.AddMinutes(8),305),
            "unrelated game outside the armed window is left alone");
        File.AppendAllText(main, "[2027-01-01 01:27:08.000] [ChampSelect] phase=InProgress timer=\n" +
            "[2027-01-01 01:27:18.000] [Overlay]Prepare overlay sent, gamePid:305\n");
        Check(CoachDiagnostics.Protect(dir, launch, 305) && !CoachDiagnostics.Protect(dir, launch, 306),
            "coach protection follows game identity");
        Check(!CoachDiagnostics.Protect(dir, launch.AddHours(1),305), "old session cannot claim recycled PID");
        File.WriteAllText(client, "2027-01-01 01:27:18 [GameOverlay] connecting to game pid 305\n" +
            "2027-01-01 01:27:23 [Overlay]connect to game success\n" +
            "2027-01-01 01:27:23 [tdm]reporting: coach_hextech_cards_render_success\n" +
            "2027-01-01 01:27:26 [tdm]reporting: coach_hextech_augment_recommend\n" +
            "2027-01-01 01:27:26 [tdm]reporting: coach_hextech_cards_render_fail\n");
        d = CoachDiagnostics.Read(null, dir);
        Check(d.matches[0].connected && d.matches[0].failedCards == 1 && d.matches[0].shownCards == 0,
            "successful startup cannot mask failed recommendation");
        File.AppendAllText(client, "2027-01-01 01:27:30 [tdm]reporting: coach_hextech_augment_recommend\n" +
            "2027-01-01 01:27:31 [tdm]reporting: coach_hextech_cards_render_success\n");
        File.AppendAllText(main, "[2027-01-01 01:27:43.000] [Game]Finished Running Game Coach\n");
        File.AppendAllText(client, "2027-01-01 01:27:44 [tdm]reporting: coach_hextech_augment_recommend\n" +
            "2027-01-01 01:27:44 [tdm]reporting: coach_hextech_cards_render_fail\n");
        d = CoachDiagnostics.Read(null, dir);
        Check(d.matches[0].shownCards == 1 && d.matches[0].failedCards == 1 && !CoachDiagnostics.Protect(dir, launch,305),
            "cards and compatibility stop at game end");
        File.WriteAllText(main, active.Replace("enabled:true","enabled:false").Replace("[Game]Start Running Game Coach",""));
        Check(!CoachDiagnostics.Protect(dir,launch,305), "disabled coach preserves regular optimizer");
        File.WriteAllText(main, active + "[2027-01-01 01:27:01.000] [LCU]Entering party, queueId:420, mapId:11, mode:classic\n");
        Check(!CoachDiagnostics.Protect(dir,launch,305), "a later party clears the previous coach session");
        File.WriteAllText(main, active.Replace("mode:kiwi","mode:default"));
        Check(!CoachDiagnostics.Protect(dir,launch,305), "non-kiwi queue preserves regular optimizer");
        foreach (string name in new[] { main, overlay, Path.Combine(dir, "coach_client.log") }) File.Delete(name);
    }

    static void CheckActivity()
    {
        var start = DateTime.UtcNow;
        long stamp = start.ToFileTimeUtc();
        Func<int,string,long,long,ProcessTable.Entry> item = (id,name,cpu,born) =>
            new ProcessTable.Entry { Id = id, Name = name, Cpu = cpu, Started = stamp + born };
        var before = new[] { item(15,"LeagueClient",10000000,-1), item(19,"old",80000000,-1) };
        var after = new[] { item(0,"Idle",80000000,0), item(11,"League of Legends",60000000,0),
            item(13,"LOL-OPTIMIZE",2000000,0), item(15,"LeagueClient",15000000,-1),
            item(17,"LeagueClientUxRender",5000000,1), item(19,"leagueclientuxrender",10000000,1),
            item(21,"NoBaseline",400000000,-1), item(23,"Tool",2500000,1) };
        var usage = MatchActivity.Usage(before, after, start, start.AddSeconds(2));
        var row = MatchActivity.Summarize(usage, 2);
        Check(usage.Count == 3 && row.background == 1.12, "background excludes game, optimizer, idle and missing baseline");
        Check(row.lobby == 1 && row.cores == .75 && row.top == "LeagueClientUxRender", "lobby, grouped processes and reused PID");
        Check(row.watts == null && row.mhz == null && row.util == null && row.temp == null, "missing GPU metrics remain unknown");
        var encoded = MatchReports.EncodeSamples(new System.Collections.Generic.List<MatchActivity> { row });
        var decoded = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<MatchActivity[]>(encoded);
        Check(decoded.Length == 1 && decoded[0].top == row.top && decoded[0].watts == null, "chart samples round trip independently of list summaries");
        Check(MatchActivity.Usage(before, after, start, start).Count == 0, "invalid sample interval");
    }

    [STAThread]
    static void Main(string[] args)
    {
        CheckActivity();
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(path);
        CheckCoach(path);
        string fakeGame = Path.Combine(path, "Game"), config = Path.Combine(path, @"LeagueClient\Config");
        Directory.CreateDirectory(config);
        string prefs = Path.Combine(config,"LCULocalPreferences.yaml");
        const string key = "lol-user-experience:\n    data:\n        closeLeagueClientDuringGame: ";
        File.WriteAllText(prefs, key + "true");
        Check(MatchMachine.CloseLobby(fakeGame) == true, "CN lobby preference on");
        File.WriteAllText(prefs, key + "false");
        Check(MatchMachine.CloseLobby(fakeGame) == false, "CN lobby preference off");
        File.WriteAllText(prefs, key + "auto");
        Check(MatchMachine.CloseLobby(fakeGame) == null, "unsupported lobby preference remains unknown");
        File.Delete(prefs);
        Directory.Delete(config);
        Directory.Delete(Path.GetDirectoryName(config));
        string p = path + "\\settings.ini";
        var a = new AffinityPreferences(p)
        {
            Automatic = false,
            Guard = false,
            Shared = false,
            Heroes = false,
            Shaders = false,
            Map = 1
        };
        a.Save(true, 2, true, "C:\\game");
        var b = new AffinityPreferences(p);
        b.Load();
        Check(b.Core == 2 && b.Enabled && b.BoostPriority && !b.Guard && !b.Automatic && !b.Shared && !b.Shaders && !b.Heroes && b.Map == 1, "persist");
        var clients = new ActiveClients { Games = new string[0], Lobbies = new[] { @"C:\CN\Game" } };
        Check(clients.Target(true) == @"C:\CN\Game" && clients.Target(false) == null, "follow one newly detected lobby; keep stable manual selection");
        clients.Lobbies = new[] { @"C:\CN\Game", @"C:\Riot\Game" };
        Check(clients.Target(true) == null, "two lobbies keep current selection");
        clients.Games = new[] { @"C:\Riot\Game" };
        Check(clients.Target(false) == @"C:\Riot\Game", "actual game wins when both lobbies are open");
        clients.Games = clients.Lobbies;
        Check(clients.Target(true) == null, "ambiguous games keep current selection");
        Check(OemPower.PortableChassis(new ushort[]{10})==true && OemPower.PortableChassis(new ushort[]{31})==true &&
            OemPower.PortableChassis(new ushort[]{3})==false && OemPower.PortableChassis(new ushort[]{2})==null, "Windows chassis classification");
        Check(SystemTweaks.Flip(SystemTweaks.Flip("~ HIGHDPIAWARE")) == "~ HIGHDPIAWARE" && SystemTweaks.Flip(SystemTweaks.Flip(null)) == "", "compat roundtrip");
        Check(MemoryGuard.Low(32000000000, 2000000000) && !MemoryGuard.Low(32000000000, 5000000000), "guard");
        var r = new MatchResources.RosterReader();
        File.WriteAllText(p, "ROST| CONNECTION READY Champion(Ab");
        Check(!r.Read(p).Any(), "partial");
        File.AppendAllText(p, "c) Champion(Def)\n");
        Check(r.Read(p).Count() == 2 && !r.Read(p).Any(), "incremental");
        File.WriteAllText(p, "ROST| CONNECTION READY Champion(X)\n");
        Check(r.Read(p).Single() == "X", "truncate");
        var result = MatchResources.Run(path, new[] { p, p, p + ".missing" }, 0, CancellationToken.None, false, (x, y) =>
        {
        });
        Check(result.Files == 1 && result.Bytes == new FileInfo(p).Length && result.Missing == 1, "prefetch + dedup");
        string launchGame = Path.Combine(path, "launch", "Game");
        string shipping = Path.Combine(launchGame, @"DATA\FINAL\Maps\Shipping");
        string clientLogs = Path.Combine(launchGame, @"Logs\LeagueClient Logs");
        Directory.CreateDirectory(shipping);
        Directory.CreateDirectory(clientLogs);
        File.WriteAllText(Path.Combine(launchGame, "League of Legends.exe"), "");
        foreach (string pack in new[] { "Map11", "Map11.zh_CN", "Map12", "Map453", "Map453.zh_CN", "Common" }) File.WriteAllText(Path.Combine(shipping, pack + ".wad.client"), "x");
        File.WriteAllText(Path.Combine(launchGame, @"DATA\FINAL\Global.wad.client"), "x");
        var clientStart = new DateTime(2026, 12, 19, 22, 54, 45);
        File.WriteAllText(Path.Combine(clientLogs, "2026-12-19T22-54-45_792_LeagueClient.log"),
            "000100.000| ALWAYS|        rcp-be-lol-gameflow| Launching with queue: {\"gameMode\":\"KIWI\",\"id\":2400,\"mapId\":12}\r\n" +
            "000440.000| ALWAYS|        rcp-be-lol-gameflow| UpdateQueueData: {\"mapId\":11}\r\n" +
            "000445.562| ALWAYS|        rcp-be-lol-gameflow| Launching with queue: {\"gameMode\":\"JADE\",\"id\":3140,\"mapId\":453}\r\n");
        File.WriteAllText(Path.Combine(clientLogs, "2026-12-18T10-00-00_1_LeagueClient.log"), "000010.000| ALWAYS| x| Launching with queue: {\"mapId\":11}\r\n");
        Check(MatchResources.LaunchedMap(launchGame, clientStart.AddSeconds(449)) == 453, "map of the launched game from the client log");
        Check(MatchResources.LaunchedMap(launchGame, clientStart.AddSeconds(104)) == 12, "an earlier game finds its own launch");
        Check(MatchResources.LaunchedMap(launchGame, clientStart.AddSeconds(1000)) == 0, "no launch close enough: map unknown");
        string followed = String.Join(",", MatchResources.BaseFiles(launchGame, MapSelection.Aram, true, false, 453).Select(Path.GetFileName));
        Check(followed == "Map453.wad.client,Common.wad.client,Map453.zh_CN.wad.client,Global.wad.client", "preload follows the launched map (" + followed + ")");
        Check(Path.GetFileName(MatchResources.BaseFiles(launchGame, MapSelection.Aram, true, false, 0)[0]) == "Map12.wad.client", "unknown map keeps the chosen one");
        Check(GameResources.Find(launchGame, @"Logs\LeagueClient Logs") == clientLogs, "国服 layout: logs inside the game folder");
        Directory.Delete(Path.Combine(path, "launch"), true);

        // Riot's international layout: logs and settings one level above Game (League of Legends\Logs, \Config).
        string riotRoot = Path.Combine(path, "riot-install", "League of Legends");
        string riotGame = Path.Combine(riotRoot, "Game");
        string riotMaps = Path.Combine(riotGame, @"DATA\FINAL\Maps\Shipping");
        string riotLogs = Path.Combine(riotRoot, @"Logs\GameLogs");
        string riotMatch = Path.Combine(riotLogs, "2026-12-19T23-26-47");
        Directory.CreateDirectory(riotMaps);
        Directory.CreateDirectory(riotMatch);
        Directory.CreateDirectory(Path.Combine(riotRoot, @"Logs\LeagueClient Logs"));
        Directory.CreateDirectory(Path.Combine(riotRoot, "Config"));
        File.WriteAllText(Path.Combine(riotGame, "League of Legends.exe"), "");
        foreach (string pack in new[] { "Map11", "Map11.en_GB", "Map11.en_US", "Map12", "Common" }) File.WriteAllText(Path.Combine(riotMaps, pack + ".wad.client"), "x");
        File.WriteAllText(Path.Combine(riotGame, @"DATA\FINAL\Global.wad.client"), "x");
        File.WriteAllText(Path.Combine(riotRoot, @"Config\LeagueClientSettings.yaml"), "install:\r\n    globals:\r\n        locale: \"en_GB\"\r\n");
        File.WriteAllText(Path.Combine(riotRoot, @"Config\game.cfg"), "[Performance]\r\nEnvironmentQuality=4\r\nEffectsQuality=3\r\nCharacterQuality=2\r\nShadowQuality=1\r\n");
        File.WriteAllText(Path.Combine(riotMatch, "2026-12-19T23-26-47_r3dlog.txt"),
            "000002.000| ALWAYS| ROST| CONNECTION READY | TeamOrder 1) 'Someone' **LOCAL** - Champion(Ahri) SkinID(0) TeamBuilderRole(MIDDLE)\r\n");
        File.WriteAllText(Path.Combine(riotRoot, @"Logs\LeagueClient Logs\2026-12-19T22-54-45_1_LeagueClient.log"),
            "001918.518| ALWAYS|        rcp-be-lol-gameflow| Launching with queue: {\"gameMode\":\"CLASSIC\",\"id\":420,\"mapId\":11}\r\n");
        var riotStart = new DateTime(2026, 12, 19, 23, 26, 46);
        Check(GameResources.Find(riotGame, @"Logs\GameLogs") == riotLogs, "Riot layout: game logs beside the game folder");
        Check(MatchResources.FindLog(riotGame, riotStart) == Path.Combine(riotMatch, "2026-12-19T23-26-47_r3dlog.txt"), "Riot layout: this match's log for the hero list");
        Check(MatchLogs.Recent(riotGame, 5).Count == 1, "Riot layout: match history");
        Check(MatchResources.LaunchedMap(riotGame, riotStart) == 11, "Riot layout: launched map from the client log");
        Check(MatchResources.ResourceLocale(riotGame) == "en_GB", "Riot layout: language from LeagueClientSettings.yaml");
        string riotFiles = String.Join(",", MatchResources.BaseFiles(riotGame, MapSelection.Aram, true, false, 11).Select(Path.GetFileName));
        Check(riotFiles == "Map11.wad.client,Common.wad.client,Map11.en_GB.wad.client,Global.wad.client", "Riot layout: preload files (" + riotFiles + ")");
        int[] riotQuality = MatchMachine.Quality(riotGame);
        Check(riotQuality != null && String.Join(",", riotQuality) == "4,3,2,1", "Riot layout: graphics settings from Config\\game.cfg");
        DateTime justStarted = DateTime.Now.AddSeconds(-1);
        string newMatch = Path.Combine(riotLogs, justStarted.AddSeconds(1).ToString("yyyy-MM-dd'T'HH-mm-ss"));
        Directory.CreateDirectory(newMatch);
        File.WriteAllText(Path.Combine(newMatch, Path.GetFileName(newMatch) + "_r3dlog.txt"), "");
        Check(MatchResources.FindLog(riotGame, justStarted) == Path.Combine(newMatch, Path.GetFileName(newMatch) + "_r3dlog.txt") &&
            MatchResources.FindLog(riotGame, justStarted) == Path.Combine(newMatch, Path.GetFileName(newMatch) + "_r3dlog.txt"), "log of a game that just started, looked up by its hour, twice");
        string packs = Path.Combine(riotGame, @"DATA\FINAL\Champions");
        Directory.CreateDirectory(packs);
        File.WriteAllText(Path.Combine(packs, "Irelia.wad.client"), "x");
        Check(MatchResources.ChampionPack(packs, "Jade_Irelia") == "Irelia" && MatchResources.ChampionPack(packs, "Irelia") == "Irelia" &&
            MatchResources.ChampionPack(packs, "Nope_Zed") == "Nope_Zed", "renamed champions use their own pack");
        Directory.Delete(Path.Combine(path, "riot-install"), true);
        string packA = Path.Combine(path, "pack-a.wad.client"), packB = Path.Combine(path, "pack-b.wad.client");
        File.WriteAllBytes(packA, new byte[3 << 20]);
        File.WriteAllBytes(packB, new byte[1 << 20]);
        var steps = new System.Collections.Generic.List<int>();
        var whole = MatchResources.Run(path, new[] { packA, packB }, 0, CancellationToken.None, false, (x, y) => steps.Add(y));
        bool rising = steps.Count >= 4 && steps.Zip(steps.Skip(1), (a1, b1) => b1 >= a1).All(ok => ok);
        Check(whole.Files == 2 && rising && steps.Max() == 99, "one rising percentage for the whole preload (" + String.Join(",", steps) + ")");
        File.Delete(packA); File.Delete(packB);
        int[] during = null;
        CachePreloader.Run(new[] { p }, CancellationToken.None, false, (x, y, z) => { if (during == null) during = ThreadPriorities(); });
        int[] after = ThreadPriorities();
        Check(during != null && during[0] == 5 && during[1] == 0, "preload reads at very low I/O priority and keeps normal memory priority (" + (during == null ? "none" : during[0] + "/" + during[1]) + ")");
        Check(after[0] == 5 && after[1] == 2, "preload gives the thread back at normal priorities (" + after[0] + "/" + after[1] + ")");
        var locked = File.Open(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = new Thread(() =>
        {
            Thread.Sleep(120);
            locked.Dispose();
        });
        release.Start();
        Check(MatchResources.Run(path, new[] { p }, 0, CancellationToken.None, false, (x, y) =>
        {
        }).Files == 1, "sharing retry");
        var c = new CancellationTokenSource();
        c.Cancel();
        try
        {
            MatchResources.Run(path, new[] { p }, 0, c.Token, false, (x, y) =>
            {
            });
            throw new Exception("cancel");
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("PASS cancel");
        }

        // Real HKCU round trip on a value name that belongs to no real program.
        string fake = Path.Combine(path, "not-a-game.exe");
        string slot = "SelfTest-" + Guid.NewGuid().ToString("N");
        var option = new LocalOption(LocalOption.Layers, fake, slot);
        try
        {
            Check(option.Read() == null && !option.Saved, "option baseline");
            option.Change(v => SystemTweaks.Flip(v));
            Check(option.Read() == "~ DISABLEDXMAXIMIZEDWINDOWEDMODE" && option.Saved, "option change");
            option.Change(v => "~ HIGHDPIAWARE");
            Check(option.Read() == "~ HIGHDPIAWARE" && option.Saved, "option second change keeps baseline");
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(LocalOption.Layers))
                k.SetValue(fake, "~ RUNASADMIN");
            bool blocked = false;
            try { option.Restore(); } catch (InvalidOperationException) { blocked = true; }
            Check(blocked && option.Read() == "~ RUNASADMIN", "external change blocks restore");
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(LocalOption.Layers))
                k.SetValue(fake, "~ HIGHDPIAWARE");
            option.Restore();
            Check(option.Read() == null && !option.Saved, "option restore");
            bool empty = false;
            try { new LocalOption(LocalOption.Layers, "", "SelfTest-empty").Read(); } catch (InvalidOperationException) { empty = true; }
            Check(empty, "empty name refused");
        }
        finally
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(LocalOption.Layers)) k.DeleteValue(fake, false);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\LoLOptimize\Restore\" + slot, false);
        }

        string firstExe = Path.Combine(path, "cn", "League of Legends.exe");
        string secondExe = Path.Combine(path, "riot", "League of Legends.exe");
        var first = new LocalOption(LocalOption.Graphics, firstExe, "Graphics");
        var second = new LocalOption(LocalOption.Graphics, secondExe, "Graphics");
        try
        {
            first.Change(x => LocalOption.Set(x, "GpuPreference", "2"));
            second.Change(x => LocalOption.Set(x, "SwapEffectUpgradeEnable", "1"));
            var reg = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"reg.exe"),
                "query \"HKCU\\" + LocalOption.Graphics + "\" /v \"" + firstExe + "\"")
            { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true };
            using (var reader = System.Diagnostics.Process.Start(reg))
            {
                string output = reader.StandardOutput.ReadToEnd();
                reader.WaitForExit();
                Check(reader.ExitCode == 0 && output.Contains("GpuPreference=2;"), "separate process reads persistent Windows preference");
            }
            Check(SystemTweaks.WindowedOn(first.Read(),true) && !SystemTweaks.WindowedOn(first.Read(),false) &&
                !SystemTweaks.WindowedOn("SwapEffectUpgradeEnable=0;",true), "per-game windowed preference overrides global fallback");
            first.Change(x=>LocalOption.Set(x,"SwapEffectUpgradeEnable","0"));
            first.RestoreField("GpuPreference");
            Check(first.Read()=="SwapEffectUpgradeEnable=0;" && first.SavedField("SwapEffectUpgradeEnable") &&
                !first.SavedField("GpuPreference"), "GPU rollback preserves windowed preference on a new entry");
            first.RestoreField("SwapEffectUpgradeEnable");
            Check(!first.Saved,"last field restore removes empty backup");
            Check(first.Read() == null && second.Read() == "SwapEffectUpgradeEnable=1;" && second.Saved,
                "each client has an independent restore point");
        }
        finally
        {
            first.Restore();
            second.Restore();
        }

        var logs = Path.Combine(args[0], @"Logs\GameLogs");
        if (Directory.Exists(logs))
        {
            foreach (var folder in Directory.GetDirectories(logs).OrderByDescending(x => x).Take(2))
            {
                foreach (var log in Directory.GetFiles(folder, "*_r3dlog.txt"))
                {
                    var reader = new MatchResources.RosterReader();
                    string[] heroes = reader.Read(log).Distinct().ToArray();
                    Check(!reader.Read(log).Any(), "no duplicate roster");
                    int readable = 0;
                    foreach (var name in heroes)
                    {
                        foreach (var suffix in new[]
                        {
                            ".wad.client",
                            ".zh_CN.wad.client"
                        }

                        )
                        {
                            string resource = Path.Combine(args[0], @"DATA\FINAL\Champions", name + suffix);
                            if (File.Exists(resource))
                                using (var stream = File.OpenRead(resource))
                                    if (stream.ReadByte() >= 0)
                                        readable++;
                        }
                    }

                    Console.WriteLine("Roster {0} heroes={1} readable={2}/{3}", Path.GetFileName(folder), heroes.Length, readable, heroes.Length * 2);
                }
            }
        }

        File.Delete(p);
        Directory.Delete(path);
        UpdaterChecks();
    }

    static string Sha(string file)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    // A local release feed served from file:// URLs, so the GitHub path runs without a network.
    static void Feed(string dir, string tag, string zip, string hashText, bool draft)
    {
        string json = "{\"tag_name\":\"" + tag + "\",\"draft\":" + (draft ? "true" : "false") + ",\"prerelease\":false,\"body\":\"notes\",\"html_url\":\"https://github.com/x/y\",\"assets\":[" +
            "{\"name\":\"" + Path.GetFileName(zip) + "\",\"size\":" + new FileInfo(zip).Length + ",\"browser_download_url\":\"" + new Uri(zip).AbsoluteUri + "\"}";
        if (hashText != null)
        {
            File.WriteAllText(zip + ".sha256", hashText);
            json += ",{\"name\":\"" + Path.GetFileName(zip) + ".sha256\",\"browser_download_url\":\"" + new Uri(zip + ".sha256").AbsoluteUri + "\"}";
        }
        File.WriteAllText(Path.Combine(dir, "feed.json"), json + "]}");
        Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_FEED", new Uri(Path.Combine(dir, "feed.json")).AbsoluteUri);
    }

    static bool Throws(Action action, string contains)
    {
        try { action(); return false; }
        catch (Exception e) { return e.GetBaseException().Message.Contains(contains); }
    }

    static void UpdaterChecks()
    {
        Check(Updater.ParseTag("v1.4.1") == new Version(1, 4, 1, 0) && Updater.ParseTag("1.5") == new Version(1, 5, 0, 0) && Updater.ParseTag("beta") == null, "update tag parse");
        string dir = Path.Combine(Path.GetTempPath(), "upd-" + Guid.NewGuid().ToString("N"));
        string files = Path.Combine(dir, "pkg"), data = Path.Combine(dir, "data");
        Directory.CreateDirectory(files);
        try
        {
            File.WriteAllText(Path.Combine(files, "LoL-Optimize.exe"), "new build");
            File.WriteAllText(Path.Combine(files, "WebView2Loader.dll"), "dll");
            string zip = Path.Combine(dir, "LoL-Optimize-9.0.0.zip");
            ZipFile.CreateFromDirectory(files, zip);

            Feed(dir, "v9.0.0", zip, Sha(zip) + "  LoL-Optimize-9.0.0.zip", false);
            var r = Updater.Check();
            Check(r != null && r.Version == new Version(9, 0, 0, 0) && Updater.IsNewer(r) && r.HashUrl != null, "update check");
            int last = -1;
            string staged = Updater.Download(r, data, x => last = x);
            Check(File.ReadAllText(Path.Combine(staged, "LoL-Optimize.exe")) == "new build" && File.Exists(Path.Combine(staged, "WebView2Loader.dll")) &&
                  !File.Exists(Path.Combine(data, @"update\package.zip")), "update download + verify (progress " + last + ")");

            Feed(dir, "v9.0.0", zip, new string('0', 64), false);
            Check(Throws(() => Updater.Download(Updater.Check(), data, null), "SHA-256"), "update bad hash refused");
            Feed(dir, "v9.0.0", zip, null, false);
            Check(Throws(() => Updater.Download(Updater.Check(), data, null), ".sha256"), "update missing hash refused");
            Feed(dir, "v9.0.0", zip, Sha(zip), true);
            Check(Updater.Check() == null, "update draft ignored");
            Feed(dir, "v0.1.0", zip, Sha(zip), false);
            Check(!Updater.IsNewer(Updater.Check()), "update older ignored");

            string evil = Path.Combine(dir, "LoL-Optimize-evil.zip");
            using (var archive = ZipFile.Open(evil, ZipArchiveMode.Create))
            using (var w = new StreamWriter(archive.CreateEntry("../escaped.txt").Open())) w.Write("x");
            Feed(dir, "v9.0.1", evil, Sha(evil), false);
            Check(Throws(() => Updater.Download(Updater.Check(), data, null), "非法路径") && !File.Exists(Path.Combine(data, "escaped.txt")), "update zip slip refused");

            // Copies of the release: used when GitHub does not answer, and for the file when it is missing or damaged there.
            Func<string, string, string> copy = (name, content) => { string at = Path.Combine(dir, name); Directory.CreateDirectory(at); File.Copy(Path.Combine(dir, "feed.json"), Path.Combine(at, "latest.json"), true); if (content == null) File.Copy(zip, Path.Combine(at, Path.GetFileName(zip)), true); else File.WriteAllText(Path.Combine(at, Path.GetFileName(zip)), content); return new Uri(at + "\\").AbsoluteUri; };
            Feed(dir, "v9.0.0", zip, Sha(zip), false);
            string good = copy("good", null), damaged = copy("damaged", "not a zip"), nowhere = new Uri(Path.Combine(dir, "nowhere") + "\\").AbsoluteUri;
            string gone = Path.Combine(dir, "gone.zip");
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_FEED", nowhere + "feed.json");
            Check(Throws(() => Updater.Check(), "备用线路"), "update: nothing reachable is reported");
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS", nowhere + ";" + good);
            var other = Updater.Check();
            Check(other != null && other.Version == new Version(9, 0, 0, 0), "update: found through a copy");
            File.Move(zip, gone);
            Check(File.Exists(Path.Combine(Updater.Download(other, data, null), "LoL-Optimize.exe")), "update: file from a copy when GitHub has none");
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS", damaged + ";" + good);
            Check(File.Exists(Path.Combine(Updater.Download(other, data, null), "LoL-Optimize.exe")), "update: damaged copy is skipped");
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS", damaged);
            Check(Throws(() => Updater.Download(other, data, null), "SHA-256") && !File.Exists(Path.Combine(data, @"update\package.zip")), "update: only damaged copies are refused");
            other.Hash = new string('1', 64);
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS", good);
            Check(Throws(() => Updater.Download(other, data, null), "SHA-256"), "update: hash listed by GitHub wins");
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS", null);
            File.Move(gone, zip);
            staged = Path.Combine(data, @"update\files");

            string script = Updater.WriteApplyScript(staged, Path.Combine(dir, "app"), 4242);
            string text = File.ReadAllText(script);
            File.Delete(script);
            Check(text.Contains("PID eq 4242") && text.Contains("robocopy \"" + staged + "\"") && text.Contains("LoL-Optimize.exe"), "update apply script");
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_FEED", null);
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS", null);
            Directory.Delete(dir, true);
        }
    }
}
