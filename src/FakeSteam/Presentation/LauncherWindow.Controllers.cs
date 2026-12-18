using System.Windows;
using System.Windows.Threading;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private void UpdateRecoveryClicked(object sender,RoutedEventArgs e)=>OpenSteamBoyUpdates();
    private void OpenUpdateRecovery(Window owner){var executable=Environment.ProcessPath!;var prior=UpdateRecovery.VersionOf(UpdateRecovery.Previous(executable));if(prior is null){ChooseToolAction(owner,"Update recovery",["No previous version is available yet. Backups are retained after an update."]);return;}if(ChooseToolAction(owner,"Current "+typeof(LauncherWindow).Assembly.GetName().Version+" / Previous "+prior,["Keep current version","Restore previous version and restart (keep settings)"])==1){try{UpdateRecovery.StartRollback(executable,Path.Combine(settings.BaseDirectory,"launcher.json"));QuitCompletely();}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){log.Write(ex.ToString());Status.Text="Could not start update recovery: "+ex.Message;}}}
    private static string ControllerButtonNames(ushort bits)=>string.Join(" / ",new[]{(0x1000,"A"),(0x2000,"B"),(0x4000,"X"),(0x8000,"Y"),(0x100,"LB"),(0x200,"RB"),(0x20,"View"),(0x10,"Menu"),(0x40,"L3"),(1,"Up"),(2,"Down"),(4,"Left"),(8,"Right")}.Where(b=>(bits&b.Item1)!=0).Select(b=>b.Item2));
    private void ControllerSetupClicked(object sender,RoutedEventArgs e)=>OpenControllerSetup();
    private void OpenControllerSetup()
    {
        CancelHover();StopGalleryMovie();var sheet=new ControllerSheet(this,"Controllers / choose a device",ThemeIndex);var devices=new List<ControllerSnapshot>();long paintAt=0;
        sheet.InputFrame+=()=>{if(Environment.TickCount64<paintAt)return;paintAt=Environment.TickCount64+200;devices=sheet.ControllerStates.ToList();sheet.SetRows(devices.Count==0?["Connect a controller to begin"]:devices.Select(d=>d.Name+" / "+(d.Id.StartsWith("dinput:")?"DirectInput":"XInput")));sheet.Status.Text="A Configure · B Back. Wired and Bluetooth devices appear automatically.";};
        sheet.Chosen+=index=>{if(devices.ElementAtOrDefault(index) is {} device)ConfigureController(sheet,device);};
        sheet.ShowDialog();pad.Reset();if(detailsOpen)ResumeDetailTrailer();else UpdateSelectionPreview();
    }
    private void ConfigureController(Window owner,ControllerSnapshot device)
    {
        var sheet=new ControllerSheet(owner,device.Name,ThemeIndex);var profile=ControllerProfiles.Get(device.Id);
        void Paint()=>sheet.SetRows(["Live input tester","Map buttons",$"Stick dead zone: {profile.DeadZone}% (Left / Right)","Reset this controller to defaults"]);
        void Adjust(PadAction action){if(sheet.Rows.SelectedIndex==2&&action is PadAction.Previous or PadAction.Next){profile=profile with{DeadZone=Math.Clamp(profile.DeadZone+(action==PadAction.Next?2:-2),10,75)};ControllerProfiles.Save(device.Id,profile);Paint();}}
        sheet.Command+=Adjust;sheet.Chosen+=index=>{if(index==0){var tester=new ControllerSheet(sheet,"Live input / "+device.Name,ThemeIndex);tester.SetRows(["Move the stick and press buttons","B or Escape returns to setup"]);tester.InputFrame+=()=>{var state=tester.ControllerStates.FirstOrDefault(s=>s.Id==device.Id);tester.Status.Text=state is null?"Controller disconnected; waiting for reconnection…":$"Stick X: {state.X/32767d:P0}   Y: {state.Y/32767d:P0}\nRaw buttons: {string.Join(", ",Enumerable.Range(0,64).Where(i=>(state.RawButtons&(1UL<<i))!=0).Select(i=>(i+1).ToString()))}\nMapped buttons: {ControllerButtonNames(ControllerProfiles.Map(state))}   Dead zone: {profile.DeadZone}%";};tester.ShowDialog();}
            else if(index==1){MapControllerButtons(sheet,device);profile=ControllerProfiles.Get(device.Id);Paint();}
            else if(index==2){Adjust(PadAction.Next);}
            else if(index==3&&ChooseToolAction(sheet,"Reset "+device.Name+"?",["Cancel","Reset button mapping and dead zone"])==1){profile=new();ControllerProfiles.Save(device.Id,profile);Paint();}};
        Paint();sheet.Status.Text="Profiles apply to SteamBoy only. Games and Steam keep their own controls.";sheet.ShowDialog();pad.Reset();
    }
    private void MapControllerButtons(Window owner,ControllerSnapshot device)
    {
        var labels=new[]{"A / Select","B / Back","X / Play","Y / Edit avatar","LB / Left shoulder","RB / Right shoulder","Back or View / Settings","Menu / Search"};int[] values=[0x1000,0x2000,0x4000,0x8000,0x100,0x200,0x20,0x10];
        var bindings=new Dictionary<int,int>();var index=0;var released=false;long cancelAt=0;var expires=Environment.TickCount64+30000;
        var sheet=new ControllerSheet(owner,"Map buttons / "+device.Name,ThemeIndex){CaptureInput=true};sheet.SetRows(labels);sheet.Status.Text="Release all buttons, then press the button for A / Select. Hold both shoulders to cancel, or press Escape.";
        sheet.InputFrame+=()=>{if(Environment.TickCount64>expires){sheet.Close();return;}var state=sheet.ControllerStates.FirstOrDefault(s=>s.Id==device.Id);if(state is null){sheet.Status.Text="Controller disconnected. Reconnect it, or press Escape to cancel.";return;}
            if((state.Buttons&0x300)==0x300){if(cancelAt==0)cancelAt=Environment.TickCount64;if(Environment.TickCount64-cancelAt>=1500)sheet.Close();else sheet.Status.Text="Keep holding both shoulders to cancel without saving.";return;}cancelAt=0;
            if(state.RawButtons==0){released=true;return;}if(!released)return;released=false;
            var bit=Enumerable.Range(0,64).First(i=>(state.RawButtons&(1UL<<i))!=0);if(bindings.ContainsValue(bit)){sheet.Status.Text="That button is already assigned. Release it and choose another for "+labels[index]+".";return;}
            bindings[values[index]]=bit;index++;expires=Environment.TickCount64+30000;
            if(index==labels.Length){var profile=ControllerProfiles.Get(device.Id);ControllerProfiles.Save(device.Id,profile with{Bindings=bindings});sheet.Close();return;}
            sheet.Rows.SelectedIndex=index;sheet.Rows.ScrollIntoView(sheet.Rows.SelectedItem);sheet.Status.Text="Release, then press the button for "+labels[index]+". Hold both shoulders to cancel, or press Escape.";
        };sheet.ShowDialog();pad.Reset();
    }
}
