using System.Runtime.InteropServices;

namespace FakeSteam.Windows;

// DirectInput is kept non-exclusive so Steam and games retain their controller access.
internal sealed class DirectInputPad : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateDevice(IntPtr self, ref Guid id, out IntPtr device, IntPtr outer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumDevices(IntPtr self, uint type, EnumCallback callback, IntPtr context, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumCallback(IntPtr instance, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumObjects(IntPtr self, EnumCallback callback, IntPtr context, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetProperty(IntPtr self, IntPtr property, ref AxisRange range);
    [StructLayout(LayoutKind.Sequential)] private struct AxisRange { public uint Size, HeaderSize, Object, How; public int Min, Max; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Simple(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetFormat(IntPtr self, ref DataFormat format);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Cooperative(IntPtr self, IntPtr window, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetState(IntPtr self, int size, [Out] byte[] state);
    [StructLayout(LayoutKind.Sequential)] private struct ObjectFormat { public IntPtr Guid; public uint Offset, Type, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct DataFormat { public uint Size, ObjectSize, Flags, DataSize, Count; public IntPtr Objects; }
    [DllImport("dinput8.dll", CharSet=CharSet.Unicode)] private static extern int DirectInput8Create(IntPtr module, uint version, ref Guid id, out IntPtr input, IntPtr outer);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint exStyle,string className,string title,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    private sealed record Device(IntPtr Pointer, bool PlayStation, byte Axes, byte Hats, bool Compact, string Id, string Name);
    private readonly List<Device> devices=[];
    private IntPtr input, window;
    private long scanAt;
    private bool disposed,suspended;
    public bool Connected => devices.Count>0;
    internal List<ControllerSnapshot> Snapshots {get;}=[];
    private static T Method<T>(IntPtr pointer,int slot) where T:Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(pointer),slot*IntPtr.Size));

    public bool Read(out ushort buttons,out short x,out short y)
    {
        buttons=0;x=y=0;Snapshots.Clear();if(disposed||suspended)return false;
        if(Environment.TickCount64>=scanAt){scanAt=Environment.TickCount64+3000;Scan();}
        bool connected=false;
        for(int i=devices.Count-1;i>=0;i--)
        {
            var device=devices[i];var pointer=device.Pointer;
            Method<Simple>(pointer,25)(pointer);var state=new byte[80];
            var result=Method<GetState>(pointer,9)(pointer,state.Length,state);
            if(result<0){Method<Simple>(pointer,7)(pointer);Method<Simple>(pointer,25)(pointer);result=Method<GetState>(pointer,9)(pointer,state.Length,state);}
            if(result<0)continue;
            connected=true;
            if((device.Axes&1)==0)BitConverter.GetBytes(32767).CopyTo(state,0);
            if((device.Axes&2)==0)BitConverter.GetBytes(32767).CopyTo(state,4);
            for(int hat=0;hat<4;hat++)if((device.Hats&(1<<hat))==0)BitConverter.GetBytes(uint.MaxValue).CopyTo(state,32+hat*4);
            ulong raw=0;for(int button=0;button<32;button++)if((state[48+button]&128)!=0)raw|=1UL<<button;
            if(device.Compact){state[56]=state[54];state[57]=state[55];}
            var mapped=Map(state,device.PlayStation);
            Snapshots.Add(new(device.Id,device.Name,raw,mapped.Buttons,mapped.X,mapped.Y));
            if(buttons==0&&(mapped.Buttons!=0||Math.Abs((int)mapped.X)>15500||Math.Abs((int)mapped.Y)>15500)){buttons=mapped.Buttons;x=mapped.X;y=mapped.Y;}
        }
        return connected;
    }

    internal static (ushort Buttons,short X,short Y) Map(byte[] state,bool playStation)
    {
        if(state.Length<80)return default;
        ushort buttons=0;
        void Button(int index,ushort value){if((state[48+index]&0x80)!=0)buttons|=value;}
        Button(playStation?1:0,0x1000);Button(playStation?2:1,0x2000);
        Button(playStation?0:2,0x4000);Button(3,0x8000);
        Button(4,0x100);Button(5,0x200);Button(8,0x20);Button(9,0x10);Button(10,0x40);
        for(int i=0;i<4;i++)
        {
            var pov=BitConverter.ToUInt32(state,32+i*4);
            if((pov&0xffff)==0xffff||pov>35999)continue;
            var direction=((pov+2250)/4500)%8;
            if(direction is 7 or 0 or 1)buttons|=1;
            if(direction is 1 or 2 or 3)buttons|=8;
            if(direction is 3 or 4 or 5)buttons|=2;
            if(direction is 5 or 6 or 7)buttons|=4;
        }
        return(buttons,Axis(BitConverter.ToInt32(state,0)),(short)-Axis(BitConverter.ToInt32(state,4)));
    }
    private static short Axis(int value)=>(short)Math.Clamp(value-32767,-32767,32767);

    private void Scan()
    {
        if(input==IntPtr.Zero)
        {
            var id=new Guid("BF798031-483A-4DA2-AA99-5D64ED369700");
            if(DirectInput8Create(GetModuleHandle(null),0x800,ref id,out input,IntPtr.Zero)<0)return;
        }
        if(window==IntPtr.Zero)window=CreateWindowEx(0,"STATIC","SteamBoy controller input",0,0,0,0,0,IntPtr.Zero,IntPtr.Zero,GetModuleHandle(null),IntPtr.Zero);
        if(window==IntPtr.Zero)return;
        var found=new HashSet<Guid>();var existing=instances;
        EnumCallback callback=(instance,_)=>
        {
            var id=Marshal.PtrToStructure<Guid>(instance+4);found.Add(id);
            if(existing.ContainsKey(id))return 1;
            var name=(Marshal.PtrToStringUni(instance+560,260)??"DirectInput controller").TrimEnd('\0');
            if(Method<CreateDevice>(input,3)(input,ref id,out var pointer,IntPtr.Zero)<0)return 1;
            if(!Configure(pointer,out var axes,out var hats,out var compact)){Marshal.Release(pointer);return 1;}
            var ps=name.Contains("Wireless Controller",StringComparison.OrdinalIgnoreCase)||name.Contains("Dual",StringComparison.OrdinalIgnoreCase)||name.Contains("PlayStation",StringComparison.OrdinalIgnoreCase)||name.Contains("Rumblepad",StringComparison.OrdinalIgnoreCase)||name.Contains("F310",StringComparison.OrdinalIgnoreCase)||name.Contains("F710",StringComparison.OrdinalIgnoreCase);
            var device=new Device(pointer,ps,axes,hats,compact,"dinput:"+id,name);devices.Add(device);existing[id]=device;return 1;
        };
        if(Method<EnumDevices>(input,4)(input,4,callback,IntPtr.Zero,1)<0)return;
        foreach(var id in existing.Keys.Where(id=>!found.Contains(id)).ToArray())
        {var device=existing[id];Method<Simple>(device.Pointer,8)(device.Pointer);Marshal.Release(device.Pointer);devices.Remove(device);existing.Remove(id);}
        GC.KeepAlive(callback);
    }
    private readonly Dictionary<Guid,Device> instances=[];
    private bool Configure(IntPtr pointer,out byte axes,out byte hats,out bool compact)
    {
        // Build a DIJOYSTATE-compatible format from actual objects. Missing hats/axes
        // must not be mistaken for an up/left press on digital-only controllers.
        var entries=new List<ObjectFormat>();var allocations=new List<IntPtr>();
        byte foundAxes=0,foundHats=0;int hatCount=0,maxButton=-1;
        var xId=new Guid("A36D02E0-C9F3-11CF-BFC7-444553540000");
        var yId=new Guid("A36D02E1-C9F3-11CF-BFC7-444553540000");
        EnumCallback callback=(info,_)=>
        {
            var id=Marshal.PtrToStructure<Guid>(info+4);var type=(uint)Marshal.ReadInt32(info,24);
            var kind=type&255;uint offset;
            if((kind&2)!=0&&(id==xId||id==yId))
            {
                offset=id==xId?0u:4u;
                var range=new AxisRange{Size=24,HeaderSize=16,Object=type,How=2,Min=0,Max=65534};
                if(Method<SetProperty>(pointer,6)(pointer,(IntPtr)4,ref range)<0)return 1;
                foundAxes|=(byte)(id==xId?1:2);
            }
            else if((kind&16)!=0&&hatCount<4){offset=(uint)(32+hatCount*4);foundHats|=(byte)(1<<hatCount++);}
            else if((kind&12)!=0&&((type>>8)&65535)<32){var index=(int)((type>>8)&65535);offset=(uint)(48+index);maxButton=Math.Max(maxButton,index);}
            else return 1;
            var guid=Marshal.AllocHGlobal(16);Marshal.StructureToPtr(id,guid,false);allocations.Add(guid);
            entries.Add(new(){Guid=guid,Offset=offset,Type=type});return 1;
        };
        IntPtr objects=IntPtr.Zero;axes=0;hats=0;compact=false;
        try
        {
            if(Method<EnumObjects>(pointer,4)(pointer,callback,IntPtr.Zero,0)<0||entries.Count==0)return false;
            var size=Marshal.SizeOf<ObjectFormat>();objects=Marshal.AllocHGlobal(size*entries.Count);
            for(int i=0;i<entries.Count;i++)Marshal.StructureToPtr(entries[i],objects+i*size,false);
            var format=new DataFormat{Size=(uint)Marshal.SizeOf<DataFormat>(),ObjectSize=(uint)size,Flags=1,DataSize=80,Count=(uint)entries.Count,Objects=objects};
            if(Method<SetFormat>(pointer,11)(pointer,ref format)<0)return false;
            if(Method<Cooperative>(pointer,13)(pointer,window,10)<0)return false;
            Method<Simple>(pointer,7)(pointer);axes=foundAxes;hats=foundHats;compact=maxButton==7;return true;
        }
        finally{if(objects!=IntPtr.Zero)Marshal.FreeHGlobal(objects);foreach(var p in allocations)Marshal.FreeHGlobal(p);GC.KeepAlive(callback);}
    }
    internal void SetSuspended(bool value){if(suspended==value)return;suspended=value;if(value){foreach(var device in devices)Method<Simple>(device.Pointer,8)(device.Pointer);Snapshots.Clear();}else scanAt=0;}
    public void Dispose(){if(disposed)return;disposed=true;foreach(var d in devices){Method<Simple>(d.Pointer,8)(d.Pointer);Marshal.Release(d.Pointer);}devices.Clear();instances.Clear();if(input!=IntPtr.Zero){Marshal.Release(input);input=IntPtr.Zero;}if(window!=IntPtr.Zero){DestroyWindow(window);window=IntPtr.Zero;}}
}
