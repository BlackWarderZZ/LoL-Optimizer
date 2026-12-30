using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

internal sealed partial class PreloadWindow
{
    private int graphicsRequest;
    private string presetCompat, presetGpu;
    private bool? presetWindowed;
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
        presetCompat=ReadOption(compat);
        presetGpu=ReadOption(gpu);
        presetWindowed=SystemTweaks.WindowedPreference();
        m["request"]=request;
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
        internal string latencySettings, path, app, raw;
        internal bool capOverride, isolated;
        internal string[] fpsBackup=new string[0], latencyBackup=new string[0];

        internal object FpsInfo()
        {
            return new { target, fps=cap, profile, isolated, shared=scope=="shared", restore=undoCap, editCap };
        }

        internal object LatencyInfo()
        {
            return new { mode=latency, scope, support=editLatency, restore=undoLatency, profile, raw };
        }

        internal void RequireSameProfile(DriverPreview current)
        {
            if(current.client==null || client!=current.client || path!=current.path || app!=current.app ||
                profile!=current.profile || scope!=current.scope || version!=current.version ||
                cap!=current.cap || capOverride!=current.capOverride || latencySettings!=current.latencySettings ||
                target!=current.target || undoCap!=current.undoCap || undoLatency!=current.undoLatency ||
                editCap!=current.editCap || editLatency!=current.editLatency ||
                !fpsBackup.SequenceEqual(current.fpsBackup) || !latencyBackup.SequenceEqual(current.latencyBackup))
                throw new InvalidOperationException("驱动配置发生外部变化，未覆盖。");
        }
    }

    private DriverPreview ReadDriverPreview(string game,int cn,int riot)
    {
        string client=null;
        if(GameResources.IsGameDirectory(game))
        {
            if(String.Equals(game,ClientDiagnostics.Find(game,false),StringComparison.OrdinalIgnoreCase)) client="cn";
            else if(String.Equals(game,ClientDiagnostics.Find(game,true),StringComparison.OrdinalIgnoreCase)) client="riot";
        }
        using(var nv=new NvidiaProfiles())
            return ReadDriverState(nv,game,client,cn,riot);
    }

    private DriverPreview ReadDriverState(NvidiaProfiles nv,string game,string client,int cn,int riot)
    {
        var d=new DriverPreview { client=client, target=client=="riot"?riot:cn, version=nv.DriverVersion(),
            path=client==null?game:ClientDiagnostics.Find(game,client=="riot") };
        if(!GameResources.IsGameDirectory(d.path))return d;
        var p=nv.Read(GameExe(d.path));
        if(p==null)return d;
        d.app=p.App;
        d.profile=p.Name;
        d.cap=p.Value;
        d.capOverride=p.Override;
        int?[] custom=null;
        if(NvidiaProfiles.SeesInternal)
        {
            var raw=LatencyIds.Select(id=>nv.ReadValue(p,id)).ToArray();
            custom=raw.Select(v=>v.Custom).ToArray();
            d.latencySettings=String.Join("/",raw.Select(v=>v.Origin+":"+v.Effective+":"+v.Custom));
            var values=raw.Select(v=>v.Origin<0?-1:v.Effective).ToArray();
            d.raw=String.Join("/",values);
            d.latency=LatencyMode(values[0],values[1],values[2]);
        }
        if(client==null)return d;
        var other=nv.Read(GameExe(ClientDiagnostics.Find(game,client!="riot")));
        bool shared=other!=null && other.Handle==p.Handle;
        d.isolated=!shared && p.Apps==1 && String.Equals(p.App,GameExe(d.path),StringComparison.OrdinalIgnoreCase);
        d.scope=shared?"shared":"current";
        // A shared profile exposes a single target on the hardware page. Preserve the separate Riot preference.
        if(shared)d.target=cn;
        d.editCap=(d.isolated || shared) && IsLolProfile(p);
        d.editLatency=NvidiaProfiles.SeesInternal && IsLolProfile(p);
        string fpsPath=ConfigFile("fps-"+(shared?"shared":client)+"-restore.txt");
        string latencyPath=LatencyFile(client,d.scope);
        d.fpsBackup=File.Exists(fpsPath)?File.ReadAllLines(fpsPath):new string[0];
        d.latencyBackup=File.Exists(latencyPath)?File.ReadAllLines(latencyPath):new string[0];
        d.undoCap=d.editCap && OwnsFps(d.fpsBackup,p);
        d.undoLatency=d.editLatency && OwnsLatency(d.latencyBackup,p,custom);
        return d;
    }

    private void ApplyPresetDriver(Dictionary<string,object> message)
    {
        try
        {
            var d=driverPreview;
            if(page!=7 || d==null || Int(message,"request")!=graphicsRequest ||
                Str(message,"path")!=directory.Text || liveNvidiaChanging || InstalledApps.Running(GameResources.ProcessName))
                throw new InvalidOperationException("请在对局外刷新设置后再操作。");
            string action=Str(message,"action");
            if((action=="fpsUndo" && d.undoCap) || ((action=="fpsOff" || action=="fpsApply") && d.editCap))
                DriverFps(action,d.client,d.target,d);
            else if(action=="latencyUndo" && d.undoLatency)
                ChangeLatency(d,0,true);
            else if(d.editLatency && (action=="latency0" || action=="latency1" || action=="latency2"))
                ChangeLatency(d,action[7]-'0',false);
            else throw new InvalidOperationException("未选择可用的驱动设置。");
            Notify("设置已应用。",false);
        }
        catch(Exception ex){Notify(ex.GetBaseException().Message,true);}
        finally { if(page==7)PostGraphicsPreset(); }
    }

    private void ApplyGraphicsPreset(string path,bool undo,int request)
    {
        try
        {
            if(page!=7 || request!=graphicsRequest || !String.Equals(path,directory.Text,StringComparison.OrdinalIgnoreCase)||!GameResources.IsGameDirectory(path))
                throw new InvalidOperationException("游戏目录已变化，请核对预览后再操作。");
            if(InstalledApps.Running(GameResources.ProcessName))
                throw new InvalidOperationException("请退出对局后再应用或还原。");
            SystemRows();
            if(!undo && (ReadOption(compat)!=presetCompat || ReadOption(gpu)!=presetGpu || presetWindowed!=SystemTweaks.WindowedPreference()))
                throw new InvalidOperationException("设置或游戏目录已变化，请核对后再操作。");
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
                if(!SystemTweaks.WindowedOn(raw,SystemTweaks.WindowedPreference()))raw=LocalOption.Set(raw,"SwapEffectUpgradeEnable","1");
                if(LocalOption.Get(raw,"GpuPreference")!="2")raw=LocalOption.Set(raw,"GpuPreference","2");
                return raw;
            });
        }
        catch(Exception ex){failures.Add("图形设置未确认。"+ex.GetBaseException().Message);}
        return failures;
    }
}
