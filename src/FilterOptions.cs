using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// One switch: keep other programs (QQ, ...) off the NVIDIA game filter so League of Legends gets it.
internal sealed partial class PreloadWindow
{
    private string FilterBackup { get { return ConfigFile("filter-channel-restore.txt"); } }
    private long filterLogLength = -1;
    private bool filterChecking;

    private static bool IsGame(FilterChannel.Holder holder)
    {
        return String.Equals(holder.Name, GameResources.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    private object FilterInfo(string game)
    {
        bool guard = ui.FilterGuard;
        try
        {
            var holder = FilterChannel.Current();
            if (holder == null) return new { state = "free", name = "", can = true, guard };
            if (IsGame(holder)) return new { state = "game", name = "", can = true, guard };
            bool off = holder.Path != null && FilterChannel.IsOff(holder.Path);
            return new { state = off ? "pending" : "busy", name = holder.Name ?? "PID " + holder.Pid, can = off || FilterChannel.CanRelease(holder.Path, GameExe(game)), guard };
        }
        catch (Exception ex)
        {
            WebLog.Add("filter: " + ex.GetBaseException().Message);
            return new { state = "unknown", name = "", can = false, guard };
        }
    }

    private void SetFilterGuard(bool on)
    {
        try
        {
            if (on)
            {
                var programs = FilterChannel.KnownPrograms();
                var holder = FilterChannel.Current();
                if (holder != null && !IsGame(holder) && holder.Path != null) programs.Add(holder.Path);
                foreach (string exe in programs.Distinct(StringComparer.OrdinalIgnoreCase))
                    if (FilterChannel.CanRelease(exe, GameExe(directory.Text))) FilterChannel.Release(exe, GameExe(directory.Text), FilterBackup);
                bool running = holder != null && !IsGame(holder);
                Notify(running ? "已开启。请完全退出并重新打开占用程序，再重开游戏。" : "已开启，下次进游戏生效。", false);
            }
            else
            {
                FilterChannel.Undo(FilterBackup);
                Notify("已还原，重启对应程序后生效。", false);
            }
            ui.FilterGuard = on;
            ui.Save();
        }
        catch (Exception ex) { Notify(ex.GetBaseException().Message, true); }
        finally { PostAdvanced(); }
    }

    // Runs on the 2.5 s timer. Reads the log only when NVIDIA has written to it.
    private async void WatchFilterChannel()
    {
        if (!ui.FilterGuard || filterChecking) return;
        filterChecking = true;
        try
        {
            string game = GameExe(directory.Text), backup = FilterBackup;
            string released = await Task.Run(() =>
            {
                var log = new FileInfo(FilterChannel.LogFile);
                if (!log.Exists || log.Length == filterLogLength) return null;
                filterLogLength = log.Length;
                var holder = FilterChannel.Current();
                if (holder == null || IsGame(holder) || holder.Path == null || FilterChannel.IsOff(holder.Path) ||
                    !FilterChannel.CanRelease(holder.Path, game)) return null;
                FilterChannel.Release(holder.Path, game, backup);
                return holder.Name;
            });
            if (released == null || IsDisposed) return;
            Notify("占用程序：" + released + "。已设置解除，完全退出并重新打开它后生效。", false);
            if (page == 8) PostAdvanced();
        }
        catch (Exception ex) { WebLog.Add("filter watch: " + ex.GetBaseException().Message); }
        finally { filterChecking = false; }
    }
}
