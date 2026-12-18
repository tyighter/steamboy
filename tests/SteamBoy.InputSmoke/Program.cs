using System.Reflection;
using FakeSteam;
var type=typeof(Settings).Assembly.GetType("FakeSteam.Windows.DirectInputPad")!;
var map=type.GetMethod("Map",BindingFlags.Static|BindingFlags.NonPublic)!;
byte[] Neutral(){var s=new byte[80];BitConverter.GetBytes(32767).CopyTo(s,0);BitConverter.GetBytes(32767).CopyTo(s,4);for(int i=0;i<4;i++)BitConverter.GetBytes(uint.MaxValue).CopyTo(s,32+i*4);return s;}
(ushort Buttons,short X,short Y) Read(byte[] state,bool ps=false)=>((ushort,short,short))map.Invoke(null,[state,ps])!;
void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
var desktopType = typeof(Settings).Assembly.GetType("FakeSteam.Windows.Desktop")!;
var steamSurface = desktopType.GetMethod("IsSteamReturnSurface", BindingFlags.Static | BindingFlags.NonPublic)!;
bool SteamSurface(string name, string title) => (bool)steamSurface.Invoke(null, [name, title])!;
Check(SteamSurface("SDL_app", "Steam") && SteamSurface("SDL_app", "Steam Big Picture Mode"),
    "Return recovery recognizes both Steam surfaces");
Check(!SteamSurface("SDL_app", "Steam Guard") && !SteamSurface("SDL_app", "Friends List") &&
    !SteamSurface("#32770", "Steam") && !SteamSurface("SDL_app", ""),
    "Return recovery excludes Steam prompts and auxiliary windows");
Check(Read(Neutral())==(0,0,0),"Centred controller is neutral");
foreach(var (index,mask) in new[]{(0,0x1000),(1,0x2000),(2,0x4000),(3,0x8000),(4,0x100),(5,0x200),(8,0x20),(9,0x10),(10,0x40)}){var state=Neutral();state[48+index]=128;Check(Read(state).Buttons==mask,"Generic button "+index);}
foreach(var (index,mask) in new[]{(1,0x1000),(2,0x2000),(0,0x4000),(3,0x8000)}){var state=Neutral();state[48+index]=128;Check(Read(state,true).Buttons==mask,"PlayStation face button "+index);}
ushort[] hats=[1,9,8,10,2,6,4,5];for(int i=0;i<8;i++){var state=Neutral();BitConverter.GetBytes((uint)(i*4500)).CopyTo(state,32);Check(Read(state).Buttons==hats[i],"D-pad direction "+i);}
var full=Neutral();BitConverter.GetBytes(0).CopyTo(full,0);BitConverter.GetBytes(65534).CopyTo(full,4);Check(Read(full).X==-32767&&Read(full).Y==-32767,"Stick range and vertical inversion");
using(var input=(IDisposable)Activator.CreateInstance(type,true)!){var read=type.GetMethod("Read")!;for(int i=0;i<3;i++)read.Invoke(input,[null,null,null]);Console.WriteLine("PASS Native DirectInput enumeration and polling");}
var padType=typeof(Settings).Assembly.GetType("FakeSteam.Windows.Gamepad")!;using(var pad=(IDisposable)Activator.CreateInstance(padType,true)!){padType.GetMethod("Poll")!.Invoke(pad,[true,false]);padType.GetMethod("Reset")!.Invoke(pad,null);Console.WriteLine("PASS Combined input polling and reset");}

