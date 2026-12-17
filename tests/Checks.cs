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
    static void Check(bool x, string name)
    {
        if (!x)
            throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    [STAThread]
    static void Main(string[] args)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(path);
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
            first.Restore();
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
