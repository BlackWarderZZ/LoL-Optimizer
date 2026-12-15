using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;

// Read the official application's accessibility controls. No private config files are edited.
internal static class NvidiaAppControls
{
    internal sealed class Snapshot { public bool league; public string latency,battery; public bool latencyControl,batteryControl,batteryGlobal; }
    private static AutomationElement Root()
    {
        string expected=InstalledApps.Nvidia("NVIDIA App.exe");
        if(expected==null)return null;
        foreach(var p in Process.GetProcessesByName("NVIDIA App"))
        using(p)
        {
            if(p.MainWindowHandle==IntPtr.Zero)continue;
            try
            {
                var info=ProcessInspector.Read(p.Id);
                if(info.Running&&String.Equals(expected,info.Path,StringComparison.OrdinalIgnoreCase))
                    return AutomationElement.FromHandle(p.MainWindowHandle);
            }
            catch(System.ComponentModel.Win32Exception) {}
            catch(InvalidOperationException) {}
        }
        return null;
    }

    private static AutomationElement Find(AutomationElement root,string id)
    {
        return root==null?null:root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id));
    }

    private static int Index(string text)
    {
        if(String.IsNullOrEmpty(text))return -1;
        string value=text.Trim();
        if(value.Equals("Ultra",StringComparison.OrdinalIgnoreCase)||value=="超高"||value=="ウルトラ")return 2;
        if(value.Equals("On (Default)",StringComparison.OrdinalIgnoreCase)||value.Equals("On",StringComparison.OrdinalIgnoreCase)||value=="开启"||value=="開啟"||value=="オン")return 1;
        if(value.Equals("Off",StringComparison.OrdinalIgnoreCase)||value=="关闭"||value=="關閉"||value=="オフ")return 0;
        return -1;
    }

    private static bool League(AutomationElement root)
    {
        if(root==null)return false;
        // The graphics detail heading is a text node; sidebar game entries are buttons.
        return root.FindFirst(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
            new OrCondition(new PropertyCondition(AutomationElement.NameProperty,"League of Legends"),
                new PropertyCondition(AutomationElement.NameProperty,"英雄联盟"),
                new PropertyCondition(AutomationElement.NameProperty,"英雄聯盟"))))!=null;
    }

    private static AutomationElement ValueButton(AutomationElement row)
    {
        if(row==null)return null;
        var children=row.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
        for(int i=children.Count-1;i>=0;i--)
        {
            var candidate=children[i];
            string name=candidate.Current.Name;
            if(Index(name)>=0 || (!String.IsNullOrEmpty(name) && (name.StartsWith("Global",StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("全局") || name.StartsWith("全域") || name.StartsWith("グローバル"))))return candidate;
        }
        return null;
    }

    internal static Snapshot Read()
    {
        try
        {
            var root=Root();
            var global=GlobalPane(root);
            bool league=global==null&&League(root);
            var latency=league?ValueButton(Find(root,"LowLatencyMode")):null;
            var battery=ValueButton(Find(global??(league?root:null),"BatteryBoost"));
            return new Snapshot {league=league,latency=latency==null?null:latency.Current.Name,
                battery=battery==null?null:battery.Current.Name,latencyControl=CanChange(latency),
                batteryGlobal=global!=null,batteryControl=global!=null&&CanChange(battery)&&Index(battery.Current.Name)>=0};
        }
        catch(Exception){return new Snapshot();}
    }

    internal static string SetLatency(string expected,int mode)
    {
        if(mode < -1 || mode>2)throw new ArgumentOutOfRangeException("mode");
        return SetOption(expected,mode,false);
    }

    internal static string SetBattery(string expected,bool enabled)
    {
        return SetOption(expected,enabled?1:0,true);
    }

    private static AutomationElement GlobalPane(AutomationElement root)
    {
        var pane=Find(root,"mat-tab-content-0-1");
        return pane!=null&&!pane.Current.IsOffscreen?pane:null;
    }

    private static bool CanChange(AutomationElement button)
    {
        object pattern;
        return button!=null&&button.Current.IsEnabled&&!button.Current.IsOffscreen&&
            (button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out pattern)||button.TryGetCurrentPattern(InvokePattern.Pattern,out pattern));
    }

    private static string SetOption(string expected,int mode,bool battery)
    {
        var root=Root();
        var scope=battery?GlobalPane(root):(GlobalPane(root)==null&&League(root)?root:null);
        if(scope==null)throw new InvalidOperationException(battery?
            "请打开 NVIDIA App 的图形 → 全局设置。" : "请打开 NVIDIA App 的英雄联盟程序设置页。");
        var button=ValueButton(Find(scope,battery?"BatteryBoost":"LowLatencyMode"));
        object action;
        if(button==null||!button.Current.IsEnabled||button.Current.IsOffscreen||!String.Equals(button.Current.Name,expected,StringComparison.Ordinal))
            throw new InvalidOperationException("NVIDIA 页面或设置已变化，请刷新后再试。");
        if(mode>=0 && Index(expected)==mode)return expected;
        if(mode<0 && IsInherited(expected))return expected;
        if(button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out action))
        {
            var combo=(ExpandCollapsePattern)action;
            if (combo.Current.ExpandCollapseState != ExpandCollapseState.Expanded) combo.Expand();
        }
        else if (button.TryGetCurrentPattern(InvokePattern.Pattern,out action)) ((InvokePattern)action).Invoke();
        else throw new InvalidOperationException("NVIDIA App 未提供可操作的下拉控件。");
        for(int retry=0;retry<10;retry++)
        {
            Thread.Sleep(80);
            if(battery ? GlobalPane(root)==null : (GlobalPane(root)!=null||!League(root)))break;
            var items=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem));
            var choices=new List<AutomationElement>();
            foreach(AutomationElement item in items)
                if(!item.Current.IsOffscreen && item.Current.IsEnabled &&
                    (mode<0?IsGlobalChoice(item.Current.Name):Index(item.Current.Name)==mode)) choices.Add(item);
            if(choices.Count>1)break;
            if(choices.Count==1)
            {
                if(choices[0].TryGetCurrentPattern(InvokePattern.Pattern,out action)) ((InvokePattern)action).Invoke();
                else if(choices[0].TryGetCurrentPattern(SelectionItemPattern.Pattern,out action)) ((SelectionItemPattern)action).Select();
                else break;
                for(int verify=0;verify<120;verify++)
                {
                    Thread.Sleep(100);
                    var state=Read();
                    string value=battery?state.battery:state.latency;
                    if((battery ? state.batteryControl : state.latencyControl) &&
                        (mode<0 ? IsInherited(value) : Index(value)==mode))return value;
                }
                throw new InvalidOperationException("NVIDIA App 未返回目标状态，请核对官方页面。");
            }
        }
        throw new InvalidOperationException("未能定位 NVIDIA App 中唯一的目标选项。");
    }

    private static bool IsGlobalChoice(string value)
    {
        return !String.IsNullOrEmpty(value) && (value.StartsWith("Use global",StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("使用全局") || value.StartsWith("使用全域") || value.StartsWith("グローバル設定を使用"));
    }

    internal static bool IsInherited(string value)
    {
        return !String.IsNullOrEmpty(value) && (value.StartsWith("Global",StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("全局") || value.StartsWith("全域") || value.StartsWith("グローバル"));
    }

    internal static int Mode(string value) {return Index(value);}
}
