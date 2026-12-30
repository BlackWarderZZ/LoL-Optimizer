// Runs the real low latency code against an exported copy of the driver settings. The driver itself is only read.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

internal static class LatencyTest
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main(string[] args)
    {
        string data = Path.Combine(Path.GetTempPath(), "LoL-LatencyTest-" + Guid.NewGuid().ToString("N")), store = Path.Combine(data, "drs.bin");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("LOLOPTIMIZE_DATA", data);
        var exe = Assembly.LoadFrom(args[0]);
        Type nv = exe.GetType("NvidiaProfiles"), shell = exe.GetType("PreloadWindow");
        FieldInfo file = nv.GetField("StoreFile", All);
        try
        {
            Check("driver offers the internal calls", (bool)nv.GetField("SeesInternal", All).GetValue(null));
            using (var window = (Form)Activator.CreateInstance(shell, true))
            {
                ((Control)shell.GetField("directory", All).GetValue(window)).Text = args[1];
                Func<string> read = () => { object v = shell.GetMethod("LatencyInfo", All).Invoke(window, new object[] { args[1], "cn" });
                    return String.Join(" ", new[] { "mode", "raw", "support", "restore", "scope" }.Select(n => v.GetType().GetProperty(n).GetValue(v, null))); };
                string driver = read(), scope = driver.Split(' ').Last();
                Console.WriteLine("driver now: " + driver);
                using (var session = (IDisposable)Activator.CreateInstance(nv, true)) { file.SetValue(null, store); nv.GetMethod("Save", All).Invoke(session, null); }
                string original = read();
                Check("copy reads the same", original == driver);
                Action<int, bool> change = (mode, undo) => { try { shell.GetMethod("ChangeLatency", All).Invoke(window, new object[] { "cn", mode, undo, scope }); } catch (TargetInvocationException e) { throw e.InnerException; } };
                foreach (int mode in new[] { 0, 1, 2, 0 })
                {
                    change(mode, false);
                    string now = read();
                    Check("mode " + mode + " reads back: " + now, now.StartsWith(mode + " "));
                }
                change(0, true);
                Check("restore returns the first value: " + read(), read() == original);
                Func<object> preview = () => shell.GetMethod("ReadDriverPreview", All).Invoke(window, new object[] { args[1], 240, 240 });
                Func<object,string,object> field = (item,key) => item.GetType().GetField(key,All).GetValue(item);
                var first = preview();
                Console.WriteLine("driver version: " + field(first,"version"));
                Check("preview shows the current low latency mode", original.StartsWith(field(first,"latency")+" "));
                if ((bool)field(first,"editCap"))
                {
                    Action<string,int> fps = (action,v) => shell.GetMethod("DriverFps",All).Invoke(window,new object[]{ action, "cn", v });
                    fps("fpsApply",233);
                    Check("copy shows 233 FPS independent of saved target", (int)field(preview(),"cap")==233);
                    fps("fpsOff",240);
                    Check("remove driver cap without changing latency", (int)field(preview(),"cap")==0 && read()==original);
                    fps("fpsUndo",240);
                    Check("restore original cap and remove backup", Equals(field(preview(),"cap"),field(first,"cap")) && !(bool)field(preview(),"undoCap"));
                }
                file.SetValue(null, null);
                Check("real driver untouched", read() == driver && Equals(field(preview(),"cap"),field(first,"cap")));
            }
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("FAIL " + ex); return 1; }
        finally { file.SetValue(null, null); try { Directory.Delete(data, true); } catch (IOException) { } }
    }

    private static void Check(string name, bool ok)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
