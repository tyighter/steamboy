using System.Text.Json;
namespace FakeSteam.Windows;
internal sealed record ControllerSnapshot(string Id,string Name,ulong RawButtons,ushort Buttons,short X,short Y,
    byte LeftTrigger = 0, byte RightTrigger = 0, short RightX = 0);
internal sealed record ControllerProfile(int DeadZone=47,Dictionary<int,int>? Bindings=null);
internal static class ControllerProfiles
{
    private static string? file;
    private static readonly object gate=new();
    private static Dictionary<string,ControllerProfile> profiles=[];
    internal static void Configure(string directory){lock(gate){var next=Path.Combine(directory,"controller-profiles.json");if(file==next)return;file=next;try{profiles=File.Exists(next)?JsonSerializer.Deserialize<Dictionary<string,ControllerProfile>>(File.ReadAllText(next))??[]:[];}catch(Exception ex)when(ex is IOException or JsonException){profiles=[];}}}
    internal static ControllerProfile Get(string id){lock(gate)return profiles.GetValueOrDefault(id)??new();}
    internal static void Save(string id,ControllerProfile profile){lock(gate){profiles[id]=profile with{DeadZone=Math.Clamp(profile.DeadZone,10,75)};if(file is null)return;Directory.CreateDirectory(Path.GetDirectoryName(file)!);var temporary=file+".tmp";File.WriteAllText(temporary,JsonSerializer.Serialize(profiles));File.Move(temporary,file,true);}}
    internal static ushort Map(ControllerSnapshot snapshot){var result=snapshot.Buttons;var bindings=Get(snapshot.Id).Bindings;if(bindings is null)return result;foreach(var pair in bindings){if(pair.Key is not (0x1000 or 0x2000 or 0x4000 or 0x8000 or 0x100 or 0x200 or 0x20 or 0x10))continue;result&=(ushort)~pair.Key;if(pair.Value>=0&&pair.Value<64&&(snapshot.RawButtons&(1UL<<pair.Value))!=0)result|=(ushort)pair.Key;}return result;}
    internal static int Threshold(string id)=>(int)(32767*Math.Clamp(Get(id).DeadZone,10,75)/100d);
}
