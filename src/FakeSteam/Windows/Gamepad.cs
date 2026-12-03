using System.Runtime.InteropServices;



namespace FakeSteam.Windows;



internal enum PadAction { Previous, Next, Up, Down, Play, Details, Steam, AddTrailer, X, Refresh, Settings, Exit,

    NorthEast, SouthEast, SouthWest, NorthWest, Search }



internal sealed class Gamepad : IDisposable

{

    private const ushort DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008;

    private const ushort A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    private const ushort LeftShoulder = 0x0100, RightShoulder = 0x0200;

    private const ushort View = 0x0020, Start = 0x0010;

    private const ushort RecognizedButtons=DpadUp|DpadDown|DpadLeft|DpadRight|A|B|X|Y|LeftShoulder|RightShoulder|View|Start;
    private int slot = -1;
    internal List<ControllerSnapshot> Snapshots {get;}=[];
    internal string ActiveControllerId {get;private set;}="";
    internal bool FastRepeat {get;private set;}
    private int directionRepeats;

    private ushort previous;
    private ushort blockedButtons;

    private long repeatAt;

    private bool wasDeliberate;

    public System.Windows.Vector Movement { get; private set; }

    private readonly ControllerSampler sampler=new(ReadControllers);
    public bool Connected => slot >= 0 || sampler.Connected;
    internal Task SetGameInput(bool gameRunning)=>sampler.SetDirectInputPaused(gameRunning);
    public void Dispose() => sampler.Dispose();



    [StructLayout(LayoutKind.Sequential)]

    private struct State

    {

        public uint Packet;

        public ushort Buttons;

        public byte LeftTrigger, RightTrigger;

        public short LeftX, LeftY, RightX, RightY;

    }



    [DllImport("xinput1_4.dll")]

    private static extern uint XInputGetState(uint index, out State state);



    public void Reset()

    {

        Movement = default;


        blockedButtons=sampler.Connected?sampler.HeldControls:(ushort)(blockedButtons|previous);sampler.Reset();
        previous = 0;

        repeatAt = 0;directionRepeats=0;FastRepeat=false;

    }



    private bool ArmInput(ushort buttons)
    {
        blockedButtons&=buttons;
        if((buttons & ~blockedButtons)!=0)return true;
        Movement=default;return false;
    }

    private static ControllerSnapshot[] ReadControllers(DirectInputPad directInput)
    {
        var samples=new List<ControllerSnapshot>();
        for(uint index=0;index<4;index++)if(XInputGetState(index,out var current)==0)
            samples.Add(new("xinput:"+index,"Xbox controller "+(index+1),current.Buttons,current.Buttons,current.LeftX,current.LeftY));
        directInput.Read(out _,out _,out _);samples.AddRange(directInput.Snapshots);return samples.ToArray();
    }

    private static int NavigationDelay(bool firstPress,bool deliberate) => deliberate ? (firstPress ? 500 : 280) : (firstPress ? 350 : 120);



    public PadAction? Poll(bool eightDirections = false, bool deliberateNavigation = false) =>
        PollCore(eightDirections, deliberateNavigation, keyboard: false);

    internal PadAction? PollKeyboard() => PollCore(false, false, keyboard: true);

    private PadAction? PollCore(bool eightDirections, bool deliberateNavigation, bool keyboard)

