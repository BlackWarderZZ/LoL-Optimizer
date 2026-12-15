using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

// Read-only check of what the system, tools and review pages would show, taken from the real EXE.
class PanelTest
{
    const BindingFlags B = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static int Print(IEnumerable rows, bool requireDetail)
    {
        int bad = 0;
        foreach (Dictionary<string, object> r in rows)
        {
            object kind, on, enabled, label;
            r.TryGetValue("kind", out kind); r.TryGetValue("on", out on); r.TryGetValue("enabled", out enabled); r.TryGetValue("label", out label);
            string state = (string)kind == "switch" ? ((bool)on ? "开" : "关") : (string)kind == "key" ? (string)label : "打开";
            string detail = (string)r["detail"];
            Console.WriteLine("  [{0}{1}] {2} · {3}", state, (bool)enabled ? "" : " 停用", r["title"], detail);
            if (detail.Contains("无法读取") || (requireDetail && detail.Length == 0)) bad++;
        }
        return bad;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Environment.SetEnvironmentVariable("LOLOPTIMIZE_DATA", Path.Combine(Path.GetTempPath(), "lolopt-panel-data"));
        Application.EnableVisualStyles();
        var type = Assembly.LoadFrom(args[0]).GetType("PreloadWindow");
        string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using (var w = (Form)Activator.CreateInstance(type, true))
            {
                var prefs = type.GetField("affinityPreferences", B).GetValue(w);
                prefs.GetType().GetField("path", B).SetValue(prefs, Path.Combine(temp, "panel.ini"));
                var folder = (TextBox)type.GetField("directory", B).GetValue(w);
                if (folder.Text != args[1]) { Console.WriteLine("FAIL directory " + folder.Text); return 1; }
                int bad = 0;
                for (int round = 0; round < 3; round++)
                {
                    bool show = round == 0;
                    var system = (IEnumerable)type.GetMethod("SystemRows", B).Invoke(w, null);
                    var tools = (Dictionary<string, object>)type.GetMethod("ToolsData", B).Invoke(null, new object[] { folder.Text });
                    var review = (Dictionary<string, object>)type.GetMethod("ReviewData", B).Invoke(null, new object[] { folder.Text });
                    if (!show) continue;
                    Console.WriteLine("系统优化"); bad += Print(system, true);
                    var storage = (IEnumerable)type.GetMethod("StorageRows", B).Invoke(null, new object[] { folder.Text });
                    Console.WriteLine("客户端存储"); bad += Print(storage, true);
                    Console.WriteLine("覆盖层"); bad += Print((IEnumerable)tools["overlay"], true);
                    Console.WriteLine("官方入口"); bad += Print((IEnumerable)tools["apps"], true);
                    var d = (int[])review["display"];
                    Console.WriteLine("对局复盘 · 显示 " + (d == null ? "未知" : d[0] + "x" + d[1] + "@" + d[2]));
                    foreach (Dictionary<string, object> m in (IEnumerable)review["matches"])
                        Console.WriteLine("  {0} 平均 {1} 最大 {2} 失焦 {3}", m["when"], m["avg"], m["max"], m["focus"]);
                }
                if (bad != 0) { Console.WriteLine("FAIL status rows " + bad); return 10 + bad; }
                Console.WriteLine("PASS system / tools / review data x3");
                return 0;
            }
        }
        finally { Directory.Delete(temp, true); }
    }
}
