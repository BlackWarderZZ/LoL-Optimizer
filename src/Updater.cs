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
        internal string Tag, Notes, Page, ZipUrl, HashUrl, ZipName;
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

    private static WebClient Client()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var c = new WebClient { Encoding = Encoding.UTF8 };
        c.Headers[HttpRequestHeader.UserAgent] = "LoL-Optimize-Updater";
        c.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
        return c;
    }

    internal static Version ParseTag(string tag)
    {
        string digits = new string((tag ?? "").TrimStart('v', 'V').TakeWhile(ch => Char.IsDigit(ch) || ch == '.').ToArray());
        Version v;
        if (!Version.TryParse(digits.Contains('.') ? digits : digits + ".0", out v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    // Latest release, or null when the feed has no usable release.
    internal static Release Check()
    {
        string feed = Feed;
        if (feed == null) throw new InvalidOperationException("尚未配置发布仓库。");
        string body;
        using (WebClient c = Client()) body = c.DownloadString(feed);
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
        var hash = list.FirstOrDefault(a => String.Equals(Text(a, "name"), r.ZipName + ".sha256", StringComparison.OrdinalIgnoreCase));
        r.HashUrl = hash == null ? null : Text(hash, "browser_download_url");
        return r;
    }

    private static string Text(Dictionary<string, object> m, string key)
    {
        object v;
        return m.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
    }

    internal static bool IsNewer(Release r)
    {
        return r != null && r.Version > Current;
    }

    // Downloads, checks the hash and unpacks into a fresh staging folder. Returns that folder.
    internal static string Download(Release r, string dataDir, Action<int> progress)
    {
        if (r.HashUrl == null) throw new InvalidDataException("发布缺少 .sha256 校验文件，已拒绝下载。");
        string root = Path.Combine(dataDir, "update");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        string zip = Path.Combine(root, "package.zip");
        string expected;
        using (WebClient c = Client())
        {
            expected = c.DownloadString(r.HashUrl).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
            var done = new System.Threading.ManualResetEvent(false);
            Exception failure = null;
            c.DownloadProgressChanged += (s, e) =>
            {
                long total = e.TotalBytesToReceive > 0 ? e.TotalBytesToReceive : r.Size;
                if (total > 0 && progress != null) progress((int)Math.Min(100, e.BytesReceived * 100 / total));
            };
            c.DownloadFileCompleted += (s, e) => { failure = e.Error; done.Set(); };
            c.DownloadFileAsync(new Uri(r.ZipUrl), zip);
            done.WaitOne();
            if (failure != null) throw failure;
        }
        if (expected.Length != 64) throw new InvalidDataException("校验文件格式不对，已拒绝安装。");
        string actual;
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(zip))
            actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        if (actual != expected) throw new InvalidDataException("下载文件校验失败（SHA-256 不一致），已删除。");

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
