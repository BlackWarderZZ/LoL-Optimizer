using System;
using System.Globalization;
using System.IO;
using System.Linq;

internal sealed partial class PreloadWindow
{
    // Public DRS transport. The Mode/Ultra IDs come from Profile Inspector's community database.
    private static readonly uint[] LatencyIds={0x0005f543,0x10835000,0x007ba09e};

    private NvidiaProfiles.Profile LatencyProfile(NvidiaProfiles nv,string game,string client,out string scope)
    {
        bool isolated;
        var current=ResolveProfile(nv,game,client,out isolated);
        var other=ResolveProfile(nv,game,client=="cn"?"riot":"cn",out isolated);
        scope=current==null?"missing":other!=null&&current.Handle==other.Handle?"shared":"current";
        return current;
    }

    private object LatencyInfo(string game,string client)
    {
        try
        {
            using(var nv=new NvidiaProfiles())
            {
                string scope;
                var p=LatencyProfile(nv,game,client,out scope);
                if(p!=null)
                {
                    var modeValue=nv.ReadValue(p,LatencyIds[0]);
                    var ultraValue=nv.ReadValue(p,LatencyIds[1]);
                    var queueValue=nv.ReadValue(p,LatencyIds[2]);
                    int mode=modeValue.Origin<0?-1:modeValue.Effective;
                    int ultra=ultraValue.Origin<0?-1:ultraValue.Effective;
                    int queue=queueValue.Origin<0?-1:queueValue.Effective;
                    bool valid=RecognizedLatency(mode,ultra,queue);
                    return new { mode, scope, support=valid && IsLolProfile(p), restore=File.Exists(LatencyFile(client,scope)), profile=p.Name,
                        raw=mode+"/"+ultra+"/"+queue };
                }
            }
        }
        catch(Exception) {}
        return new {mode=-1,scope="missing",support=false,restore=false,profile="",raw=""};
    }

    // The driver can inherit a one-frame queue limit even with Low Latency Mode off.
    private static bool RecognizedLatency(int mode,int ultra,int queue)
    {
        return mode>=0 && mode<=2 && ultra==(mode==2?1:0) && (queue==1 || (mode==0 && queue==0));
    }

    private static bool IsLolProfile(NvidiaProfiles.Profile p)
    {
        return p.Apps>0 && String.Equals(Path.GetFileName(p.App),"league of legends.exe",StringComparison.OrdinalIgnoreCase) &&
            p.Name.IndexOf("League of Legends",StringComparison.OrdinalIgnoreCase)>=0;
    }

    private string LatencyFile(string client,string scope) {return ConfigFile("latency-"+(scope=="shared"?"shared":client)+"-restore.txt");}
    private static string EncodeLatency(int?[] values) {return String.Join(",",values.Select(v=>v.HasValue?v.Value.ToString(CultureInfo.InvariantCulture):"-"));}
    private static int?[] DecodeLatency(string data)
    {
        var items=data.Split(',');
        if(items.Length!=LatencyIds.Length)throw new InvalidDataException("低延迟备份格式无效。");
        return items.Select(v=>v=="-"?(int?)null:Int32.Parse(v,CultureInfo.InvariantCulture)).ToArray();
    }

    private void ChangeLatency(string client,int mode,bool undo,string declaredScope)
    {
        if((client!="cn"&&client!="riot")||(!undo&&(mode<0||mode>2)))return;
        if(InstalledApps.Running(GameResources.ProcessName))throw new InvalidOperationException("请退出对局后再改驱动配置。");
        using(var nv=new NvidiaProfiles())
        {
            string scope;
            var profile=LatencyProfile(nv,directory.Text,client,out scope);
            if(profile==null || !IsLolProfile(profile) || scope!=declaredScope)
                throw new InvalidOperationException("驱动配置范围已变化，请重新读取后再改。");
            string file=LatencyFile(client,scope);
            var current=LatencyIds.Select(id=>nv.ReadValue(profile,id)).ToArray();
            int modeNow=current[0].Effective;
            if(!undo && (current.Any(item=>item.Origin<0) || !RecognizedLatency(modeNow,current[1].Effective,current[2].Effective)))
                throw new InvalidOperationException("驱动返回了未验证的低延迟组合，未写入。");
            var before=current.Select(v=>v.Custom).ToArray();
            var saved=File.Exists(file)?File.ReadAllLines(file):null;
            var baseline=before;
            if(saved!=null)
            {
                if(saved.Length!=4||saved[0]!=profile.Name||saved[1]!=profile.App||saved[3]!=EncodeLatency(before))
                    throw new InvalidOperationException("驱动设置已被外部修改，未覆盖。");
                baseline=DecodeLatency(saved[2]);
            }
            if(undo && saved==null)return;
            var next=undo?baseline:new int?[]{mode,mode==2?1:0,mode==0?0:1};
            if(!undo && next.SequenceEqual(before))return;
            if(!undo)
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllLines(file,new[]{profile.Name,profile.App,EncodeLatency(baseline),EncodeLatency(next)});
            }
            try
            {
                for(int i=0;i<LatencyIds.Length;i++) nv.SetValue(profile,LatencyIds[i],next[i]);
                nv.Save();
            }
            catch
            {
                using(var read=new NvidiaProfiles())
                {
                    string nowScope;
                    var now=LatencyProfile(read,directory.Text,client,out nowScope);
                    if(!undo&&now!=null&&nowScope==scope&&EncodeLatency(LatencyIds.Select(id=>read.ReadValue(now,id).Custom).ToArray())==EncodeLatency(before))
                    {
                        if(saved==null)File.Delete(file);else File.WriteAllLines(file,saved);
                    }
                }
                throw;
            }
            using(var read=new NvidiaProfiles())
            {
                string nowScope;
                var now=LatencyProfile(read,directory.Text,client,out nowScope);
                if(now==null||nowScope!=scope||!LatencyIds.Select(id=>read.ReadValue(now,id).Custom).SequenceEqual(next))
                    throw new InvalidOperationException("低延迟设置回读不一致，请在 NVIDIA 中核对。");
            }
            if(undo)File.Delete(file);
        }
    }
}
