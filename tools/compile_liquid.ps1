param([Parameter(Mandatory=$true)][string]$Source,
      [Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
public static class SteamBoyShaderCompiler {
 [ComImport,Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 private interface Blob {
  [PreserveSig] IntPtr GetBufferPointer();
  [PreserveSig] UIntPtr GetBufferSize();
 }
 [DllImport("d3dcompiler_47.dll",CharSet=CharSet.Ansi)]
 private static extern int D3DCompile(byte[] source,UIntPtr length,string file,IntPtr defines,IntPtr include,string entry,string target,uint flags,uint flags2,out Blob code,out Blob errors);
 public static void Compile(string source,string destination) {
  var text=File.ReadAllBytes(source);Blob code,errors;
  var result=D3DCompile(text,(UIntPtr)text.Length,source,IntPtr.Zero,IntPtr.Zero,"main","ps_3_0",32768,0,out code,out errors);
  try {
   if(result<0)throw new InvalidOperationException(errors==null?"Shader compilation failed":Marshal.PtrToStringAnsi(errors.GetBufferPointer()));
   var bytes=new byte[checked((int)code.GetBufferSize().ToUInt64())];Marshal.Copy(code.GetBufferPointer(),bytes,0,bytes.Length);File.WriteAllBytes(destination,bytes);
  } finally {if(code!=null)Marshal.ReleaseComObject(code);if(errors!=null)Marshal.ReleaseComObject(errors);}
 }
}
'@
[SteamBoyShaderCompiler]::Compile([IO.Path]::GetFullPath($Source),[IO.Path]::GetFullPath($Destination))
