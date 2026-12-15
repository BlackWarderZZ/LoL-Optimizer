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
                    var values=LatencyIds.Select(id=>nv.ReadValue(p,id)).ToArray();
                    int[] raw=values.Select(v=>v.Origin<0?-1:v.Effective).ToArray();
                    int mode=LatencyMode(raw[0],raw[1],raw[2]);
                    return new { mode, scope, support=NvidiaProfiles.SeesInternal && IsLolProfile(p), restore=File.Exists(LatencyFile(client,scope)), profile=p.Name,
                        raw=String.Join("/",raw) };
                }
            }
        }
        catch(Exception) {}
        return new {mode=-1,scope="missing",support=false,restore=false,profile="",raw=""};
    }

    // -1: the game has no setting of its own. -2: a combination NVIDIA's own pages do not write.
    private static int LatencyMode(int mode,int ultra,int queue)
    {
        if(mode<0 && ultra<=0)return -1;
        bool known=mode>=0 && mode<=2 && Math.Max(ultra,0)==(mode==2?1:0) && (mode==0 || queue==1);
        return known?mode:-2;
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
            if(!NvidiaProfiles.SeesInternal)
                throw new InvalidOperationException("当前驱动版本不支持在这里修改低延迟，请在 NVIDIA 设置里修改。");
            var before=current.Select(v=>v.Custom).ToArray();
            var saved=File.Exists(file)?File.ReadAllLines(file):null;
            var baseline=before;
            if(saved!=null)
            {
                bool ours=saved.Length==4&&saved[0]==profile.Name&&saved[1]==profile.App&&saved[3]==EncodeLatency(before);
                if(undo&&!ours)throw new InvalidOperationException("驱动设置已被外部修改，未覆盖。");
                // Changed in NVIDIA's own settings since: that value is what a later restore should return to.
                if(ours)baseline=DecodeLatency(saved[2]);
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
