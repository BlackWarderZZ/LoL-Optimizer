using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Runtime.InteropServices;

internal static class PowerPlans
{
    internal static readonly Guid High = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Regex Scheme = new Regex(@"\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b", RegexOptions.IgnoreCase);

    private static string Run(string command)
    {
        var settings = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"powercfg.exe"),command)
        { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true };
        using(var process=Process.Start(settings))
        {
            string output=process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if(process.ExitCode!=0) throw new InvalidOperationException("Windows 拒绝了电源计划操作。");
            return output;
        }
    }

    internal static Guid Active()
    {
        var match=Scheme.Match(Run("/getactivescheme"));
        if(!match.Success) throw new InvalidOperationException("无法读取当前 Windows 电源计划。");
        return Guid.Parse(match.Value);
    }

    internal static bool Available(Guid scheme)
    {
        return Scheme.Matches(Run("/list")).Cast<Match>().Any(match=>Guid.Parse(match.Value)==scheme);
    }

    internal static void Set(Guid scheme)
    {
        if(!Available(scheme)) throw new InvalidOperationException("此电脑没有该电源计划。");
        Run("/setactive "+scheme.ToString("D"));
        if(Active()!=scheme) throw new InvalidOperationException("切换后的电源计划与目标不一致。");
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);

    internal static string EffectiveMode()
    {
        Guid overlay;
        try
        {
            if(PowerGetEffectiveOverlayScheme(out overlay)==0) return OverlayLabel(overlay);
        }
        catch (EntryPointNotFoundException) { }
        try
        {
            string valueName=SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Online?
                "ActiveOverlayAcPowerScheme":"ActiveOverlayDcPowerScheme";
            string value=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes",valueName,null) as string;
            if(Guid.TryParse(value,out overlay))return OverlayLabel(overlay);
        }
        catch (Exception) { }
        return "unknown";
    }

    private static string OverlayLabel(Guid overlay)
    {
        if(overlay==Guid.Empty)return "balanced";
        if(overlay==new Guid("ded574b5-45a0-4f42-8737-46345c09c238"))return "performance";
        if(overlay==new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"))return "efficient";
        return "unknown";
    }

    internal static bool BatteryPresent
    {
        get { var state=SystemInformation.PowerStatus.BatteryChargeStatus; return state!=BatteryChargeStatus.Unknown && (state&BatteryChargeStatus.NoSystemBattery)==0; }
    }
}
