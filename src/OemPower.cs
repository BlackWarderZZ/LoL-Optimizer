using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;

internal static class OemPower
{
    internal sealed class Panel
    {
        internal readonly string Name, Target;
        internal Panel(string name, string target) { Name=name; Target=target; }
    }

    private static readonly Lazy<bool> Portable = new Lazy<bool>(DetectPortable);
    private static readonly string[] PanelNames = {
        "Lenovo Vantage", "Lenovo Legion Space", "Armoury Crate", "MyASUS", "OMEN Gaming Hub",
        "Alienware Command Center", "Dell Power Manager", "MSI Center", "MSI Center Pro", "Dragon Center",
        "NitroSense", "PredatorSense", "AcerSense", "GIGABYTE Control Center", "AORUS Control Center",
        "COLORFUL Control Center", "Control Center 3.0", "Gaming Center", "Control Center"
    };

    internal static bool IsLaptop { get { return Portable.Value; } }

    internal static bool? PortableChassis(ushort[] types)
    {
        if(types==null)return null;
        if(types.Any(type => type==8 || type==9 || type==10 || type==14 || type==30 || type==31 || type==32))return true;
        if(types.Any(type => (type>=3 && type<=7) || type==13 || type==15 || type==23 || type==34 || type==35 || type==36))return false;
        return null;
    }

    private static bool DetectPortable()
    {
        try
        {
            using(var query = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
            {
                query.Options.Timeout=TimeSpan.FromSeconds(2);
                bool desktop=false;
                using(var result=query.Get())
                foreach(ManagementObject entry in result)
                using(entry)
                {
                    bool? portable=PortableChassis(entry["ChassisTypes"] as ushort[]);
                    if(portable==true)return true;
                    if(portable==false)desktop=true;
                }
                if(desktop)return false;
            }
        }
        catch(ManagementException) { }
        catch(System.Runtime.InteropServices.COMException) { }
        catch(UnauthorizedAccessException) { }
        return PowerPlans.BatteryPresent;
    }

    internal static Panel FindPanel()
    {
        if(!IsLaptop)return null;
        string colorful=Path.Combine(InstalledApps.Program32,@"ControlCenter\CClnk.exe");
        if(File.Exists(colorful))return new Panel("Control Center",colorful);
        foreach(string name in PanelNames)
        {
            string link=MouseVendors.Tool(name+".lnk");
            if(link!=null)return new Panel(name,link);
        }
        // Microsoft Store apps may have an AppsFolder entry without a Start Menu shortcut.
        try
        {
            const BindingFlags call=BindingFlags.InvokeMethod;
            const BindingFlags read=BindingFlags.GetProperty;
            var shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            var folder=shell.GetType().InvokeMember("NameSpace",call,null,shell,new object[]{"shell:AppsFolder"});
            if(folder==null)return null;
            var items=folder.GetType().InvokeMember("Items",call,null,folder,null);
            if(items==null)return null;
            var itemsType=items.GetType();
            int count=Convert.ToInt32(itemsType.InvokeMember("Count",read,null,items,null));
            for(int i=0;i<count;i++)
            {
                var item=itemsType.InvokeMember("Item",call,null,items,new object[]{i});
                if(item==null)continue;
                string name=item.GetType().InvokeMember("Name",read,null,item,null) as string;
                if(!PanelNames.Contains(name,StringComparer.OrdinalIgnoreCase))continue;
                string appId=item.GetType().InvokeMember("Path",read,null,item,null) as string;
                if(!String.IsNullOrWhiteSpace(appId) && appId.Contains("!") && !Path.IsPathRooted(appId) &&
                    appId.IndexOfAny(new[]{'"','\r','\n'})<0)
                    return new Panel(name,"shell:AppsFolder\\"+appId);
            }
        }
        catch(Exception) { }
        return null;
    }

    internal static void Open()
    {
        var panel=FindPanel();
        if(panel==null)throw new InvalidOperationException("未找到笔记本厂商控制面板。");
        if(panel.Target.StartsWith("shell:AppsFolder\\",StringComparison.Ordinal))
            Process.Start("explorer.exe", "\""+panel.Target+"\"");
        else InstalledApps.Open(panel.Target);
    }
}
