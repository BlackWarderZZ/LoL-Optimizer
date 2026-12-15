using System;
using System.Runtime.InteropServices;

internal static class GpuVendor
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct DisplayDevice
    {
        internal int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] internal string Description;
        internal int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] internal string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] internal string Key;
    }

    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);

    // Lists adapters without a monitor too, so the second GPU of a laptop is included.
    internal static bool HasNvidia()
    {
        for(uint i=0;i<64;i++)
        {
            var info=new DisplayDevice { Size=Marshal.SizeOf(typeof(DisplayDevice)) };
            if(!EnumDisplayDevices(null,i,ref info,0))return false;
            if((info.Id??"").IndexOf("VEN_10DE",StringComparison.OrdinalIgnoreCase)>=0)return true;
        }
        return false;
    }
}
