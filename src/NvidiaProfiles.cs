using System;
using System.IO;
using System.Runtime.InteropServices;

// NVAPI public DRS interface. Version and sizes follow NVDRS_SETTING_V1 and NVDRS_APPLICATION_V4.
internal sealed class NvidiaProfiles : IDisposable
{
    const int UnicodeBytes = 4096, SettingSize=12320, ApplicationSize=20492, ProfileSize=4116;
    const int SettingId=4100, SettingType=4104, Location=4108, Predefined=4112, CurrentValue=8220;
    const uint FpsId=0x10835002;
    private IntPtr session;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvapi64.dll", EntryPoint="nvapi_QueryInterface", CallingConvention=CallingConvention.Cdecl)]
    private static extern IntPtr Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Init();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DriverBranch(out uint version, IntPtr branch);

    // Use the loaded driver. Never infer a game-time driver from the application version.
    internal string DriverVersion()
    {
        IntPtr branch = Marshal.AllocHGlobal(64);
        try
        {
            uint version;
            if (Api<DriverBranch>(0x2926aaad)(out version,branch) != 0 || version == 0) return null;
            return (version / 100) + "." + (version % 100).ToString("D2");
        }
        catch (NotSupportedException) { return null; }
        finally { Marshal.FreeHGlobal(branch); }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Create(out IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SessionCall(IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ProfileHandle(IntPtr session,out IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode)]
    private delegate int Find(IntPtr session, string path, out IntPtr profile, IntPtr app);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ProfileCall(IntPtr session, IntPtr profile, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadSetting(IntPtr session, IntPtr profile, uint id, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeleteSetting(IntPtr session, IntPtr profile, uint id);

    // The documented calls report driver-internal settings, such as the low latency fields, as missing.
    // NVIDIA's own tools use a second set that returns every setting; older drivers may not have it.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadAnySetting(IntPtr session, IntPtr profile, uint id, IntPtr data, ref uint reserved);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WriteAnySetting(IntPtr session, IntPtr profile, IntPtr data, uint reserved1, uint reserved2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FileCall(IntPtr session, IntPtr path);
    private const uint ReadAny=0xea99498d, WriteAny=0x8a2cf5f5, DeleteAny=0xd20d29df;
    internal static readonly bool SeesInternal=Available(ReadAny) && Available(WriteAny) && Available(DeleteAny);
    // Tests point this at an exported copy, so that nothing reaches the real driver settings.
    internal static string StoreFile;

    private static bool Available(uint id)
    {
        try { return Query(id)!=IntPtr.Zero; }
        catch(DllNotFoundException) { return false; }
        catch(EntryPointNotFoundException) { return false; }
    }

    private static T Api<T>(uint id) where T : class
    {
        var p=Query(id);
        if(p==IntPtr.Zero) throw new NotSupportedException("当前 NVIDIA 驱动未提供所需的配置接口。");
        return Marshal.GetDelegateForFunctionPointer(p,typeof(T)) as T;
    }

    private static void Check(int code)
    {
        if(code!=0) throw new InvalidOperationException("NVAPI DRS: "+code);
    }

    internal NvidiaProfiles()
    {
        Check(Api<Init>(0x0150e828)());
        Check(Api<Create>(0x0694d52e)(out session));
        try { if(StoreFile==null)Check(Api<SessionCall>(0x375dbd6b)(session)); else UseFile(0xd3ede889); }
        catch { Dispose(); throw; }
    }

    private void UseFile(uint call)
    {
        IntPtr path=Marshal.AllocHGlobal(UnicodeBytes);
        try
        {
            Marshal.Copy(new byte[UnicodeBytes],0,path,UnicodeBytes);
            Marshal.Copy(StoreFile.ToCharArray(),0,path,StoreFile.Length);
            Check(Api<FileCall>(call)(session,path));
        }
        finally {Marshal.FreeHGlobal(path);}
    }

    private static IntPtr Buffer(int size,int version)
    {
        var p=Marshal.AllocHGlobal(size);
        Marshal.Copy(new byte[size],0,p,size);
        Marshal.WriteInt32(p,size|(version<<16));
        return p;
    }

    internal sealed class Profile
    {
        internal IntPtr Handle;
        internal string Name, App;
        internal uint Apps;
        internal int Value;
        internal bool Override;
    }

    internal Profile Read(string exe)
    {
        if(!File.Exists(exe)) return null;
        IntPtr p=Buffer(ApplicationSize,4);
        try
        {
            IntPtr handle;
            if(Api<Find>(0xeee566b2)(session,exe,out handle,p)!=0) return null;
            var info=new Profile {Handle=handle,App=Marshal.PtrToStringUni(IntPtr.Add(p,8))};
            IntPtr meta=Buffer(ProfileSize,1);
            try
            {
                Check(Api<ProfileCall>(0x61cd6fd6)(session,handle,meta));
                info.Name=Marshal.PtrToStringUni(IntPtr.Add(meta,4));
                info.Apps=(uint)Marshal.ReadInt32(meta,4+UnicodeBytes+8);
            }
            finally { Marshal.FreeHGlobal(meta); }

            var fps=ReadValue(info,FpsId);
            info.Value=fps.Effective;
            info.Override=fps.Custom.HasValue;
            return info;
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    internal sealed class DriverValue
    {
        internal int Effective;
        internal int? Custom;
        internal int Origin = -1;
    }

    internal DriverValue ReadValue(Profile profile,uint id)
    {
        IntPtr buffer=Buffer(SettingSize,1);
        try
        {
            uint reserved=0;
            int code=SeesInternal ? Api<ReadAnySetting>(ReadAny)(session,profile.Handle,id,buffer,ref reserved) :
                Api<ReadSetting>(0x73bf8338)(session,profile.Handle,id,buffer);
            if(code==-160)return new DriverValue();
            Check(code);
            if(Marshal.ReadInt32(buffer,SettingType)!=0)throw new InvalidDataException("NVIDIA 设置类型不匹配。");
            int value=Marshal.ReadInt32(buffer,CurrentValue);
            bool custom=Marshal.ReadInt32(buffer,Location)==0 && Marshal.ReadInt32(buffer,Predefined)==0;
            return new DriverValue {Effective=value,Custom=custom?(int?)value:null,Origin=Marshal.ReadInt32(buffer,Location)};
        }
        finally {Marshal.FreeHGlobal(buffer);}
    }

    internal Profile Global()
    {
        IntPtr handle;
        Check(Api<ProfileHandle>(0x617bff9f)(session,out handle));
        return new Profile { Handle=handle, Name="Global" };
    }

    internal void SetValue(Profile profile,uint id,int? value)
    {
        if(value.HasValue)
        {
            IntPtr buffer=Buffer(SettingSize,1);
            try
            {
                Marshal.WriteInt32(buffer,SettingId,(int)id);
                Marshal.WriteInt32(buffer,CurrentValue,value.Value);
                Check(SeesInternal ? Api<WriteAnySetting>(WriteAny)(session,profile.Handle,buffer,0,0) :
                    Api<ProfileCall>(0x577dd202)(session,profile.Handle,buffer));
            }
            finally {Marshal.FreeHGlobal(buffer);}
        }
        else if(ReadValue(profile,id).Custom.HasValue)
            Check(Api<DeleteSetting>(SeesInternal ? DeleteAny : 0xe4a26362)(session,profile.Handle,id));
    }

    internal void Save()
    {
        if(StoreFile==null)Check(Api<SessionCall>(0xfcbc7e14)(session)); else UseFile(0x2be25df8);
    }

    internal void Write(Profile profile,int? fps)
    {
        SetValue(profile,FpsId,fps);
        Save();
    }

    public void Dispose()
    {
        if(session==IntPtr.Zero) return;
        Api<SessionCall>(0xdad9cff8)(session);
        session=IntPtr.Zero;
    }
}
