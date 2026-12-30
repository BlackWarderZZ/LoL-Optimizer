using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

// Each backup belongs to a single HKCU value. Never accept a destination from the backup.
internal sealed class LocalOption
{
    internal const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    internal const string Graphics = @"Software\Microsoft\DirectX\UserGpuPreferences";
    internal const string Dvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private readonly string key, name, slot;
    private readonly bool number;

    internal LocalOption(string path, string value, string id)
    {
        key = path;
        name = value;
        number = path == Dvr;
        string root = @"Software\LoLOptimize\Restore\" + id;
        slot = root;
        if ((id == "Compatibility" || id == "Graphics") && !String.IsNullOrEmpty(value))
        {
            using (var legacy = Registry.CurrentUser.OpenSubKey(root))
            {
                if (legacy != null && String.Equals(legacy.GetValue("Name") as string, value, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            using (var sha = SHA256.Create())
                slot = root + "-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value.ToUpperInvariant()))).Replace("-", "");
        }
    }

    internal string Read()
    {
        // An empty name would address the key's default value, which is not ours to touch.
        if (String.IsNullOrEmpty(name)) throw new InvalidOperationException("请先选择有效的游戏目录。");
        using (var k = Registry.CurrentUser.OpenSubKey(key))
        {
            object v = k == null ? null : k.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (v == null) return null;
            if (k.GetValueKind(name) != (number ? RegistryValueKind.DWord : RegistryValueKind.String))
                throw new InvalidDataException("设置类型不匹配，未写入。");
            return v.ToString();
        }
    }

    private void Write(string data)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(key))
        {
            if (data == null) k.DeleteValue(name,false);
            else if (number) k.SetValue(name,int.Parse(data),RegistryValueKind.DWord);
            else k.SetValue(name,data,RegistryValueKind.String);
        }
        if (Read() != data) throw new IOException("回读与目标值不符，请在 Windows 设置中核对。");
    }

    internal bool Saved
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(slot)) return k != null && k.GetValue("Name") != null; }
    }

    // Windows stores multiple app preferences in one string. Keep the old restore
    // slot compatible, but only offer undo for fields this tool actually changed.
    internal bool SavedField(string field)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(slot))
            return k != null && String.Equals((string)k.GetValue("Name"),name,StringComparison.OrdinalIgnoreCase) &&
                Get((string)k.GetValue("Original"),field) != Get((string)k.GetValue("Expected"),field);
    }

    internal void RestoreField(string field)
    {
        if (!SavedField(field)) return;
        string current = Read(), original;
        using (var k = Registry.CurrentUser.OpenSubKey(slot)) original = Original(k,current);
        string other = field == "GpuPreference" ? "SwapEffectUpgradeEnable" : "GpuPreference";
        if (current == original || !SavedField(other)) { Restore(); return; }
        string previous = Get(original,field);
        Change(raw => {
            if (raw != current) throw new InvalidOperationException("检测到外部改动，未覆盖。");
            if (previous != null) return Set(raw,field,previous);
            return String.Join(";",raw.Split(';').Where(x => !x.StartsWith(field+"=",StringComparison.OrdinalIgnoreCase)));
        });
    }

    private string Original(RegistryKey k, string current)
    {
        if (!String.Equals((string)k.GetValue("Name"), name, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("备份属于其他游戏目录，请先切回原目录恢复。");
        string original = (string)k.GetValue("Original");
        if (current != (string)k.GetValue("Expected") && current != original)
            throw new InvalidOperationException("检测到外部改动，已停止以免覆盖。请核对设置后重新建立基线。");
        return original;
    }

    internal void Change(Func<string,string> edit)
    {
        string current = Read();
        string next = edit(current);
        if (current == next) return;
        bool atBaseline;
        using (var k = Registry.CurrentUser.CreateSubKey(slot))
        {
            if (k.GetValue("Name") != null) Original(k,current);
            else
            {
                if (current != null) k.SetValue("Original",current);
                else k.DeleteValue("Original",false);
                k.SetValue("Name",name);
            }
            atBaseline = next == (string)k.GetValue("Original");
            if (next == null) k.DeleteValue("Expected",false);
            else k.SetValue("Expected",next);
            k.Flush();
            try { Write(next); }
            catch
            {
                if (Read() == current)
                {
                    if (current == null) k.DeleteValue("Expected",false);
                    else k.SetValue("Expected",current);
                }
                throw;
            }
        }
        if (atBaseline) Registry.CurrentUser.DeleteSubKey(slot,false);
    }

    internal void Restore()
    {
        if (!Saved) return;
        using (var k = Registry.CurrentUser.OpenSubKey(slot)) Write(Original(k,Read()));
        Registry.CurrentUser.DeleteSubKey(slot,false);
    }

    internal static string Get(string raw, string field)
    {
        string prefix = field + "=";
        var pairs = (raw ?? "").Split(';').Where(x => x.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (pairs.Length > 1) throw new InvalidDataException("发现重复的图形设置，未更改。");
        return pairs.Length == 0 ? null : pairs[0].Substring(prefix.Length);
    }

    internal static string Set(string raw, string field, string value)
    {
        string old = Get(raw,field);
        string prefix = field + "=";
        if (old == null) return (raw ?? "").TrimEnd(';') + (String.IsNullOrEmpty(raw) ? "" : ";") + prefix + value + ";";
        return String.Join(";",raw.Split(';').Select(x => x.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) ? prefix + value : x));
    }
}
