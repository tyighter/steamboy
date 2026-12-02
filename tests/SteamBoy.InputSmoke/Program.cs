using System.Reflection;
using FakeSteam;
var type=typeof(Settings).Assembly.GetType("FakeSteam.Windows.DirectInputPad")!;
var map=type.GetMethod("Map",BindingFlags.Static|BindingFlags.NonPublic)!;
byte[] Neutral(){var s=new byte[80];BitConverter.GetBytes(32767).CopyTo(s,0);BitConverter.GetBytes(32767).CopyTo(s,4);for(int i=0;i<4;i++)BitConverter.GetBytes(uint.MaxValue).CopyTo(s,32+i*4);return s;}
(ushort Buttons,short X,short Y) Read(byte[] state,bool ps=false)=>((ushort,short,short))map.Invoke(null,[state,ps])!;
void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
Check(Read(Neutral())==(0,0,0),"Centred controller is neutral");
foreach(var (index,mask) in new[]{(0,0x1000),(1,0x2000),(2,0x4000),(3,0x8000),(4,0x100),(5,0x200),(8,0x20),(9,0x10)}){var state=Neutral();state[48+index]=128;Check(Read(state).Buttons==mask,"Generic button "+index);}
foreach(var (index,mask) in new[]{(1,0x1000),(2,0x2000),(0,0x4000),(3,0x8000)}){var state=Neutral();state[48+index]=128;Check(Read(state,true).Buttons==mask,"PlayStation face button "+index);}
ushort[] hats=[1,9,8,10,2,6,4,5];for(int i=0;i<8;i++){var state=Neutral();BitConverter.GetBytes((uint)(i*4500)).CopyTo(state,32);Check(Read(state).Buttons==hats[i],"D-pad direction "+i);}
var full=Neutral();BitConverter.GetBytes(0).CopyTo(full,0);BitConverter.GetBytes(65534).CopyTo(full,4);Check(Read(full).X==-32767&&Read(full).Y==-32767,"Stick range and vertical inversion");
using(var input=(IDisposable)Activator.CreateInstance(type,true)!){var read=type.GetMethod("Read")!;for(int i=0;i<3;i++)read.Invoke(input,[null,null,null]);Console.WriteLine("PASS Native DirectInput enumeration and polling");}
var padType=typeof(Settings).Assembly.GetType("FakeSteam.Windows.Gamepad")!;using(var pad=(IDisposable)Activator.CreateInstance(padType,true)!){padType.GetMethod("Poll")!.Invoke(pad,[true,false]);padType.GetMethod("Reset")!.Invoke(pad,null);Console.WriteLine("PASS Combined input polling and reset");}

