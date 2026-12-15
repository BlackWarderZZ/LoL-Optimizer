using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class MouseVendors
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Device { internal IntPtr Handle; internal uint Type; }
    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceList([Out] Device[] devices, ref uint count, uint size);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, StringBuilder name, ref uint count);

    private static readonly Dictionary<string,string> Vendors = new Dictionary<string,string>
    {
        {"1532","Razer"}, {"046D","Logitech"}, {"1B1C","Corsair"}, {"1038","SteelSeries"},
        {"0951","HyperX"}, {"03F0","HP / HyperX"}, {"045E","Microsoft"}, {"0B05","ASUS"},
        {"1AF3","Kingston"}, {"258A","Sino Wealth"}, {"0461","Primax"}
    };

    internal static string Detect()
    {
        var found=new SortedSet<string>();
        uint count=0, size=(uint)Marshal.SizeOf(typeof(Device));
        if(GetRawInputDeviceList(null,ref count,size)==UInt32.MaxValue || count==0 || count>1024) return "";
        var devices=new Device[count];
        uint actual=GetRawInputDeviceList(devices,ref count,size);
        if(actual==UInt32.MaxValue || actual>devices.Length) return "";
        for(int i=0;i<actual;i++)
        {
            if(devices[i].Type!=0) continue;
            var path=new StringBuilder(512);
            uint chars=(uint)path.Capacity;
            if(GetRawInputDeviceInfo(devices[i].Handle,0x20000007,path,ref chars)==UInt32.MaxValue)continue;
            string name=path.ToString().ToUpperInvariant();
            int index=name.IndexOf("VID_",StringComparison.Ordinal);
            if(index<0 || index+8>name.Length)continue;
            string vid=name.Substring(index+4,4), label;
            found.Add(Vendors.TryGetValue(vid,out label)?label:"VID "+vid);
        }
        return String.Join(" · ",found);
    }

    internal static string Tool(string file)
    {
        foreach(string root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) })
        {
            try
            {
                if(!Directory.Exists(root))continue;
                foreach(string path in Directory.EnumerateFiles(root,file,SearchOption.AllDirectories)) return path;
            }
            catch(UnauthorizedAccessException) {}
            catch(IOException) {}
        }
        return null;
    }
}

