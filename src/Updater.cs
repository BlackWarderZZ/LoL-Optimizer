using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Updates from GitHub Releases. A release carries LoL-Optimize-<version>.zip (the dist folder) and
// LoL-Optimize-<version>.zip.sha256; nothing is installed unless the zip matches that hash.
internal static class Updater
{
    // "owner/name" once the project is on GitHub. Empty means updates are not configured yet.
    internal const string Repo = "BlackWarderZZ/LoL-Optimizer";

    internal sealed class Release
    {
        internal Version Version;
        internal string Tag, Notes, Page, ZipUrl, HashUrl, ZipName, Hash;
        internal long Size;
    }

    // LOLOPTIMIZE_UPDATE_FEED points tests at a local release JSON.
    internal static string Feed
    {
        get
        {
            string over = Environment.GetEnvironmentVariable("LOLOPTIMIZE_UPDATE_FEED");
            if (!String.IsNullOrEmpty(over)) return over;
            return Repo.Length == 0 ? null : "https://api.github.com/repos/" + Repo + "/releases/latest";
        }
    }

    internal static Version Current
    {
        get { return typeof(Updater).Assembly.GetName().Version; }
    }

    // Copies of the release for people who cannot reach GitHub: the `mirror` branch of the repository, served by the jsDelivr CDN.
    // LOLOPTIMIZE_UPDATE_MIRRORS replaces them in tests; a test feed alone has none.
    private static string[] Mirrors
    {
        get
        {
            string over = Environment.GetEnvironmentVariable("LOLOPTIMIZE_UPDATE_MIRRORS");
            if (!String.IsNullOrEmpty(over)) return over.Split(';');
            if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOLOPTIMIZE_UPDATE_FEED"))) return new string[0];
            return new[] { "testingcf", "gcore", "fastly", "cdn" }.Select(h => "https://" + h + ".jsdelivr.net/gh/" + Repo + "@mirror/").ToArray();
        }
    }