var keyboard = typeof(Settings).Assembly.GetType("FakeSteam.Presentation.OnScreenKeys")!;
var layout = (string[])keyboard.GetField("Qwerty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
Check(string.Concat(layout.Skip(10).Take(10)) == "qwertyuiop" &&
    string.Concat(layout.Skip(20).Take(10)) == "asdfghjkl" &&
    string.Concat(layout.Skip(30).Take(10)) == "zxcvbnm", "On-screen typing uses QWERTY rows");
var moveKey = keyboard.GetMethod("Move", BindingFlags.Static | BindingFlags.NonPublic)!;
int MoveKey(int index, string direction) => (int)moveKey.Invoke(null,
    [layout, index, Enum.Parse(moveKey.GetParameters()[2].ParameterType, direction)])!;
Check(MoveKey(19, "Down") == 28 && MoveKey(28, "Down") == 36 && MoveKey(36, "Next") == 36,
    "Keyboard navigation skips blank cells and keeps movement on the selected row");

using(var pad=(IDisposable)Activator.CreateInstance(padType,true)!){
 const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 var sampler=padType.GetField("sampler",hidden)!.GetValue(pad)!;var samplerType=sampler.GetType();var gate=samplerType.GetField("gate",hidden)!.GetValue(sampler)!;
 var snapshotType=typeof(Settings).Assembly.GetType("FakeSteam.Windows.ControllerSnapshot")!;
 Array Frame(ushort buttons){var frame=Array.CreateInstance(snapshotType,1);frame.SetValue(Activator.CreateInstance(snapshotType,["fixture","Fixture controller",(ulong)buttons,buttons,(short)0,(short)0]),0);return frame;}
 void Publish(ushort buttons)=>samplerType.GetMethod("Publish",hidden)!.Invoke(sampler,[Frame(buttons)]);
 ushort ReadBuffered(){var frame=(Array)samplerType.GetMethod("Read",hidden)!.Invoke(sampler,null)!;return (ushort)snapshotType.GetProperty("Buttons")!.GetValue(frame.GetValue(0))!;}
 lock(gate){
  Publish(0);samplerType.GetMethod("Reset",hidden)!.Invoke(sampler,null);
  Publish(0x1000);Publish(0);Check(ReadBuffered()==0x1000&&ReadBuffered()==0,"A complete brief tap survives until the UI reads it");
  padType.GetField("previous",hidden)!.SetValue(pad,(ushort)0);padType.GetMethod("Reset")!.Invoke(pad,null);
  var arm=padType.GetMethod("ArmInput",hidden)!;Check((bool)arm.Invoke(pad,[(ushort)0x1000])!,"First fresh A press after reset is accepted without a neutral sample");
  Publish(0x1000);padType.GetField("previous",hidden)!.SetValue(pad,(ushort)0x1000);padType.GetMethod("Reset")!.Invoke(pad,null);
  Check(!(bool)arm.Invoke(pad,[(ushort)0x1000])!,"A button held across reset is suppressed");arm.Invoke(pad,[(ushort)0]);Check((bool)arm.Invoke(pad,[(ushort)0x1000])!,"That button works immediately after release and repress");
 }
 ((Task)padType.GetMethod("SetGameInput",hidden)!.Invoke(pad,[true])!).GetAwaiter().GetResult();Check((bool)samplerType.GetField("directInputPaused",hidden)!.GetValue(sampler)!,"Game handoff pauses launcher DirectInput acquisition");
 ((Task)padType.GetMethod("SetGameInput",hidden)!.Invoke(pad,[false])!).GetAwaiter().GetResult();Check(!(bool)samplerType.GetField("directInputPaused",hidden)!.GetValue(sampler)!,"Returning to the launcher resumes DirectInput sampling");
 using var sampled=new ManualResetEventSlim();var calls=0;
 var supplier=new Func<Array>(()=>{var count=Interlocked.Increment(ref calls);var frame=Frame(count==2?(ushort)0x1000:(ushort)0);if(count>=4)sampled.Set();return frame;});
 var constructor=samplerType.GetConstructors(hidden).Single();var delegateType=constructor.GetParameters()[0].ParameterType;
 var argument=System.Linq.Expressions.Expression.Parameter(delegateType.GenericTypeArguments[0]);
 var invoke=System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(supplier));
 var body=System.Linq.Expressions.Expression.Convert(invoke,delegateType.GenericTypeArguments[1]);
 var callback=System.Linq.Expressions.Expression.Lambda(delegateType,body,argument).Compile();
 using var independent=(IDisposable)constructor.Invoke([callback]);
 Check(sampled.Wait(TimeSpan.FromSeconds(3)),"Sampling continues while the UI thread is blocked");
 var buffered=new List<ushort>();for(var i=0;i<3;i++){var frame=(Array)samplerType.GetMethod("Read",hidden)!.Invoke(independent,null)!;buffered.Add((ushort)snapshotType.GetProperty("Buttons")!.GetValue(frame.GetValue(0))!);}
 Check(buffered.SequenceEqual(new ushort[]{0,0x1000,0}),"Background sampling preserves both edges of a tap during that stall");

}
