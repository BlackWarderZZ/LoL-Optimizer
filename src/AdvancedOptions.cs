using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class PreloadWindow
{
    private static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Dictionary<string,string> MouseTools = new Dictionary<string,string>
    {
        {"mouseRazer","Razer Synapse.lnk"}, {"mouseLogi","Logitech G HUB.lnk"}, {"mouseCorsair","iCUE.lnk"},
        {"mouseSteel","SteelSeries GG.lnk"}, {"mouseHyperX","HyperX NGENUITY.lnk"},
        {"mouseAsus","Armoury Crate.lnk"}, {"mouseBenQ","ZOWIE.lnk"}
    };

    private string ConfigFile(string name) { return Path.Combine(DataDir,name); }
    private static string GameExe(string dir) { return dir==null ? null : Path.Combine(dir,GameResources.Executable); }

    private void PostSelfCheck(bool manual)
    {
        string stamp=ConfigFile("self-check.txt");
        bool first=!File.Exists(stamp);
        var m=Msg("selfCheck");
        m["game"]=GameResources.IsGameDirectory(directory.Text);
        m["nvidia"]=InstalledApps.NvidiaSettings()!=null;
        m["nvidiaGpu"]=GpuVendor.HasNvidia();
        m["mouse"]=MouseVendors.Detect();
        Post(m);
        if(first)
        {
            try { Directory.CreateDirectory(DataDir); File.WriteAllText(stamp,Version); }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
        if(first || manual) Notify("已完成本机自检。",false);
    }

    private void ApplyOsd(bool undo)
    {
        if(!InstalledApps.Running("RTSS"))throw new InvalidOperationException("RTSS 未运行");
        string file=ConfigFile("rtss-restore.txt");
        bool current=SystemTweaks.Osd(null), original=current;
        if(File.Exists(file) && !Boolean.TryParse(File.ReadAllText(file),out original))
            throw new InvalidDataException("RTSS 备份格式无效。");
        if(undo)
        {
            if(!File.Exists(file))return;
            if(current!=original)SystemTweaks.Osd(original);
            File.Delete(file);
            return;
        }
        Directory.CreateDirectory(DataDir);
        if(!File.Exists(file))File.WriteAllText(file,original.ToString());
        SystemTweaks.Osd(!current);
    }

    private bool advancedLoading, advancedRefreshPending;
    private int hardwareRequest;
    private DriverPreview hardwareCn, hardwareRiot;
    private string hardwareGame;

    private async void PostAdvanced()
    {
        if(!webReady || IsDisposed)return;
        bool hardware=page==8;
        if(hardware)
        {
            ++hardwareRequest;
            hardwareCn=hardwareRiot=null;
            RefreshLiveNvidia();
        }
        if(advancedLoading)
        {
            advancedRefreshPending=true;
            return;
        }

        string game=directory.Text;
        int targetCn=ui.FpsCn, targetRiot=ui.FpsRiot;
        advancedLoading=true;
        try
        {
            var data=await Task.Run(() => ReadAdvanced(hardware,game,targetCn,targetRiot));
            if(IsDisposed || advancedRefreshPending || (hardware ? page!=8 : page!=3))return;
            if(hardware)
            {
                if(game!=directory.Text){advancedRefreshPending=true;return;}
                hardwareGame=game;
                hardwareCn=(DriverPreview)data["cn"];
                hardwareRiot=(DriverPreview)data["riot"];
                data["cn"]=hardwareCn.FpsInfo();
                data["riot"]=hardwareRiot.FpsInfo();
                data["latencyCn"]=hardwareCn.LatencyInfo();
                data["latencyRiot"]=hardwareRiot.LatencyInfo();
                data["hardwareRequest"]=hardwareRequest;
                data["playing"]=InstalledApps.Running(GameResources.ProcessName);
            }
            Post(data);
        }
        catch(Exception ex){ WebLog.Add("advanced: " + ex.GetBaseException().Message); }
        finally
        {
            advancedLoading=false;
            if(advancedRefreshPending)
            {
                advancedRefreshPending=false;
                if(page==3 || page==8)PostAdvanced();
            }
        }
    }

    private Dictionary<string,object> ReadAdvanced(bool hardware,string game,int targetCn,int targetRiot)
    {
        var m=Msg("advanced");
        if(!hardware)
        {
            ReadPowerSettings(m);
            return m;
        }
        m["battery"]=PowerPlans.BatteryPresent && InstalledApps.Nvidia("NVIDIA App.exe")!=null;
        m["devices"]=MouseVendors.Detect();
        var tools=new List<Dictionary<string,object>>();
        foreach(var entry in MouseTools)
        {
            string path=MouseVendors.Tool(entry.Value);
            if(path!=null) tools.Add(AppRow(entry.Key,"i-sliders",Path.GetFileNameWithoutExtension(entry.Value),path,"在厂商工具里调整轮询率；恢复时选回原档位。"));
        }
        m["mouseTools"]=tools;
        m["cn"]=new DriverPreview { target=targetCn };
        m["riot"]=new DriverPreview { target=targetRiot };
        try
        {
            // One DRS snapshot for both clients and both controls.
            using(var nv=new NvidiaProfiles())
            {
                m["cn"]=ReadDriverState(nv,game,"cn",targetCn,targetRiot);
                m["riot"]=ReadDriverState(nv,game,"riot",targetCn,targetRiot);
            }
        }
        catch(Exception ex){ WebLog.Add("hardware: "+ex.GetBaseException().Message); }
        m["filter"]=FilterInfo(game);
        m["nvidia"]=InstalledApps.NvidiaSettings()!=null;
        m["nvidiaGpu"]=GpuVendor.HasNvidia();
        return m;
    }

    private void ReadPowerSettings(Dictionary<string,object> m)
    {
        try
        {
            var active=PowerPlans.Active();
            m["power"]=new { available=PowerPlans.Available(PowerPlans.High), balanced=PowerPlans.Available(Balanced),
                current=active==PowerPlans.High?"high":active==Balanced?"balanced":"other", mode=PowerPlans.EffectiveMode(),
                restore=File.Exists(ConfigFile("power-restore.txt")) };
        }
        catch { m["power"]=null; }
        m["laptop"]=OemPower.IsLaptop;
        var oemPanel=OemPower.FindPanel();
        m["oemPower"]=oemPanel!=null;
        m["oemPowerName"]=oemPanel==null?null:oemPanel.Name;
    }

    private void ChangePlan(string action)
    {
        if(OemPower.IsLaptop)throw new InvalidOperationException("笔记本请使用厂商性能模式。");
        string file=ConfigFile("power-restore.txt");
        var current=PowerPlans.Active();
        var stored=File.Exists(file)?File.ReadAllLines(file):null;
        Guid original=current;
        if(stored!=null)
        {
            Guid expected;
            if(stored.Length!=2 || !Guid.TryParse(stored[0],out original) ||
                !Guid.TryParse(stored[1],out expected) || (current!=original && current!=expected))
                throw new InvalidOperationException("当前电源计划已被外部修改，未覆盖。");
        }
        if(action=="powerUndo")
        {
            if(stored==null)return;
            if(current!=original)PowerPlans.Set(original);
            File.Delete(file);
            return;
        }
        Guid next=action=="powerHigh"?PowerPlans.High:Balanced;
        if(current==next)return;
        if(!PowerPlans.Available(next))throw new InvalidOperationException("此电脑未提供该电源计划。");
        Directory.CreateDirectory(DataDir);
        File.WriteAllLines(file,new[] {original.ToString("D"),next.ToString("D")});
        try { PowerPlans.Set(next); }
        catch
        {
            if(PowerPlans.Active()==current)
            {
                if(stored==null)File.Delete(file);
                else File.WriteAllLines(file,stored);
            }
            throw;
        }
    }

    private void ApplyHardwareDriver(Dictionary<string,object> message,bool latency)
    {
        try
        {
            string client=Str(message,"id");
            string command=latency?"latency":Str(message,"action");
            int value=Int(message,"value");
            var old=client=="cn"?hardwareCn:client=="riot"?hardwareRiot:null;
            if(page!=8 || old==null || hardwareGame!=directory.Text || Int(message,"request")!=hardwareRequest)
                throw new InvalidOperationException("请刷新驱动设置后再操作。");
            if(command=="fpsTarget")
            {
                DriverFps(command,client,value,old);
                Notify("已保存。",false);
                return;
            }
            if(liveNvidiaChanging || InstalledApps.Running(GameResources.ProcessName))
                throw new InvalidOperationException("请在对局外刷新设置后再操作。");
            if(latency && old.editLatency && old.scope==Str(message,"scope") &&
                (Bool(message,"undo") ? old.undoLatency : value>=0 && value<=2))
                ChangeLatency(old,value,Bool(message,"undo"));
            else if((command=="fpsUndo" && old.undoCap) ||
                (old.editCap && (command=="fpsApply" || command=="fpsOff")))
                DriverFps(command,client,value,old);
            else throw new InvalidOperationException("未选择可用的驱动设置。");
            Notify("设置已应用。",false);
        }
        catch(Exception ex){ Notify(ex.GetBaseException().Message,true); }
        finally{ if(page==8)PostAdvanced(); }
    }

    // Both clients resolve to the same driver profile (the usual "League of Legends" one): one setting serves both.
    private static bool SharedProfile(NvidiaProfiles nv,string game)
    {
        var cn=nv.Read(GameExe(ClientDiagnostics.Find(game,false)));
        var riot=nv.Read(GameExe(ClientDiagnostics.Find(game,true)));
        return cn!=null && riot!=null && cn.Handle==riot.Handle;
    }

    private static NvidiaProfiles.Profile ResolveProfile(NvidiaProfiles nv,string game,string client,out bool isolated)
    {
        bool riot=client=="riot";
        string exe=GameExe(ClientDiagnostics.Find(game,riot));
        var profile=nv.Read(exe);
        var other=nv.Read(GameExe(ClientDiagnostics.Find(game,!riot)));
        isolated=profile!=null && profile.Apps==1 && Path.IsPathRooted(profile.App) &&
            String.Equals(profile.App,exe,StringComparison.OrdinalIgnoreCase) &&
            (other==null || profile.Handle!=other.Handle);
        return profile;
    }

    private static bool OwnsFps(string[] state,NvidiaProfiles.Profile profile)
    {
        int expected;
        return state!=null && state.Length==4 && state[0]==profile.Name &&
            String.Equals(state[1],profile.App,StringComparison.OrdinalIgnoreCase) &&
            Int32.TryParse(state[3],out expected) && profile.Override && expected==profile.Value;
    }

    private void DriverFps(string command,string client,int value,DriverPreview preview)
    {
        if(client!="cn" && client!="riot")return;
        if(command=="fpsOff")value=0;
        else if(command!="fpsUndo" && (value<20||value>1000))throw new InvalidOperationException("请输入 20 至 1000 FPS。");
        if(command=="fpsTarget")
        {
            if(client=="cn")ui.FpsCn=value;else ui.FpsRiot=value;
            ui.Save();
            return;
        }

        if(InstalledApps.Running(GameResources.ProcessName))throw new InvalidOperationException("请退出对局后再改驱动配置。");
        using(var nv=new NvidiaProfiles())
        {
            preview.RequireSameProfile(ReadDriverState(nv,directory.Text,client,ui.FpsCn,ui.FpsRiot));
            bool isolated;
            var profile=ResolveProfile(nv,directory.Text,client,out isolated);
            if(profile==null)throw new InvalidOperationException("没有找到英雄联盟的 NVIDIA 驱动配置，请先在 NVIDIA App 中打开一次游戏的程序设置。");
            bool shared=!isolated && SharedProfile(nv,directory.Text);
            if(!isolated && !shared)throw new InvalidOperationException("驱动配置未独立绑定此客户端，请在 NVIDIA App 中核对。");
            string file=ConfigFile("fps-"+(shared?"shared":client)+"-restore.txt");
            var state=File.Exists(file)?File.ReadAllLines(file):null;
            int? original=profile.Override?(int?)profile.Value:null;
            // A deliberate new apply after refresh starts from the external value.
            // Undo must never use an unrelated or obsolete backup.
            if(OwnsFps(state,profile))
                original=state[2]=="inherit"?(int?)null:Int32.Parse(state[2],CultureInfo.InvariantCulture);
            else if(state!=null && command=="fpsUndo")
                throw new InvalidOperationException("驱动配置发生外部变化，未覆盖。");
            if(command=="fpsUndo")
            {
                if(state==null)return;
                nv.Write(profile,original);
                VerifyFps(client,original);
                File.Delete(file);
                return;
            }
            if(profile.Override && profile.Value==value)return;
            Directory.CreateDirectory(DataDir);
            File.WriteAllLines(file,new[]{profile.Name,profile.App,original.HasValue?original.Value.ToString(CultureInfo.InvariantCulture):"inherit",
                value.ToString(CultureInfo.InvariantCulture)});
            try {nv.Write(profile,value);VerifyFps(client,value);}
            catch
            {
                using(var read=new NvidiaProfiles())
                {
                    bool stillIsolated;
                    var current=ResolveProfile(read,directory.Text,client,out stillIsolated);
                    if(current!=null && current.Handle==profile.Handle && current.Override==profile.Override && current.Value==profile.Value)
                    {
                        if(state==null)File.Delete(file);else File.WriteAllLines(file,state);
                    }
                }
                throw;
            }
        }
    }

    private void VerifyFps(string client,int? expected)
    {
        using(var nv=new NvidiaProfiles())
        {
            bool isolated;
            var result=ResolveProfile(nv,directory.Text,client,out isolated);
            if(result==null || result.Override!=expected.HasValue || (expected.HasValue && result.Value!=expected.Value))
                throw new InvalidOperationException("驱动回读与预期不一致，请在 NVIDIA App 核对。");
        }
    }
}
