using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

internal sealed class ActiveClients
{
    internal string[] Games, Lobbies;
    internal string Key { get { return String.Join("|",Lobbies); } }

    internal string Target(bool lobbyChanged)
    {
        if (Games.Length!=0) return Games.Length==1 ? Games[0]:null;
        return lobbyChanged && Lobbies.Length==1 ? Lobbies[0]:null;
    }

    internal static ActiveClients Detect()
    {
        var games=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var lobbies=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string process in new[]{GameResources.ProcessName,"LeagueClient","LeagueClientUx"})
        {
            foreach(var p in Process.GetProcessesByName(process))
            using(p)
            {
                try
                {
                    var info=ProcessInspector.Read(p.Id);
                    if(!info.Running)continue;
                    string result=ResolveProcessPath(info.Path,process==GameResources.ProcessName);
                    if(result!=null)(process==GameResources.ProcessName?games:lobbies).Add(result);
                }
                catch(Win32Exception){}
                catch(InvalidOperationException){}
            }
        }
        return new ActiveClients {Games=games.ToArray(),Lobbies=lobbies.ToArray()};
    }

    internal static string ResolveProcessPath(string exe,bool game)
    {
        if(String.IsNullOrEmpty(exe)||!Path.IsPathRooted(exe))return null;
        string parent=Path.GetDirectoryName(exe);
        if(String.IsNullOrEmpty(parent))return null;
        if(game)
            return String.Equals(Path.GetFileName(exe),GameResources.Executable,StringComparison.OrdinalIgnoreCase) &&
                GameResources.IsGameDirectory(parent) ? parent:null;
        string leaf=Path.GetFileName(exe);
        if(!String.Equals(leaf,"LeagueClient.exe",StringComparison.OrdinalIgnoreCase) &&
           !String.Equals(leaf,"LeagueClientUx.exe",StringComparison.OrdinalIgnoreCase))return null;
        // Riot installs the lobby beside Game; WeGame puts it under LeagueClient.
        string direct=Path.Combine(parent,"Game");
        if(GameResources.IsGameDirectory(direct))return direct;
        if(!String.Equals(Path.GetFileName(parent),"LeagueClient",StringComparison.OrdinalIgnoreCase))return null;
        var root=Path.GetDirectoryName(parent);
        string adjacent=Path.Combine(root,"Game");
        return GameResources.IsGameDirectory(adjacent)?adjacent:null;
    }

}