    private static WebResponse Open(string url, bool direct)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        WebRequest q = WebRequest.Create(url);
        var web = q as HttpWebRequest;
        if (web != null)
        {
            web.UserAgent = "LoL-Optimize-Updater";
            web.Accept = "application/vnd.github+json, */*";
            web.Timeout = web.ReadWriteTimeout = 15000;
            // A proxy program that was closed without clearing the Windows setting leaves a dead proxy behind.
            if (direct) web.Proxy = null;
        }
        return q.GetResponse();
    }

    private static bool UsesProxy(string url)
    {
        var uri = new Uri(url);
        return !uri.IsFile && WebRequest.DefaultWebProxy != null && !WebRequest.DefaultWebProxy.IsBypassed(uri);
    }

    private static string ReadText(string url)
    {
        try { return ReadText(url, false); }
        catch (WebException) { if (!UsesProxy(url)) throw; }
        return ReadText(url, true);
    }

    private static string ReadText(string url, bool direct)
    {
        using (WebResponse answer = Open(url, direct))
        using (var reader = new StreamReader(answer.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
    }

    // A source that is slow is given up while there are others left; `patient` takes any speed.
    private static void Fetch(string url, string file, long size, bool direct, bool patient, Action<int> progress)
    {
        using (WebResponse answer = Open(url, direct))
        using (Stream from = answer.GetResponseStream())
        using (var to = File.Create(file))
        {
            long total = answer.ContentLength > 0 ? answer.ContentLength : size, got = 0;
            var buffer = new byte[65536];
            var clock = Stopwatch.StartNew();
            int n;
            while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
            {
                to.Write(buffer, 0, n);
                got += n;
                if (got > 200L << 20) throw new InvalidDataException("下载文件过大，已停止。");
                if (total > 0 && progress != null) progress((int)Math.Min(100, got * 100 / total));
                if (!patient && clock.ElapsedMilliseconds > 6000 && got < total && got * 1000 / clock.ElapsedMilliseconds < 60000) throw new WebException("下载速度太慢。");
            }
            if (answer.ContentLength > 0 && got < answer.ContentLength) throw new WebException("下载中断。");
        }
    }

    internal static Version ParseTag(string tag)
    {
        string digits = new string((tag ?? "").TrimStart('v', 'V').TakeWhile(ch => Char.IsDigit(ch) || ch == '.').ToArray());
        Version v;
        if (!Version.TryParse(digits.Contains('.') ? digits : digits + ".0", out v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    // Latest release, or null when the feed has no usable release. GitHub is asked first; the copies may be a few hours behind.
    internal static Release Check()
    {
        if (Feed == null) throw new InvalidOperationException("尚未配置发布仓库。");
        Exception first = null;
        foreach (string url in new[] { Feed }.Concat(Mirrors.Select(m => m + "latest.json")))
        {
            try { return Parse(ReadText(url)); }
            catch (WebException ex) { first = first ?? ex; }
            catch (ArgumentException ex) { first = first ?? ex; }
        }
        // Not wrapped: the page shows the innermost message.
        throw new WebException("GitHub 和备用线路都连不上。" + first.GetBaseException().Message);
    }

    private static Release Parse(string body)
    {
        var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
        if (root == null) return null;
        object draft, pre;
        if ((root.TryGetValue("draft", out draft) && draft is bool && (bool)draft) ||
            (root.TryGetValue("prerelease", out pre) && pre is bool && (bool)pre)) return null;
        var r = new Release
        {
            Tag = Text(root, "tag_name"),
            Notes = Text(root, "body"),
            Page = Text(root, "html_url")
        };
        r.Version = ParseTag(r.Tag);
        if (r.Version == null) return null;
        object assets;
        if (!root.TryGetValue("assets", out assets) || !(assets is System.Collections.ArrayList)) return null;
        var list = ((System.Collections.ArrayList)assets).OfType<Dictionary<string, object>>().ToList();
        var zip = list.FirstOrDefault(a => Text(a, "name").StartsWith("LoL-Optimize", StringComparison.OrdinalIgnoreCase) &&
                                           Text(a, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (zip == null) return null;
        r.ZipName = Text(zip, "name");
        r.ZipUrl = Text(zip, "browser_download_url");
        object size;
        if (zip.TryGetValue("size", out size) && size != null) r.Size = Convert.ToInt64(size);
        // GitHub lists the SHA-256 of every file itself.
        string digest = Text(zip, "digest");
        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) r.Hash = digest.Substring(7).ToLowerInvariant();
        var hash = list.FirstOrDefault(a => String.Equals(Text(a, "name"), r.ZipName + ".sha256", StringComparison.OrdinalIgnoreCase));
        r.HashUrl = hash == null ? null : Text(hash, "browser_download_url");
        return r;
    }

    private static string Text(Dictionary<string, object> m, string key)
    {
        object v;
        return m.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
    }

    internal static string BadgeText(string language, string version)
    {
        return language == "en" ? "Update available: " + version : language == "ja" ? "更新があります：" + version : language == "zh-Hant" ? "有可用更新：" + version : "有可用更新：" + version;
    }

    internal static string BadgeHint(string language)
    {
        return language == "en" ? "Click to open the update page. Nothing is installed until you choose to." : language == "ja" ? "クリックすると更新画面を開きます。選ぶまでインストールされません。" :
            language == "zh-Hant" ? "點這裡開啟更新頁面，由你決定何時安裝。" : "点这里打开更新页面，由你决定什么时候安装。";
    }

    internal static bool IsNewer(Release r)
    {
        return r != null && r.Version > Current;
    }

    // The hash comes from GitHub or its jsDelivr copy, over HTTPS; the file itself may then come from any of the sources.
    private static string ExpectedHash(Release r)
    {
        if (r.Hash != null) return r.Hash;
        if (r.HashUrl == null) throw new InvalidDataException("发布缺少 .sha256 校验文件，已拒绝下载。");
        Exception first = null;
        foreach (string url in new[] { r.HashUrl }.Concat(Mirrors.Select(m => m + r.ZipName + ".sha256")))
        {
            try { return ReadText(url).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant(); }
            catch (WebException ex) { first = first ?? ex; }
        }
        throw first;
    }

    private static string HashOf(string file)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static void FetchVerified(Release r, string zip, string expected, Action<int> progress)
    {
        var sources = new[] { r.ZipUrl }.Concat(Mirrors.Select(m => m + r.ZipName)).ToList();
        Exception last = null;
        // First round: leave slow sources. Second round: take whatever works.
        for (int round = 0; round < 2; round++)
            foreach (string url in sources)
                foreach (bool direct in UsesProxy(url) ? new[] { false, true } : new[] { false })
                {
                    try
                    {
                        Fetch(url, zip, r.Size, direct, round == 1 || sources.Count == 1, progress);
                        if (HashOf(zip) == expected) return;
                        last = new InvalidDataException("下载文件校验失败（SHA-256 不一致），已删除。");
                    }
                    catch (WebException ex) { last = ex; }
                    catch (IOException ex) { last = ex; }
                }
        File.Delete(zip);
        throw last;
    }

    // Downloads, checks the hash and unpacks into a fresh staging folder. Returns that folder.
    internal static string Download(Release r, string dataDir, Action<int> progress)
    {
        string expected = ExpectedHash(r);
        if (expected.Length != 64) throw new InvalidDataException("校验文件格式不对，已拒绝安装。");
        string root = Path.Combine(dataDir, "update");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        string zip = Path.Combine(root, "package.zip");
        FetchVerified(r, zip, expected, progress);

        string staged = Path.Combine(root, "files");
        string prefix = Path.GetFullPath(staged + Path.DirectorySeparatorChar);
        using (ZipArchive archive = ZipFile.OpenRead(zip))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string target = Path.GetFullPath(Path.Combine(staged, entry.FullName));
                if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("压缩包含有非法路径，已拒绝安装。");
                if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                entry.ExtractToFile(target, true);
            }
        }
        File.Delete(zip);
        // Releases may wrap the files in one top-level folder.
        string exe = Directory.GetFiles(staged, "LoL-Optimize.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (exe == null) throw new InvalidDataException("压缩包里没有 LoL-Optimize.exe，已拒绝安装。");
        return Path.GetDirectoryName(exe);
    }

    // Copies the staged files over the program folder after this process exits, then starts the new version.
    internal static string WriteApplyScript(string staged, string appDir, int pid)
    {
        string script = Path.Combine(Path.GetTempPath(), "LoLOptimize-update-" + pid + ".cmd");
        var text = new StringBuilder();
        text.AppendLine("@echo off");
        text.AppendLine("chcp 65001 >nul");
        text.AppendLine(":wait");
        text.AppendLine("tasklist /fi \"PID eq " + pid + "\" /nh | find \" " + pid + " \" >nul && (timeout /t 1 /nobreak >nul & goto wait)");
        text.AppendLine("robocopy \"" + staged.TrimEnd('\\') + "\" \"" + appDir.TrimEnd('\\') + "\" /E /R:30 /W:1 /NFL /NDL /NJH /NJS >nul");
        text.AppendLine("start \"\" \"" + Path.Combine(appDir, "LoL-Optimize.exe") + "\"");
        text.AppendLine("del \"%~f0\"");
        File.WriteAllText(script, text.ToString(), new UTF8Encoding(false));
        return script;
    }

    internal static void ApplyAndRestart(string staged)
    {
        string appDir = Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath);
        string script = WriteApplyScript(staged, appDir, Process.GetCurrentProcess().Id);
        Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + script + "\"")
        {
            CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden
        });
    }
}
