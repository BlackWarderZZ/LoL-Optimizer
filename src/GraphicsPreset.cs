using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

internal sealed partial class PreloadWindow
{
    private int graphicsRequest;
    private DriverPreview driverPreview;

    private async void PostGraphicsPreset()
    {
        int request = ++graphicsRequest;
        driverPreview = null;
        string game = directory.Text;
        var rows=SystemRows().Where(row =>
        {
            string id=(string)row["id"];
            return id=="fso" || id=="windowed" || id=="gpu";
        }).ToArray();
        var m=Msg("graphicsPreset");
        m["path"]=game;
        m["rows"]=rows;
        bool playing=InstalledApps.Running(GameResources.ProcessName);
        m["playing"]=playing;
        m["canApply"]=GameResources.IsGameDirectory(game) && rows.Length==3 && rows.All(row => (bool)row["enabled"]);
        m["canUndo"]=!playing && rows.Any(row => (bool)row["saved"]);
        Post(m);
        int cn=ui.FpsCn, riot=ui.FpsRiot;
        var info=Msg("presetDriver");
        info["path"]=game;
        info["request"]=request;
        try
        {
            var preview = await Task.Run(() => {
                try { info["recent"]=MatchReports.RecentGraphics(DataDir).Take(4).ToArray(); }
                catch (Exception) { info["recent"]=new object[0]; }
                return ReadDriverPreview(game,cn,riot);
            });
            if(IsDisposed || request!=graphicsRequest || game!=directory.Text || page!=7)return;
            driverPreview=preview;
            info["driver"]=preview;
        }
        catch(Exception ex)
        {
            if(IsDisposed || request!=graphicsRequest || game!=directory.Text || page!=7)return;
            WebLog.Add("preset: " + ex.GetBaseException().Message);
        }
        Post(info);
    }

    private sealed class DriverPreview
    {
        public string version, client, scope, profile;
        public int? cap, latency;
        public int target;
        public bool editCap, editLatency, undoCap, undoLatency;
        // Keep raw ownership private. Equal effective values can have different restore behavior.
        internal string latencySettings;
        internal bool capOverride;
    }

    private DriverPreview ReadDriverPreview(string game,int cn,int riot)
    {
        var d=new DriverPreview();
        using(var nv=new NvidiaProfiles())
        {
            d.version=nv.DriverVersion();
            if (!GameResources.IsGameDirectory(game)) return d;
            var p=nv.Read(GameExe(game));
            if (p==null) return d;
            d.profile=p.Name;
            d.cap=p.Value;
            d.capOverride=p.Override;
            if (NvidiaProfiles.SeesInternal)
            {
                var raw=LatencyIds.Select(id=>nv.ReadValue(p,id)).ToArray();
                d.latencySettings=String.Join("/",raw.Select(v=>v.Origin+":"+v.Effective+":"+v.Custom));
                var values=raw.Select(v=>v.Origin<0?-1:v.Effective).ToArray();
                d.latency=LatencyMode(values[0],values[1],values[2]);
            }
            // Resolve the exact directory shown on this page, independent of the hardware tab.
            if (String.Equals(game,ClientDiagnostics.Find(game,false),StringComparison.OrdinalIgnoreCase)) d.client="cn";
            else if (String.Equals(game,ClientDiagnostics.Find(game,true),StringComparison.OrdinalIgnoreCase)) d.client="riot";
            else return d;
            bool isolated;
            var matched=ResolveProfile(nv,game,d.client,out isolated);
            if(matched==null || matched.Handle!=p.Handle) return d;
            bool shared=SharedProfile(nv,game);
            d.scope=shared?"shared":"current";
            d.target=d.client=="riot"?riot:cn;
            d.editCap=(isolated || shared) && IsLolProfile(p);
            d.editLatency=NvidiaProfiles.SeesInternal && IsLolProfile(p);
            d.undoCap=d.editCap && System.IO.File.Exists(ConfigFile("fps-"+(shared?"shared":d.client)+"-restore.txt"));
            d.undoLatency=d.editLatency && System.IO.File.Exists(LatencyFile(d.client,d.scope));
            return d;
        }
    }

    private void ApplyPresetDriver(Dictionary<string,object> message)
    {
        try
        {
            var old=driverPreview;
            if(page!=7 || old==null || Int(message,"request")!=graphicsRequest ||
                Str(message,"path")!=directory.Text || liveNvidiaChanging || InstalledApps.Running(GameResources.ProcessName))
                throw new InvalidOperationException("请在对局外刷新设置后再操作。");
            var d=ReadDriverPreview(directory.Text,ui.FpsCn,ui.FpsRiot);
            if(d.client==null || old.client!=d.client || old.profile!=d.profile || old.scope!=d.scope ||
                old.version!=d.version || old.cap!=d.cap || old.capOverride!=d.capOverride ||
                old.latencySettings!=d.latencySettings || old.target!=d.target ||
                old.undoCap!=d.undoCap || old.undoLatency!=d.undoLatency)
                throw new InvalidOperationException("驱动配置发生外部变化，未覆盖。");
            string action=Str(message,"action");
            if((action=="fpsUndo" && d.undoCap) || ((action=="fpsOff" || action=="fpsApply") && d.editCap))
                DriverFps(action,d.client,d.target);
            else if(action=="latencyUndo" && d.undoLatency)
                ChangeLatency(d.client,0,true,d.scope);
            else if(d.editLatency && (action=="latency0" || action=="latency1" || action=="latency2"))
                ChangeLatency(d.client,action[7]-'0',false,d.scope);
            else throw new InvalidOperationException("未选择可用的驱动设置。");
            Notify("设置已应用。",false);
        }
        catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
        finally { if(page==7)PostGraphicsPreset(); }
    }

    private void ApplyGraphicsPreset(string path,bool undo)
    {
        try
        {
            if(!String.Equals(path,directory.Text,StringComparison.OrdinalIgnoreCase)||!GameResources.IsGameDirectory(path))
                throw new InvalidOperationException("游戏目录已变化，请核对预览后再操作。");
            if(InstalledApps.Running(GameResources.ProcessName))
                throw new InvalidOperationException("请退出对局后再应用或还原。");
            SystemRows();
            var failures=ChangeGraphicsPreset(compat,gpu,undo);
            if(failures.Count!=0)Notify(String.Join("；",failures),true);
            else Notify(undo?"已还原 Windows 图形与兼容性设置。":"已确认三项 Windows 设置开启，下次进局生效。",false);
        }
        catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
        finally{PostGraphicsPreset();}
    }

    internal static List<string> ChangeGraphicsPreset(LocalOption compatibility,LocalOption graphics,bool undo)
    {
        var failures=new List<string>();
        try
        {
            if(undo)compatibility.Restore();
            else compatibility.Change(flags => SystemTweaks.Has(flags)?flags:SystemTweaks.Flip(flags));
        }
        catch(Exception ex){failures.Add("全屏优化未确认。"+ex.GetBaseException().Message);}
        try
        {
            if(undo)graphics.Restore();
            else graphics.Change(raw =>
            {
                if(LocalOption.Get(raw,"SwapEffectUpgradeEnable")!="1")raw=LocalOption.Set(raw,"SwapEffectUpgradeEnable","1");
                if(LocalOption.Get(raw,"GpuPreference")!="2")raw=LocalOption.Set(raw,"GpuPreference","2");
                return raw;
            });
        }
        catch(Exception ex){failures.Add("图形设置未确认。"+ex.GetBaseException().Message);}
        return failures;
    }
}
