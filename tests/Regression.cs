using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;

class Regression
{
    const BindingFlags B = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static Assembly a;
    static object Field(object w, string name)
    {
        return w.GetType().GetField(name, B).GetValue(w);
    }

    static object Invoke(object w, string name, params object[] args)
    {
        return w.GetType().GetMethod(name, B).Invoke(w, args);
    }

    static void Check(bool ok, string label)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label);
        if (!ok)
            throw new Exception(label);
    }

    static Button Find(Control root, string name)
    {
        foreach (Control c in root.Controls)
        {
            if (c is Button && c.Text == name)
                return (Button)c;
            var v = Find(c, name);
            if (v != null)
                return v;
        }

        return null;
    }

    static void Pump(Form w)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        while (Field(w, "running") != null && sw.ElapsedMilliseconds < 60000);
        Check(Field(w, "running") == null, "worker returned");
        Console.WriteLine(sw.ElapsedMilliseconds + " ms " + ((Control)Field(w, "status")).Text);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Environment.SetEnvironmentVariable("LOLOPTIMIZE_DATA", Path.Combine(Path.GetTempPath(), "lolopt-regression-data"));
            a = Assembly.LoadFrom(args[0]);
            Console.WriteLine(a.Location);
            string game = args[1];
            if (Process.GetProcessesByName("League of Legends").Length > 0)
                throw new Exception("请在对局外运行");
            var tmp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
            var norm = a.GetType("GameDirectoryLocator").GetMethod("NormalizeCandidate", BindingFlags.Static | BindingFlags.NonPublic);
            foreach (string s in new[]
            {
                game,
                game + "\\",
                Path.GetDirectoryName(game)
            }

            )
                Check((string)norm.Invoke(null, new object[] { s }) == game, "folder " + s);
            File.WriteAllText(tmp + "\\League of Legends.exe", "dummy");
            Check((string)norm.Invoke(null, new object[] { tmp }) == "", "invalid directory");
            using (var w = (Form)Activator.CreateInstance(a.GetType("PreloadWindow"), true))
            {
                var prefs = Field(w, "affinityPreferences");
                prefs.GetType().GetField("path", B).SetValue(prefs, tmp + "\\isolated.ini");
                w.ShowInTaskbar = false;
                w.StartPosition = FormStartPosition.Manual;
                w.Location = new Point(-10000, -10000);
                int rc = 0;
                w.Shown += delegate
                {
                    w.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            var folder = (TextBox)Field(w, "directory");
                            Check(folder.Text == game, "auto detect " + folder.Text);
                            foreach (string name in new[]
                            {
                                "shared",
                                "shaders",
                                "guard",
                                "heroes"
                            }

                            )
                                ((CheckBox)Field(w, name)).Checked = true;
                            ((CheckBox)Field(w, "bindThread")).Checked = false;
                            var maps = (ComboBox)Field(w, "maps");
                            for (int i = 0; i < 3; i++)
                            {
                                maps.SelectedIndex = i;
                                var text = (string)Invoke(w, "InspectResources");
                                Console.WriteLine(text.Split('\n')[2]);
                                Check(text.Contains(i == 2 ? "8/8" : "6/6"), "read map " + i);
                            }

                            var auto = (CheckBox)Field(w, "automatic");
                            auto.Checked = false;
                            foreach (var key in new[]
                            {
                                "heroes",
                                "shaders",
                                "shared",
                                "guard",
                                "boostPriority",
                                "bindThread"
                            }

                            )
                            {
                                var box = (CheckBox)Field(w, key);
                                bool old = box.Checked;
                                box.Checked = !old;
                                box.Checked = old;
                            }

                            Check(File.ReadAllText(tmp + "\\isolated.ini").Contains("automatic=False"), "toggle save");
                            // Every page, three rounds: the window tracks the page and the directory is untouched.
                            bool pagesOk = true;
                            for (int round = 0; round < 3; round++)
                                for (int i = 0; i < 7; i++)
                                {
                                    Invoke(w, "ShowPage", i);
                                    Application.DoEvents();
                                    pagesOk &= (int)Field(w, "page") == i;
                                }
                            Invoke(w, "ShowPage", 0);
                            Check(pagesOk && w.Enabled && w.Visible && folder.Text == game, "pages x3");
                            w.WindowState = FormWindowState.Minimized;
                            Application.DoEvents();
                            Check(!w.Visible, "tray minimize");
                            Invoke(Field(w, "tray"), "Restore");
                            Application.DoEvents();
                            Check(w.Visible && w.WindowState == FormWindowState.Normal, "tray restore");
                            Console.WriteLine("context " + SynchronizationContext.Current);
                            var start = (Button)Field(w, "start");
                            var stop = (Button)Field(w, "stop");
                            start.PerformClick();
                            stop.PerformClick();
                            Pump(w);
                            Check(((Control)Field(w, "status")).Text.Contains("已停止"), "cancel");
                            Check(start.Enabled && !stop.Enabled && maps.Enabled, "stop and controls restored");
                            if (args.Length > 2)
                            {
                                start.PerformClick();
                                Pump(w);
                                Check(((Control)Field(w, "status")).Text.Contains("请求完成"), "real prefetch");
                            }

                            Directory.CreateDirectory(tmp + @"\DATA\FINAL\Maps\Shipping");
                            folder.Text = tmp;
                            start.PerformClick();
                            Pump(w);
                            Check(((Control)Field(w, "status")).Text.Contains("缺失"), "missing resources");
                        }
                        catch (Exception e)
                        {
                            Console.WriteLine(e);
                            rc = 1;
                        }
                        finally
                        {
                            w.Close();
                        }
                    }));
                };
                Application.Run(w);
                Check(w.IsDisposed, "exit");
                File.Delete(tmp + "\\League of Legends.exe");
                File.Delete(tmp + "\\isolated.ini");
                foreach (string rel in new[]
                {
                    @"DATA\FINAL\Maps\Shipping",
                    @"DATA\FINAL\Maps",
                    @"DATA\FINAL",
                    "DATA",
                    ""
                }

                )
                {
                    var folderPath = Path.Combine(tmp, rel);
                    if (Directory.Exists(folderPath))
                        Directory.Delete(folderPath);
                }

                return rc;
            }
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            return 1;
        }
    }
}
