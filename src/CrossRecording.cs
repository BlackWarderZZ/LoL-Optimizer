using System;
using System.Diagnostics;
using System.IO;

// A single same-volume rename. Never move Cross itself or merge a patched tree.
internal static class CrossRecording
{
    internal const string Backup = "icreate.LoLOptimizer.disabled";
    internal enum State { Unknown, Present, Paused, Conflict }

    private static bool PlainDirectory(string path)
    {
        return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
    }

    internal static State Read(string cross)
    {
        try
        {
            if (String.IsNullOrEmpty(cross) || !PlainDirectory(cross) ||
                !String.Equals(new DirectoryInfo(cross).Name, "Cross", StringComparison.OrdinalIgnoreCase))
                return State.Unknown;
            string live = Path.Combine(cross, "icreate"), saved = Path.Combine(cross, Backup);
            if (Directory.Exists(saved) && Directory.Exists(live)) return State.Conflict;
            bool paused = Directory.Exists(saved);
            string root = paused ? saved : live;
            if (!PlainDirectory(root) || !PlainDirectory(Path.Combine(root, "icreate-lol")) ||
                !File.Exists(Path.Combine(root, @"icreate-lol\icreateLol.exe")) ||
                !File.Exists(Path.Combine(root, "icreate32.dll"))) return State.Unknown;
            return paused ? State.Paused : State.Present;
        }
        catch (IOException) { return State.Unknown; }
        catch (UnauthorizedAccessException) { return State.Unknown; }
    }

    internal static void Change(string cross, bool restore)
    {
        foreach (string name in new[] { "League of Legends", "LeagueClient", "LeagueClientUx",
            "CrossProxy", "icreateLol", "recorder", "LeagueClientUxRender" })
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length != 0)
                throw new InvalidOperationException("请先退出对局、大厅和录制工具，再重试。");
        }
        Rename(cross, restore);
    }

    internal static void Rename(string cross, bool restore)
    {
        if (Read(cross) != (restore ? State.Paused : State.Present))
            throw new InvalidOperationException("组件状态已变化，请重新检查。");
        string live = Path.Combine(cross, "icreate"), saved = Path.Combine(cross, Backup);
        Directory.Move(restore ? saved : live, restore ? live : saved);
        if (Read(cross) != (restore ? State.Present : State.Paused))
            throw new IOException("组件状态已变化，请重新检查。");
    }
}
