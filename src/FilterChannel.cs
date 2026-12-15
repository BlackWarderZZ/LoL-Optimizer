using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// NVIDIA game filters (Alt+F3) talk to the game over one message bus address, "Ansel:NvCamera".
// Only one program on the PC can hold it. If QQ or another program joins first, the bus rejects
// the game and every filter request times out. The bus log names the holder.
internal static class FilterChannel
{
    private const uint AnselEnable = 0x1075D972; // ANSEL_ENABLE_ID in NVIDIA's NvApiDriverSettings.h; 0 = off
    private static readonly Regex Accepted = new Regex(@"^(\S+[+-]\d\d)(\d\d) .*Accepting join from: Ansel:NvCamera on connection (\d+),.* pid: (\d+),");
    private static readonly Regex Rejected = new Regex(@"Received duplicate JOIN from Ansel:NvCamera on (\d+)\.");
    private static readonly Regex Closed = new Regex(@"Client disconnected on connection (\d+)");

    internal sealed class Holder
    {
        internal int Pid, Rejections;
        internal DateTimeOffset Joined;
        internal string Connection, Name, Path;
    }

    internal static string LogFile
    {
        get
        {
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"NVIDIA Corporation\NVIDIA App\MessageBus\MessageBusBroadcast.log");
        }
    }

    // Last program that joined and has not left. Null when the address is free.
    internal static Holder Parse(IEnumerable<string> lines)
    {
        Holder holder = null;
        foreach (string line in lines)
        {
            Match m;
            if (line.Contains("NvMessageBusBroadcast logging initialized")) holder = null;
            else if ((m = Accepted.Match(line)).Success)
            {
                DateTimeOffset time;
                if (!DateTimeOffset.TryParse(m.Groups[1].Value + ":" + m.Groups[2].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) continue;
                holder = new Holder { Joined = time, Connection = m.Groups[3].Value, Pid = Int32.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) };
            }
            else if (holder != null && Rejected.IsMatch(line)) holder.Rejections++;
            else if (holder != null && (m = Closed.Match(line)).Success && m.Groups[1].Value == holder.Connection) holder = null;
        }
        return holder;
    }

    private static IEnumerable<string> ReadLog()
    {
        using (var stream = new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
            for (string line; (line = reader.ReadLine()) != null;) yield return line;
    }

    // Null when free. Throws IOException/UnauthorizedAccessException when there is no readable log.
    internal static Holder Current()
    {
        var holder = Parse(ReadLog());
        if (holder == null) return null;
        try
        {
            using (var process = Process.GetProcessById(holder.Pid))
            {
                if (process.StartTime > holder.Joined.LocalDateTime.AddSeconds(2)) return null; // PID was reused
                holder.Name = process.ProcessName;
                holder.Path = process.MainModule.FileName;
            }
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (Win32Exception) { }
        return holder;
    }

    // Chat programs known to take the address. Found even when they are not running.
    internal static List<string> KnownPrograms()
    {
        var found = new List<string>();
        const string uninstall = @"Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        foreach (string branch in new[] { @"SOFTWARE\" + uninstall, @"SOFTWARE\WOW6432Node\" + uninstall })
        using (var list = root.OpenSubKey(branch))
        {
            if (list == null) continue;
            foreach (string id in list.GetSubKeyNames())
            using (var app = list.OpenSubKey(id))
            {
                string name = app == null ? null : app.GetValue("DisplayName") as string;
                if (name != "QQ" && name != "腾讯QQ" && name != "TIM") continue;
                string exe = Regex.Replace((app.GetValue("DisplayIcon") as string ?? "").Trim(), @",-?\d+$", "").Trim('"');
                if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe)) found.Add(exe);
            }
        }
        return found;
    }

    internal static bool IsOff(string exe)
    {
        using (var nv = new NvidiaProfiles())
        {
            var profile = nv.Read(exe);
            return profile != null && nv.ReadValue(profile, AnselEnable).Custom == 0;
        }
    }

    internal static bool CanRelease(string exe, string game)
    {
        using (var nv = new NvidiaProfiles()) return OwnProfile(nv, exe, game) != null;
    }

    // The program's own driver profile; never one that the game uses.
    private static NvidiaProfiles.Profile OwnProfile(NvidiaProfiles nv, string exe, string game)
    {
        if (String.IsNullOrEmpty(exe)) return null;
        var profile = nv.Read(exe);
        if (profile == null) return null;
        var lol = game == null ? null : nv.Read(game);
        return lol != null && (lol.Handle == profile.Handle || lol.Name == profile.Name) ? null : profile;
    }

    // Turns the filter component off for one program. Backup line: exe, tab, earlier value or "inherit".
    internal static void Release(string exe, string game, string backup)
    {
        using (var nv = new NvidiaProfiles())
        {
            var profile = OwnProfile(nv, exe, game);
            if (profile == null) throw new InvalidOperationException("这个程序没有单独的 NVIDIA 配置。请先退出它，进游戏后再打开。");
            int? before = nv.ReadValue(profile, AnselEnable).Custom;
            if (before == 0) return;
            var saved = File.Exists(backup) ? File.ReadAllLines(backup).ToList() : new List<string>();
            if (!saved.Any(line => line.StartsWith(exe + "\t", StringComparison.OrdinalIgnoreCase)))
                saved.Add(exe + "\t" + (before.HasValue ? before.Value.ToString(CultureInfo.InvariantCulture) : "inherit"));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(backup));
            File.WriteAllLines(backup, saved);
            nv.SetValue(profile, AnselEnable, 0);
            nv.Save();
        }
        if (!IsOff(exe)) throw new InvalidOperationException("驱动回读与预期不一致，请在 NVIDIA App 核对。");
    }

    // Restores every program in the backup. A value changed by someone else since then is left alone.
    internal static void Undo(string backup)
    {
        if (!File.Exists(backup)) return;
        using (var nv = new NvidiaProfiles())
        {
            foreach (string line in File.ReadAllLines(backup))
            {
                var parts = line.Split('\t');
                if (parts.Length != 2) throw new InvalidDataException("滤镜设置的备份格式无效。");
                var profile = nv.Read(parts[0]);
                if (profile == null || nv.ReadValue(profile, AnselEnable).Custom != 0) continue;
                nv.SetValue(profile, AnselEnable, parts[1] == "inherit" ? (int?)null : Int32.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            nv.Save();
        }
        File.Delete(backup);
    }
}
