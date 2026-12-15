using System;
using System.IO;
using System.Threading.Tasks;

internal sealed partial class PreloadWindow
{
    private bool liveNvidiaReading, liveNvidiaChanging;

    private async void RefreshLiveNvidia()
    {
        if(IsDisposed||!webReady||liveNvidiaReading||liveNvidiaChanging)return;
        liveNvidiaReading=true;
        try
        {
            var snapshot=await Task.Run(() => NvidiaAppControls.Read());
            if(IsDisposed||liveNvidiaChanging)return;
            var m=Msg("nvidiaLive");
            m["app"]=snapshot;
            m["latencyUndo"]=File.Exists(ConfigFile("nvidia-app-latency.txt"));
            m["batteryUndo"]=File.Exists(ConfigFile("nvidia-battery.txt"));
            Post(m);
        }
        finally{liveNvidiaReading=false;}
    }

    private async void ChangeLiveNvidia(string action,int mode)
    {
        if(liveNvidiaChanging)return;
        if(InstalledApps.Running(GameResources.ProcessName))
        {Notify("请退出对局后再改驱动配置。",true);return;}
        liveNvidiaChanging=true;
        PostNvidiaBusy();
        try
        {
            bool battery=action=="batteryOn"||action=="batteryOff"||action=="batteryUndo";
            await Task.Run(() =>
            {
                if (battery) ChangeBattery(action);
                else if(action=="latencyApp"||action=="latencyAppUndo") ChangeAppLatency(action,mode);
            });
            if(!IsDisposed)Notify("已在 NVIDIA 回读确认。",false);
        }
        catch(Exception ex){if(!IsDisposed)Notify(ex.GetBaseException().Message,true);}
        finally
        {
            liveNvidiaChanging=false;
            if(!IsDisposed)
            {
                PostNvidiaBusy();
                RefreshLiveNvidia();
            }
        }
    }

    private void PostNvidiaBusy()
    {
        var message=Msg("nvidiaBusy");
        message["busy"]=liveNvidiaChanging;
        Post(message);
    }

    private void ChangeBattery(string action)
    {
        var before=NvidiaAppControls.Read();
        int value=NvidiaAppControls.Mode(before.battery);
        if(!before.batteryControl || value<0)throw new InvalidOperationException("请打开 NVIDIA App 的图形 → 全局设置。");
        string backup=ConfigFile("nvidia-battery.txt");
        bool enabled=value==1;
        bool initial=enabled;
        var saved=File.Exists(backup)?File.ReadAllLines(backup):null;
        bool expected;
        if(saved!=null && (saved.Length!=2||!Boolean.TryParse(saved[0],out initial)||!Boolean.TryParse(saved[1],out expected)
           ||enabled!=expected))throw new InvalidOperationException("Battery Boost 已被外部修改，未覆盖。");
        if(action=="batteryUndo" && saved==null)return;
        bool target=action=="batteryUndo"?initial:action=="batteryOn";
        if(target!=enabled)NvidiaAppControls.SetBattery(before.battery,target);
        if(action=="batteryUndo")File.Delete(backup);
        else if(target!=enabled)File.WriteAllLines(backup,new[]{initial.ToString(),target.ToString()});
    }

    private void ChangeAppLatency(string action,int mode)
    {
        var before=NvidiaAppControls.Read();
        if(!before.league||!before.latencyControl||String.IsNullOrEmpty(before.latency))
            throw new InvalidOperationException("请将 NVIDIA App 停在英雄联盟程序设置页。");
        string backup=ConfigFile("nvidia-app-latency.txt");
        var saved=File.Exists(backup)?File.ReadAllLines(backup):null;
        int initial=NvidiaAppControls.IsInherited(before.latency)?-1:NvidiaAppControls.Mode(before.latency);
        if(saved!=null &&
            (saved.Length!=2||!Int32.TryParse(saved[0],out initial)||!String.Equals(saved[1],before.latency,StringComparison.Ordinal)))
            throw new InvalidOperationException("当前 NVIDIA 页面或旧值已变化，未覆盖。");
        if(saved==null && initial<0 && !NvidiaAppControls.IsInherited(before.latency))
            throw new InvalidOperationException("当前低延迟取值无法完整还原，未更改。");
        bool undo=action=="latencyAppUndo";
        if(undo&&saved==null)return;
        string actual=NvidiaAppControls.SetLatency(before.latency,undo?initial:mode);
        if(undo)File.Delete(backup);
        else if(!String.Equals(before.latency,actual,StringComparison.Ordinal))File.WriteAllLines(backup,new[]{initial.ToString(),actual});
    }
}
