using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using System.Xml;

internal static class StartupTask
{
    private const string Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private const string NormalPriority = "5";

    private static string Sid
    {
        get { using (var user=WindowsIdentity.GetCurrent()) return user.User.Value; }
    }

    private static string Name { get { return @"\LoLOptimize-Startup-" + Sid; } }

    private static int Run(string args,out string output)
    {
        using(var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),args)
        { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true }))
        {
            var errors=process.StandardError.ReadToEndAsync();
            output=process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            errors.GetAwaiter().GetResult();
            return process.ExitCode;
        }
    }

    internal static string State()
    {
        string xml;
        if(Run("/Query /TN "+Name+" /XML",out xml)!=0) return "off";
        int start=xml.IndexOf('<');
        if(start<0)return "unknown";
        var doc=new XmlDocument { XmlResolver=null };
        doc.LoadXml(xml.Substring(start));
        var ns=new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("t",Ns);
        var action=doc.SelectSingleNode("/t:Task/t:Actions/t:Exec",ns);
        var user=doc.SelectSingleNode("/t:Task/t:Principals/t:Principal/t:UserId",ns);
        if(action==null||user==null||!String.Equals(user.InnerText,Sid,StringComparison.OrdinalIgnoreCase)) return "unknown";
        var command=action.SelectSingleNode("t:Command",ns);
        var args=action.SelectSingleNode("t:Arguments",ns);
        if(command==null||args==null||args.InnerText!="--startup"||
            !String.Equals(Path.GetFileName(command.InnerText),"LoL-Optimize.exe",StringComparison.OrdinalIgnoreCase))return "unknown";
        return String.Equals(command.InnerText.Trim('"'),Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)?"on":"old";
    }

    // Tasks registered before 1.0.3 have no priority. Only a task that starts this exact program is rewritten.
    internal static void RepairPriority()
    {
        string xml;
        if(State()!="on"||Run("/Query /TN "+Name+" /XML",out xml)!=0)return;
        if(xml.Contains("<Priority>"+NormalPriority+"</Priority>"))return;
        Change(true);
    }

    internal static void Change(bool enabled)
    {
        string result;
        string before=State();
        if(before=="unknown")throw new InvalidOperationException("现有启动任务不属于本工具，未修改。");
        if(!enabled)
        {
            if(before!="off"&&(Run("/Delete /F /TN "+Name,out result)!=0||State()!="off"))
                throw new InvalidOperationException("无法移除自启任务。");
            return;
        }
        string temp=Path.Combine(Path.GetTempPath(),"LoLOptimize-startup-"+Guid.NewGuid().ToString("N")+".xml");
        try
        {
            using(var x=XmlWriter.Create(temp,new XmlWriterSettings{Encoding=Encoding.Unicode}))
            {
                x.WriteStartElement("Task",Ns);
                x.WriteAttributeString("version","1.2");
                x.WriteStartElement("Triggers");
                x.WriteStartElement("LogonTrigger");
                x.WriteElementString("UserId",Sid);
                x.WriteEndElement();
                x.WriteEndElement();
                x.WriteStartElement("Principals");
                x.WriteStartElement("Principal");
                x.WriteAttributeString("id","CurrentUser");
                x.WriteElementString("UserId",Sid);
                x.WriteElementString("LogonType","InteractiveToken");
                x.WriteElementString("RunLevel","HighestAvailable");
                x.WriteEndElement();
                x.WriteEndElement();
                x.WriteStartElement("Settings");
                x.WriteElementString("MultipleInstancesPolicy","IgnoreNew");
                x.WriteElementString("DisallowStartIfOnBatteries","false");
                x.WriteElementString("StopIfGoingOnBatteries","false");
                x.WriteElementString("ExecutionTimeLimit","PT0S");
                // Without this Windows uses 7: below-normal CPU and low disk priority, which slows preloading.
                x.WriteElementString("Priority",NormalPriority);
                x.WriteEndElement();
                x.WriteStartElement("Actions");
                x.WriteAttributeString("Context","CurrentUser");
                x.WriteStartElement("Exec");
                x.WriteElementString("Command",Application.ExecutablePath);
                x.WriteElementString("Arguments","--startup");
                x.WriteElementString("WorkingDirectory",Path.GetDirectoryName(Application.ExecutablePath));
                x.WriteEndElement();
                x.WriteEndElement();
                x.WriteEndElement();
            }
            if(Run("/Create /TN "+Name+" /XML \""+temp+"\" /F",out result)!=0||State()!="on")
                throw new InvalidOperationException("无法注册当前用户的开机自启任务。");
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
}

internal sealed partial class PreloadWindow
{
    private void PostStartup()
    {
        var m=Msg("startup");
        try { m["state"]=StartupTask.State(); }
        catch(Exception) { m["state"]="unknown"; }
        Post(m);
    }
}
