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

    private async void PostAdvanced()
    {
        if(!webReady || IsDisposed)return;
        bool hardware=page==8;
        if(hardware)RefreshLiveNvidia();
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
            if(!IsDisposed)Post(data);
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
        m["cn"]=FpsData(game,"cn",targetCn);
        m["riot"]=FpsData(game,"riot",targetRiot);
        m["latencyCn"]=LatencyInfo(game,"cn");
        m["latencyRiot"]=LatencyInfo(game,"riot");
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

    private object FpsData(string game,string client,int target)
    {
        try
        {
            using(var nv=new NvidiaProfiles())
            {
                bool isolated;
                var profile=ResolveProfile(nv,game,client,out isolated);
                bool shared=!isolated && SharedProfile(nv,game);
                if(profile!=null)
                    return new { target, fps=(int?)profile.Value, profile=profile.Name, isolated, shared,
                        restore=File.Exists(ConfigFile("fps-"+(shared?"shared":client)+"-restore.txt")) };
            }
        }
        catch (Exception) { }
        return new { target, fps=(int?)null, profile="", isolated=false, shared=false, restore=false };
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

    private void DriverFps(string command,string client,int value)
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
            bool isolated;
            var profile=ResolveProfile(nv,directory.Text,client,out isolated);
            if(profile==null)throw new InvalidOperationException("没有找到英雄联盟的 NVIDIA 驱动配置，请先在 NVIDIA App 中打开一次游戏的程序设置。");
            bool shared=!isolated && SharedProfile(nv,directory.Text);
            if(!isolated && !shared)throw new InvalidOperationException("驱动配置未独立绑定此客户端，请在 NVIDIA App 中核对。");
            string file=ConfigFile("fps-"+(shared?"shared":client)+"-restore.txt");
            var state=File.Exists(file)?File.ReadAllLines(file):null;
            int? original=profile.Override?(int?)profile.Value:null;
            if(state!=null)
            {
                int expected;
                if(state.Length!=4 || state[0]!=profile.Name ||
                    !String.Equals(state[1],profile.App,StringComparison.OrdinalIgnoreCase) ||
                    !Int32.TryParse(state[3],out expected) || !profile.Override || expected!=profile.Value)
                    throw new InvalidOperationException("驱动配置发生外部变化，未覆盖。");
                original=state[2]=="inherit"?(int?)null:Int32.Parse(state[2],CultureInfo.InvariantCulture);
            }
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
