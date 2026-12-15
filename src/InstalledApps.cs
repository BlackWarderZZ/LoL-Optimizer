using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class InstalledApps
{
    internal static readonly string Program64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    internal static readonly string Program32 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    internal static readonly string Shortcuts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"NVIDIA Corporation\NVIDIA Overlay\ShareSettings.json");

    internal static bool Running(string name)
    {
        var all = Process.GetProcessesByName(name);
        foreach (var p in all) p.Dispose();
        return all.Length != 0;
    }

    private static string ProcessFolder(string name)
    {
        var all = Process.GetProcessesByName(name);
        try
        {
            foreach (var p in all)
                try { return Path.GetDirectoryName(p.MainModule.FileName); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
        }
        finally { foreach (var p in all) p.Dispose(); }
        return null;
    }

    private static string Locate(string file, params string[] folders)
    {
        foreach (string dir in folders)
        {
            if (String.IsNullOrWhiteSpace(dir) || !Path.IsPathRooted(dir)) continue;
            string path = Path.Combine(dir,file);
            if (File.Exists(path)) return Path.GetFullPath(path);
        }
        return null;
    }

    internal static string Afterburner()
    {
        return Locate("MSIAfterburner.exe",ProcessFolder("MSIAfterburner"),
            Path.Combine(Program32,"MSI Afterburner"),Path.Combine(Program64,"MSI Afterburner"))
            ?? MouseVendors.Tool("MSI Afterburner.lnk");
    }

    internal static string Rtss()
    {
        return Locate("RTSS.exe", ProcessFolder("RTSS"),
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Unwinder\RTSS","InstallDir",null) as string,
            Path.Combine(Program32,"RivaTuner Statistics Server"));
    }

    internal static string Nvidia(string file)
    {
        return Locate(file,ProcessFolder("NVIDIA Overlay"),ProcessFolder("NVIDIA App"),
            Path.Combine(Program64,@"NVIDIA Corporation\NVIDIA App\CEF"));
    }

    internal static string Synapse()
    {
        foreach (string root in new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                string shortcut = Directory.EnumerateFiles(root, "Razer Synapse.lnk", SearchOption.AllDirectories).FirstOrDefault();
                if (shortcut != null) return shortcut;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static void OpenSynapse()
    {
        string target = Synapse();
        if (target == null) throw new InvalidOperationException("未检测到 Razer Synapse，请使用鼠标厂商工具修改轮询率。");
        Open(target);
    }

    internal static string NvidiaSettings()
    {
        string app = Nvidia("NVIDIA App.exe");
        if(app!=null)return app;
        const string key=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\nvcplui.exe";
        string registered=Registry.GetValue(key,"",null) as string;
        if(File.Exists(registered))return registered;
        string classic=Locate("nvcplui.exe",Path.Combine(Program64,@"NVIDIA Corporation\Control Panel Client"),Environment.SystemDirectory);
        if(classic!=null)return classic;
        const string controlPanelId="NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel";
        try
        {
            var shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            var flags=System.Reflection.BindingFlags.InvokeMethod;
            var folder=shell.GetType().InvokeMember("NameSpace",flags,null,shell,new object[]{"shell:AppsFolder"});
            if(folder!=null && folder.GetType().InvokeMember("ParseName",flags,null,folder,new object[]{controlPanelId})!=null)
                return "shell:AppsFolder\\"+controlPanelId;
        }
        catch (Exception) { }
        return null;
    }

    internal static void OpenNvidiaSettings()
    {
        string target=NvidiaSettings();
        if(target==null)throw new InvalidOperationException("未检测到 NVIDIA App 或 NVIDIA 控制面板。");
        if(target.StartsWith("shell:AppsFolder\\",StringComparison.Ordinal))
            Process.Start("explorer.exe",target);
        else Open(target);
    }

    internal static string WeGame()
    {
        var icon = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\WeGame","DisplayIcon","") as string;
        return Locate("wegame.exe",ProcessFolder("wegame"),
            String.IsNullOrEmpty(icon) ? null : Path.GetDirectoryName(icon.Split(',')[0].Trim('"')),
            Path.Combine(Program32,"WeGame"));
    }

    internal static void Open(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("没有找到可用的安装路径。");
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"), "\"" + path + "\"");
    }

    internal static bool Shortcut(string command, int code)
    {
        if (!File.Exists(Shortcuts)) return false;
        try
        {
            return Regex.IsMatch(File.ReadAllText(Shortcuts), "\"" + command + @"""\s*:\s*\[\s*18\s*,\s*" + code + @"\s*\]");
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, KeyInput[] keys, int size);
    [StructLayout(LayoutKind.Explicit, Size=40)]
    private struct KeyInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    // Only the three confirmed NVIDIA shortcuts, sent from the foreground settings window.
    internal static void NvidiaKey(Form owner, string command, ushort key)
    {
        if (!((command=="OpenIGO" && key==90) || (command=="PMOCOverlay" && key==82) ||
            (command=="OpenFreestyle" && key==114)) || !Running("NVIDIA Overlay") || !Shortcut(command,key))
            throw new InvalidOperationException("覆盖层未运行或快捷键已变更，请在 NVIDIA App 核对。");
        if (Control.ModifierKeys != Keys.None || GetForegroundWindow()!=owner.Handle)
            throw new InvalidOperationException("请松开修饰键并在当前窗口单击。");
        var keys = new[] { new KeyInput { Type=1, Key=18 }, new KeyInput { Type=1, Key=key },
            new KeyInput { Type=1, Key=key, Flags=2 }, new KeyInput { Type=1, Key=18, Flags=2 } };
        if (SendInput(4,keys,40)!=4) throw new InvalidOperationException("快捷键发送失败，请手动操作。");
    }
}
