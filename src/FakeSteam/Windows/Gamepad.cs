using System.Runtime.InteropServices;



namespace FakeSteam.Windows;



internal enum PadAction { Previous, Next, Up, Down, Play, Details, Steam, AddTrailer, X, Refresh, Settings, Exit,

    NorthEast, SouthEast, SouthWest, NorthWest, Search, Options, ContextShortcut, ManageGame }



internal sealed class Gamepad : IDisposable

{

    private const ushort DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008;
    private const ushort Directions = DpadUp | DpadDown | DpadLeft | DpadRight;

    private const ushort A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    private const ushort LeftShoulder = 0x0100, RightShoulder = 0x0200;

    private const ushort View = 0x0020, Start = 0x0010, LeftStick = 0x0040;

    private const ushort RecognizedButtons=DpadUp|DpadDown|DpadLeft|DpadRight|A|B|X|Y|LeftShoulder|RightShoulder|View|Start|LeftStick;
    private int slot = -1;
    internal List<ControllerSnapshot> Snapshots {get;}=[];
    internal string ActiveControllerId {get;private set;}="";
    private int directionRepeats;
    private bool dpadHeld, dpadConsumed;
    private readonly DirectionEcho directionEcho = new();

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

        repeatAt = 0;directionRepeats=0;dpadHeld=dpadConsumed=false;
        directionEcho.Clear();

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
            samples.Add(new("xinput:"+index,"Xbox controller "+(index+1),current.Buttons,current.Buttons,current.LeftX,current.LeftY,
                current.LeftTrigger,current.RightTrigger,current.RightX));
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
        if(Snapshots.Count==0)return PollButtons(0, 0, eightDirections, deliberateNavigation, keyboard, Environment.TickCount64);
        var ordered=Snapshots.OrderBy(s=>ControllerProfiles.Get(s.Id).Bindings is null?1:0).ToArray();
        var chosen=ordered.FirstOrDefault(s=>(ControllerProfiles.Map(s)&RecognizedButtons)!=0)??ordered.FirstOrDefault(s=>
            (long)s.X*s.X+(long)s.Y*s.Y>(long)ControllerProfiles.Threshold(s.Id)*ControllerProfiles.Threshold(s.Id))??ordered[0];
        ActiveControllerId=chosen.Id;
        state.Buttons=ControllerProfiles.Map(chosen);state.LeftX=chosen.X;state.LeftY=chosen.Y;
        var threshold=ControllerProfiles.Threshold(chosen.Id);
        var buttons=(ushort)(state.Buttons & RecognizedButtons);
        var dpad = (ushort)(buttons & Directions);

        if (eightDirections && (long)state.LeftX * state.LeftX + (long)state.LeftY * state.LeftY > (long)threshold * threshold)

        {

            if (Math.Abs((int)state.LeftX) > Math.Abs((int)state.LeftY) * .4142)

                buttons |= state.LeftX < 0 ? DpadLeft : DpadRight;

            if (Math.Abs((int)state.LeftY) > Math.Abs((int)state.LeftX) * .4142)

                buttons |= state.LeftY < 0 ? DpadDown : DpadUp;

        }

        else if (!eightDirections && dpad == 0 && Math.Abs((int)state.LeftX) >= Math.Abs((int)state.LeftY))

        {

            if (state.LeftX < -threshold) buttons |= DpadLeft;

            if (state.LeftX > threshold) buttons |= DpadRight;

        }

        else if (!eightDirections && dpad == 0)

        {

            if (state.LeftY < -threshold) buttons |= DpadDown;

            if (state.LeftY > threshold) buttons |= DpadUp;

        }

        return PollButtons(buttons, dpad, eightDirections, deliberateNavigation, keyboard, Environment.TickCount64);
    }

    private PadAction? PollButtons(ushort buttons, ushort dpad, bool eightDirections,
        bool deliberateNavigation, bool keyboard, long now)
    {
        dpadHeld = dpad != 0;
        if (!dpadHeld) dpadConsumed = false;
        if(!ArmInput(buttons)){previous=0;directionRepeats=0;return null;}
        buttons=(ushort)(buttons & ~blockedButtons);
        Movement = eightDirections ? new System.Windows.Vector(

            ((buttons & DpadRight) != 0 ? 1 : 0)-((buttons & DpadLeft) != 0 ? 1 : 0),

            ((buttons & DpadDown) != 0 ? 1 : 0)-((buttons & DpadUp) != 0 ? 1 : 0)) : default;



        if(deliberateNavigation != wasDeliberate)

        {

            wasDeliberate=deliberateNavigation;

            repeatAt=now+NavigationDelay(true,deliberateNavigation);

        }

        var pressed = (ushort)(buttons & ~previous);

        previous = buttons;

        if(ButtonAction(pressed) is {} buttonAction)return buttonAction;

        if ((buttons & Directions) == 0) { repeatAt = 0; directionRepeats=0; return null; }

        var firstPress = (pressed & Directions) != 0;
        if (!eightDirections && dpadHeld)
        {
            if (dpadConsumed) return null;
            dpadConsumed = true;
            firstPress = true;
        }
        else if (!firstPress && now < repeatAt) return null;

        directionRepeats=firstPress?0:directionRepeats+1;
        repeatAt = now + (keyboard ? (firstPress ? 240 : 75)
            : !deliberateNavigation && directionRepeats>=8 ? 65 : NavigationDelay(firstPress, deliberateNavigation));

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

    internal bool IsNavigationEcho(PadAction action, bool fromPad, bool keyboardRepeat = false)
    {
        if (action is not (PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)) return false;
        return !fromPad && keyboardRepeat && dpadHeld || directionEcho.Ignore(action, fromPad, Environment.TickCount64);
    }

    // Steam Input can send an arrow key and a controller direction for the same physical tap.
    private sealed class DirectionEcho
    {
        private readonly List<(PadAction Action, bool FromPad, long Time)> unmatched = [];

        internal bool Ignore(PadAction action, bool fromPad, long now)
        {
            unmatched.RemoveAll(input => now - input.Time >= 160);
            var other = unmatched.FindIndex(input => input.Action == action && input.FromPad != fromPad);
            if (other >= 0)
            {
                unmatched.RemoveAt(other);
                return true;
            }
            unmatched.Add((action, fromPad, now));
            return false;
        }

        internal void Clear() => unmatched.Clear();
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

        if ((pressed & LeftStick) != 0) return PadAction.ManageGame;



        return null;
    }

}



