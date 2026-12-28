using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

internal static class CheckRelease
{
    const BindingFlags B = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static string Hash(string file)
    {
        using (var sha = SHA256.Create())
        using (var input = File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(input));
    }

    static int Main(string[] args)
    {
        try
        {
            var a = Assembly.LoadFrom(args[0]);
            var u = a.GetType("Updater", true);
            var r = u.GetMethod("Check", B).Invoke(null, null);
            if (r == null || !(bool)u.GetMethod("IsNewer", B).Invoke(null, new object[] { r }))
                throw new Exception("No newer release found by " + a.GetName().Version);
            var tag = (string)r.GetType().GetField("Tag", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).GetValue(r);
            string version = FileVersionInfo.GetVersionInfo(args[2]).FileVersion;
            if (tag != "v" + new Version(version).ToString(3)) throw new Exception("Unexpected tag " + tag);
            var download = u.GetMethod("Download", B);
            var parameters = download.GetParameters().Length == 3 ? new object[] { r, args[1], null } : new object[] { r, args[1] };
            var folder = (string)download.Invoke(null, parameters);
            foreach (string name in new [] { "LoL-Optimize.exe", "WebView2Loader.dll", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "LICENSE.txt" })
                if (Hash(Path.Combine(folder, name)) != Hash(Path.Combine(Path.GetDirectoryName(args[2]), name)))
                    throw new Exception("Staged file mismatch: " + name);
            Console.WriteLine("PASS " + a.GetName().Version + " -> " + tag + " (check, download, verify, unpack, compare 5 files)");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 1;
        }
    }
}