using (var pad = (IDisposable)Activator.CreateInstance(padType, true)!)
{
    var poll = padType.GetMethod("PollButtons", BindingFlags.Instance | BindingFlags.NonPublic)!;
    string? Input(ushort directions, ushort dpad, long time, bool walking = false) =>
        poll.Invoke(pad, [directions, dpad, walking, false, false, time])?.ToString();
    Check(Input(0x40, 0, 100) == "ManageGame" && Input(0x40, 0, 600) is null &&
        Input(0, 0, 700) is null && Input(0x40, 0, 800) == "ManageGame",
        "L3 requests game management once per press");
    Input(0, 0, 900);
    Check(Input(2, 2, 1000) == "Down" && Input(2, 2, 1360) is null && Input(2, 2, 2500) is null,
        "A held D-pad press moves a selector exactly once");
    Check(Input(0, 0, 2510) is null && Input(2, 2, 2520) == "Down" &&
        Input(0, 0, 2530) is null && Input(2, 2, 2540) == "Down",
        "Rapid release and repress still delivers both taps");
    Check(Input(10, 10, 2560) is null && Input(8, 8, 2570) is null &&
        Input(0, 0, 2580) is null && Input(8, 8, 2590) == "Next",
        "A change through a diagonal during one press does not move a second space");
    Input(0, 0, 2600);
    Check(Input(8, 0, 2610) == "Next" && Input(8, 0, 2900) is null && Input(8, 0, 2970) == "Next",
        "The analog stick keeps hold-to-scroll navigation");
    Input(0, 0, 2980);
    Check(Input(9, 9, 3000, walking: true) == "NorthEast" &&
        Input(9, 9, 3120, walking: true) == "NorthEast", "Adventure still accepts held diagonal walking");

    var echoType = padType.GetNestedType("DirectionEcho", BindingFlags.NonPublic)!;
    var echo = Activator.CreateInstance(echoType, true)!;
    var ignore = echoType.GetMethod("Ignore", BindingFlags.Instance | BindingFlags.NonPublic)!;
    bool Echo(string action, bool controller, long time) =>
        (bool)ignore.Invoke(echo, [Enum.Parse(ignore.GetParameters()[0].ParameterType, action), controller, time])!;
    Check(!Echo("Down", true, 1000) && Echo("Down", false, 1010) &&
        !Echo("Down", false, 1020) && Echo("Down", true, 1030),
        "Controller and keyboard reports pair in either order without losing the next tap");
    Check(!Echo("Next", true, 1100) && !Echo("Next", true, 1110) &&
        Echo("Next", false, 1120) && Echo("Next", false, 1130),
        "Two quick D-pad taps each move once even if their keyboard echoes arrive together");
    Check(!Echo("Up", false, 1200) && !Echo("Up", true, 1400),
        "A later separate input is accepted once the echo window has expired");
}

Exception? keyboardError = null;
var keyboardThread = new Thread(() =>
{
    try
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var keyboard = new FakeSteam.Presentation.OnScreenKeyboard();
        var navigate = keyboard.GetType().GetMethod("Navigate", instance)!;
        var actions = navigate.GetParameters()[0].ParameterType;
        void Key(string action) => navigate.Invoke(keyboard, [Enum.Parse(actions, action)]);
        var text = new System.Windows.Controls.TextBox();
        keyboard.GetType().GetMethod("Attach", instance)!.Invoke(keyboard, [text, false]);
        void Row(int length)
        {
            for (int i = 0; i < length; i++) { Key("Play"); Key("Next"); }
        }
        Row(10);
        Key("Down");
        Key("Play");
        Check(text.Text == "qwertyuiopl", "QWERTY navigation clamps to the end of the shorter second row");
        Key("X");
        Key("Down");
        Key("Next");
        Key("Play");
        Check(text.Text == "qwertyuio", "X and the rightmost backspace key both erase one character");
        Key("Up");
        for (int i = 0; i < 9; i++) Key("Previous");
        Row(9);
        Key("Down");
        for (int i = 0; i < 7; i++) Key("Previous");
        Row(7);
        Check(text.Text == "qwertyuioasdfghjklzxcvbnm", "On-screen typing uses QWERTY rows");
    }
    catch (Exception error) { keyboardError = error; }
});
keyboardThread.SetApartmentState(ApartmentState.STA);
keyboardThread.Start();
keyboardThread.Join();
if (keyboardError != null) throw keyboardError;
using(var pad=(IDisposable)Activator.CreateInstance(padType,true)!){
 const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 var sampler=padType.GetField("sampler",hidden)!.GetValue(pad)!;var samplerType=sampler.GetType();var gate=samplerType.GetField("gate",hidden)!.GetValue(sampler)!;
 var snapshotType=typeof(Settings).Assembly.GetType("FakeSteam.Windows.ControllerSnapshot")!;
 Array Frame(ushort buttons){var frame=Array.CreateInstance(snapshotType,1);frame.SetValue(Activator.CreateInstance(snapshotType,["fixture","Fixture controller",(ulong)buttons,buttons,(short)0,(short)0,(byte)0,(byte)0,(short)0]),0);return frame;}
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

