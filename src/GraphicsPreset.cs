using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class PreloadWindow
{
    private void PostGraphicsPreset()
    {
        var rows=SystemRows().Where(row =>
        {
            string id=(string)row["id"];
            return id=="fso" || id=="windowed" || id=="gpu";
        }).ToArray();
        var m=Msg("graphicsPreset");
        m["path"]=directory.Text;
        m["rows"]=rows;
        m["canApply"]=rows.All(row => (bool)row["enabled"]);
        m["canUndo"]=rows.Any(row => (bool)row["saved"]);
        Post(m);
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