    {

        State state = default;Snapshots.Clear();Snapshots.AddRange(sampler.Read());
        slot=Snapshots.Any(s=>s.Id.StartsWith("xinput:"))?0:-1;
        if(Snapshots.Count==0){Movement=default;previous=0;return null;}
        var ordered=Snapshots.OrderBy(s=>ControllerProfiles.Get(s.Id).Bindings is null?1:0).ToArray();
        var chosen=ordered.FirstOrDefault(s=>(ControllerProfiles.Map(s)&RecognizedButtons)!=0)??ordered.FirstOrDefault(s=>
            (long)s.X*s.X+(long)s.Y*s.Y>(long)ControllerProfiles.Threshold(s.Id)*ControllerProfiles.Threshold(s.Id))??ordered[0];
        ActiveControllerId=chosen.Id;
        state.Buttons=ControllerProfiles.Map(chosen);state.LeftX=chosen.X;state.LeftY=chosen.Y;
        var threshold=ControllerProfiles.Threshold(chosen.Id);
        var buttons=(ushort)(state.Buttons & RecognizedButtons);

        if (eightDirections && (long)state.LeftX * state.LeftX + (long)state.LeftY * state.LeftY > (long)threshold * threshold)

        {

            if (Math.Abs((int)state.LeftX) > Math.Abs((int)state.LeftY) * .4142)

                buttons |= state.LeftX < 0 ? DpadLeft : DpadRight;

            if (Math.Abs((int)state.LeftY) > Math.Abs((int)state.LeftX) * .4142)

                buttons |= state.LeftY < 0 ? DpadDown : DpadUp;

        }

        else if (!eightDirections && Math.Abs((int)state.LeftX) >= Math.Abs((int)state.LeftY))

        {

            if (state.LeftX < -threshold) buttons |= DpadLeft;

            if (state.LeftX > threshold) buttons |= DpadRight;

        }

        else if (!eightDirections)

        {

            if (state.LeftY < -threshold) buttons |= DpadDown;

            if (state.LeftY > threshold) buttons |= DpadUp;

        }

        if(!ArmInput(buttons)){previous=0;return null;}
        buttons=(ushort)(buttons & ~blockedButtons);
        Movement = eightDirections ? new System.Windows.Vector(

            ((buttons & DpadRight) != 0 ? 1 : 0)-((buttons & DpadLeft) != 0 ? 1 : 0),

            ((buttons & DpadDown) != 0 ? 1 : 0)-((buttons & DpadUp) != 0 ? 1 : 0)) : default;



        if(deliberateNavigation != wasDeliberate)

        {

            wasDeliberate=deliberateNavigation;

            repeatAt=Environment.TickCount64+NavigationDelay(true,deliberateNavigation);

        }

        var pressed = (ushort)(buttons & ~previous);

        previous = buttons;

        if(ButtonAction(pressed) is {} buttonAction)return buttonAction;

        const ushort directions = DpadUp | DpadDown | DpadLeft | DpadRight;

        if ((buttons & directions) == 0) { repeatAt = 0; directionRepeats=0;FastRepeat=false; return null; }

        var now = Environment.TickCount64;

        if ((pressed & directions) == 0 && now < repeatAt) return null;

        directionRepeats=(pressed & directions)!=0?0:directionRepeats+1;FastRepeat=!deliberateNavigation&&directionRepeats>=8;
        var firstPress = (pressed & directions) != 0;
        repeatAt = now + (keyboard ? (firstPress ? 240 : 75)
            : FastRepeat ? 65 : NavigationDelay(firstPress, deliberateNavigation));

        if (eightDirections)

        {

            repeatAt = now + 110;

            if ((buttons & (DpadUp | DpadRight)) == (DpadUp | DpadRight)) return PadAction.NorthEast;

            if ((buttons & (DpadDown | DpadRight)) == (DpadDown | DpadRight)) return PadAction.SouthEast;

            if ((buttons & (DpadDown | DpadLeft)) == (DpadDown | DpadLeft)) return PadAction.SouthWest;

            if ((buttons & (DpadUp | DpadLeft)) == (DpadUp | DpadLeft)) return PadAction.NorthWest;

        }

        if ((buttons & DpadLeft) != 0) return PadAction.Previous;

        if ((buttons & DpadRight) != 0) return PadAction.Next;

        return (buttons & DpadUp) != 0 ? PadAction.Up : PadAction.Down;

    }
    internal static PadAction? ButtonAction(ushort pressed){
        pressed&=RecognizedButtons;
        if ((pressed & A) != 0) return PadAction.Play;

        if ((pressed & B) != 0) return PadAction.Exit;

        if ((pressed & X) != 0) return PadAction.X;

        if ((pressed & Y) != 0) return PadAction.Steam;

        if ((pressed & LeftShoulder) != 0) return PadAction.AddTrailer;

        if ((pressed & RightShoulder) != 0) return PadAction.Details;

        if ((pressed & View) != 0) return PadAction.Settings;

        if ((pressed & Start) != 0) return PadAction.Search;



        return null;
    }

}



