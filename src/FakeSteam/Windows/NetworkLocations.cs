using System.Runtime.InteropServices;

namespace FakeSteam.Windows;

internal static class NetworkLocations
{
    internal sealed record Location(string Path,string Name);
    public static string Normalize(string path){
        path=path.Trim().Trim('"');
        if(Uri.TryCreate(path,UriKind.Absolute,out var uri)&&uri.Host.Length>0&&(uri.Scheme=="smb"||uri.IsFile))
            return @"\\"+uri.Host+Uri.UnescapeDataString(uri.AbsolutePath).Replace('/','\\').TrimEnd('\\');
        return path.StartsWith("//",StringComparison.Ordinal)?path.Replace('/','\\'):path;
    }
    public static bool IsServer(string path)=>path.StartsWith(@"\\",StringComparison.Ordinal)&&path.Trim('\\').Split('\\',StringSplitOptions.RemoveEmptyEntries).Length==1;
    public static bool NeedsSignIn(Exception error)=>error is UnauthorizedAccessException || (error.HResult&0xFFFF) is 86 or 1326 or 1244;
    public static bool SignIn(IntPtr owner,string path){
        var parts=path.Trim('\\').Split('\\',StringSplitOptions.RemoveEmptyEntries);if(parts.Length<2)return false;
        var resource=new NetworkResource{Type=1,RemoteName=@"\\"+parts[0]+@"\"+parts[1]};
        // Windows owns the credential dialog; the launcher never receives or saves passwords.
        return WNetAddConnection3(owner,ref resource,null,null,0x18)==0;
    }
    public static Location[] Servers(){
        var result=new List<Location>();IntPtr buffer=IntPtr.Zero;var resume=0;
        try{
            var error=NetServerEnum(null,101,out buffer,-1,out var count,out _,3,null,ref resume);
            if(error is 0 or 234)for(var i=0;i<count;i++){
                var item=Marshal.PtrToStructure<ServerInfo>(IntPtr.Add(buffer,i*Marshal.SizeOf<ServerInfo>()));
                if(!string.IsNullOrWhiteSpace(item.Name))result.Add(new(@"\\"+item.Name,item.Name));
            }
        }finally{if(buffer!=IntPtr.Zero)NetApiBufferFree(buffer);}
        return result.ToArray();
    }
    public static Location[] Shares(string server){
        var result=new List<Location>();IntPtr buffer=IntPtr.Zero;var resume=0;
        try{
            var error=NetShareEnum(server,1,out buffer,-1,out var count,out _,ref resume);
            if(error is not (0 or 234))throw new IOException(error==5?@"Windows needs permission to list this server's shares. Enter the full share path, such as \\server\share.":"This server's shares could not be listed. You can enter a full share path instead.");
            for(var i=0;i<count;i++){
                var item=Marshal.PtrToStructure<ShareInfo>(IntPtr.Add(buffer,i*Marshal.SizeOf<ShareInfo>()));
                if((item.Type&0xFFFF)==0&&!string.IsNullOrEmpty(item.Name)&&!item.Name.EndsWith('$'))result.Add(new(server.TrimEnd('\\')+@"\"+item.Name,item.Name));
            }
        }finally{if(buffer!=IntPtr.Zero)NetApiBufferFree(buffer);}
        return result.OrderBy(l=>l.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]private struct ServerInfo{public int Platform;[MarshalAs(UnmanagedType.LPWStr)]public string Name;public int Major,Minor,Type;[MarshalAs(UnmanagedType.LPWStr)]public string Comment;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]private struct ShareInfo{[MarshalAs(UnmanagedType.LPWStr)]public string Name;public uint Type;[MarshalAs(UnmanagedType.LPWStr)]public string Remark;}
    [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]private static extern int NetServerEnum(string? server,int level,out IntPtr buffer,int preferred,out int entries,out int total,int type,string? domain,ref int resume);
    [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]private static extern int NetShareEnum(string server,int level,out IntPtr buffer,int preferred,out int entries,out int total,ref int resume);
    [DllImport("netapi32.dll")]private static extern int NetApiBufferFree(IntPtr buffer);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]private struct NetworkResource{public int Scope,Type,DisplayType,Usage;public string? LocalName,RemoteName,Comment,Provider;}
    [DllImport("mpr.dll",CharSet=CharSet.Unicode)]private static extern int WNetAddConnection3(IntPtr owner,ref NetworkResource resource,string? password,string? user,int flags);
}
