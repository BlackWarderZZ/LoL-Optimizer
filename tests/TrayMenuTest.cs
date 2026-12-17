// The tray menu has to open at the same place the first time as later, and the interface has to grow with the window. Usage: TrayMenuTest.exe <exe>
using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

internal static class TrayMenuTest
{
    private const BindingFlags I = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, S = BindingFlags.Static | BindingFlags.NonPublic;
    private static object state;
    private static T Read<T>() where T : class { return (T)state; }

    [STAThread]
    private static int Main(string[] args)
    {
        var exe = Assembly.LoadFrom(System.IO.Path.GetFullPath(args[0]));
        exe.GetType("DarkDwmHelper").GetMethod("EnableDpiAwareness", S).Invoke(null, null);
        var type = exe.GetType("TrayState");
        state = Activator.CreateInstance(type, true);
        var read = typeof(TrayMenuTest).GetMethod("Read", S).MakeGenericMethod(type).CreateDelegate(typeof(Func<>).MakeGenericType(type));
        var screen = Screen.PrimaryScreen.Bounds;
        var at = new Point(screen.Right - 320, screen.Bottom - 20);
        using (var menu = (ContextMenuStrip)Activator.CreateInstance(exe.GetType("TrayMenu"), I, null, new object[] { null, read, new Action<string>(x => { }) }, null))
        {
            // What NotifyIcon calls on a right click.
            var show = typeof(ContextMenuStrip).GetMethod("ShowInTaskbar", I);
            var seen = new Rectangle[2];
            for (int i = 0; i < 2; i++)
            {
                show.Invoke(menu, new object[] { at.X, at.Y });
                Application.DoEvents();
                seen[i] = menu.Bounds;
                menu.Close();
                Application.DoEvents();
            }
            bool ok = seen[0] == seen[1] && screen.Contains(seen[0]);
            Console.WriteLine((ok ? "PASS" : "FAIL") + " tray menu opens at the same place the first time: " + seen[0] + " / " + seen[1]);
            var fit = exe.GetType("PreloadWindow").GetMethod("Fit", S);
            foreach (var c in new double[][] { new double[] { 620, 435, 1 }, new double[] { 1040, 700, 1 }, new double[] { 1920, 1080, 1.25 }, new double[] { 2560, 1440, 1.5 }, new double[] { 3840, 2160, 2.1 }, new double[] { 3440, 1440, 1.5 }, new double[] { 1200, 2000, 1 } })
            {
                double zoom = (double)fit.Invoke(null, new object[] { c[0], c[1] });
                bool same = Math.Abs(zoom - c[2]) < .001;
                ok &= same;
                Console.WriteLine((same ? "PASS" : "FAIL") + " interface scale for " + c[0] + " x " + c[1] + ": " + zoom);
            }
            return ok ? 0 : 1;
        }
    }
}
