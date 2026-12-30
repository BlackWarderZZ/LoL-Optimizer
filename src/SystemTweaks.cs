using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Stateless helpers behind the system and tools pages. Registry writes go through LocalOption.
internal static class SystemTweaks
{
    internal const string Flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";

    // Only report explicit preferences. A missing key does not determine effective Windows defaults.
    internal static bool? GameModePreference()
    {
        try
        {
            using (var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"))
            {
                object value=k==null?null:k.GetValue("AutoGameModeEnabled");
                return Equals(value,1)?true:Equals(value,0)?false:(bool?)null;
            }
        }
        catch(Exception) { return null; }
    }

    internal static bool? WindowedPreference()
    {
        try
        {
            using(var k=Registry.CurrentUser.OpenSubKey(LocalOption.Graphics))
            {
                var value=LocalOption.Get(k==null?null:k.GetValue("DirectXUserGlobalSettings") as string,"SwapEffectUpgradeEnable");
                return value=="1"?true:value=="0"?false:(bool?)null;
            }
        }
        catch(Exception) { return null; }
    }

    internal static bool WindowedOn(string graphics,bool? global)
    {
        string local=LocalOption.Get(graphics,"SwapEffectUpgradeEnable");
        return local==null ? global==true : local=="1";
    }

    internal static bool Has(string flags)
    {
        return (flags ?? "").Split(' ').Contains(Flag, StringComparer.OrdinalIgnoreCase);
    }

    // Adds or removes the full-screen-optimization flag and keeps every other compatibility flag.
    internal static string Flip(string flags)
    {
        if (!Has(flags)) return (String.IsNullOrWhiteSpace(flags) ? "~" : flags.TrimEnd()) + " " + Flag;
        string value = String.Join(" ", flags.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !String.Equals(x, Flag, StringComparison.OrdinalIgnoreCase)));
        return value == "~" ? "" : value;
    }

    // RTSS SDK: bit 0 of the shared hook flags is RTSSHOOKSFLAG_OSD_VISIBLE. It is global for every hooked app.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr module);
    private delegate uint SetFlags(uint mask, uint xor);
    private delegate uint GetFlags();

    // Reads the OSD flag when visible is null, otherwise sets it and verifies by reading it back.
    internal static bool Osd(bool? visible)
    {
        if (!InstalledApps.Running("RTSS")) throw new InvalidOperationException("RTSS 未运行，请先启动 RTSS。");
        string exe = InstalledApps.Rtss();
        string dll = exe == null ? null : Path.Combine(Path.GetDirectoryName(exe), "RTSSHooks64.dll");
        // This tool runs elevated: only load the hook library from a Program Files install.
        if (dll == null || !File.Exists(dll) || !(Under(dll, InstalledApps.Program32) || Under(dll, InstalledApps.Program64)))
            throw new InvalidOperationException("未在 Program Files 中找到 RTSS x64 接口。");
        IntPtr lib = LoadLibraryEx(dll, IntPtr.Zero, 0x900);
        if (lib == IntPtr.Zero) throw new InvalidOperationException("无法加载 RTSS 接口。");
        try
        {
            IntPtr get = GetProcAddress(lib, "GetFlags"), set = GetProcAddress(lib, "SetFlags");
            if (get == IntPtr.Zero || set == IntPtr.Zero) throw new InvalidOperationException("当前 RTSS 版本不支持显隐接口。");
            var read = (GetFlags)Marshal.GetDelegateForFunctionPointer(get, typeof(GetFlags));
            if (visible == null) return (read() & 1) != 0;
            var write = (SetFlags)Marshal.GetDelegateForFunctionPointer(set, typeof(SetFlags));
            write(~1u, visible.Value ? 1u : 0u);
            bool now = (read() & 1) != 0;
            if (now != visible.Value) throw new InvalidOperationException("RTSS 回读与目标不一致，请在 RTSS 中核对。");
            return now;
        }
        finally { FreeLibrary(lib); }
    }

    internal static bool Under(string path, string root)
    {
        if (String.IsNullOrEmpty(root)) return false;
        string full = Path.GetFullPath(path);
        string dir = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
    }

    // pairs: value, caption, value, caption ... Unknown or absent values return "missing".
    internal static string Pick(string value, string missing, params string[] pairs)
    {
        for (int i = 0; i + 1 < pairs.Length; i += 2)
            if (value == pairs[i]) return pairs[i + 1];
        return missing;
    }
}
