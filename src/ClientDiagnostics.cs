using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal static class ClientDiagnostics
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    private static readonly Dictionary<string,string> Vendors = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
    {
        {"LolAICoach","国服智能助手"}, {"AICoachApp","国服智能助手"}, {"icreateLol","国服 iCreate"}, {"CrossProxy","Cross"},
        {"wegame","WeGame"}, {"GamePP","游戏加加"}, {"GamePPService","游戏加加"}, {"GamePPMain","游戏加加"},
        {"Overwolf","Overwolf"}, {"OverwolfBrowser","Overwolf"}, {"Blitz","Blitz"}, {"Porofessor","Porofessor"},
        {"OP.GG","OP.GG"}, {"Mobalytics","Mobalytics"}, {"LeagueofGraphs","League of Graphs"},
        {"Discord","Discord"}, {"DiscordCanary","Discord"}, {"GameBar","Xbox Game Bar"},
        {"GameOverlayUI","Steam"}, {"obs64","OBS"}, {"MSIAfterburner","MSI Afterburner"},
        {"NVIDIA Overlay","NVIDIA Overlay"}, {"RTSS","RTSS"}, {"Medal","Medal"}, {"Outplayed","Outplayed"},
        {"KOOK","KOOK"}, {"KaiHeiLa","KOOK"}, {"YY","YY 语音"}, {"RadeonSoftware","AMD Adrenalin"}, {"steam","Steam"}
    };

    private delegate bool Visit(IntPtr hwnd, IntPtr state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, IntPtr state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] private static extern int WindowStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out Bounds rect);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    // Only inspect visible desktop windows. Injected/in-game overlays may have no HWND.
    private static HashSet<uint> Floating()
    {
        var ids=new HashSet<uint>();
        EnumWindows(delegate(IntPtr window, IntPtr state)
        {
            Bounds rect;
            int style=WindowStyle(window,-20);
            if(IsWindowVisible(window) && (style & 8)!=0 && (style & (0x80000|0x20))!=0 &&
                GetWindowRect(window,out rect) && rect.Right-rect.Left>=24 && rect.Bottom-rect.Top>=12)
            {
                uint owner;
                GetWindowThreadProcessId(window,out owner);
                ids.Add(owner);
            }
            return true;
        },IntPtr.Zero);
        return ids;
    }

    internal sealed class OverlayCandidate
    {
        public string name;
        public string[] evidence;
    }

    internal static OverlayCandidate[] ScanOverlays()
    {
        uint pid;
        GetWindowThreadProcessId(GetForegroundWindow(),out pid);
        var result = new SortedDictionary<string,SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        var floating = Floating();
        foreach (var p in Process.GetProcesses())
        using(p)
        {
            try
            {
                string label;
                string process=p.ProcessName;
                bool known=Vendors.TryGetValue(process,out label);
                bool desktopWindow=floating.Contains((uint)p.Id);
                if(!known && !desktopWindow)continue;
                string group=known?label:process;
                SortedSet<string> evidence;
                if(!result.TryGetValue(group,out evidence))
                {
                    evidence=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                    result.Add(group,evidence);
                }
                evidence.Add(process+" · "+(desktopWindow?"检测到置顶透明窗":p.Id==pid?"前台进程":"进程运行中"));
            }
            catch(InvalidOperationException) { }
            catch(System.ComponentModel.Win32Exception) { }
        }
        return result.Select(item => new OverlayCandidate {name=item.Key,evidence=item.Value.ToArray()}).ToArray();
    }

    internal static string ComponentFolder(string game, string name)
    {
        if ((name != "TFT" && name != "Cross") || !GameResources.IsGameDirectory(game)) return null;
        string path = Path.GetFullPath(Path.Combine(game, "..", name));
        return Directory.Exists(path) ? path : null;
    }

    internal static long ComponentBytes(string path)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(path));
        long bytes = 0;
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var entry in dir.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var child = entry as DirectoryInfo;
                if (child != null) pending.Push(child);
                else bytes += ((FileInfo)entry).Length;
            }
        }
        return bytes;
    }

    internal static string Find(string current, bool riot)
    {
        string relative=riot ? @"Riot Games\League of Legends\Game" : @"WeGameApps\英雄联盟\Game";
        var choices=new List<string>();
        if(!String.IsNullOrEmpty(current) && Path.IsPathRooted(current) &&
            (riot ? current.IndexOf("League of Legends",StringComparison.OrdinalIgnoreCase)>=0 : current.Contains("英雄联盟")))
            choices.Add(current);
        foreach(var d in DriveInfo.GetDrives())
            if(d.DriveType==DriveType.Fixed) choices.Add(Path.Combine(d.RootDirectory.FullName,relative));
        return choices.FirstOrDefault(GameResources.IsGameDirectory) ?? choices.FirstOrDefault(Directory.Exists);
    }
}

