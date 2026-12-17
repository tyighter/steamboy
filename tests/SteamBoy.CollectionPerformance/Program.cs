using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Presentation;
using FakeSteam.Steam;
class Check{
const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
[STAThread]static void Main(){var root=Path.GetFullPath(".build/collection-perf-runtime");Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"theme.json"),"\"standard\"");foreach(var file in new[]{"launchbox-catalog.zip","launchbox-metadata.json","launchbox-media.json","launchbox-matches.json"})File.Copy("library-data/runtime/"+file,Path.Combine(root,file),true);var app=new Application();var settings=Settings.Load(Path.Combine(root,"launcher.json")) with{Input="keyboard",AnimateWallpaper=false,ThemePath=Path.GetFullPath("assets/SteamTheme")};var window=new LauncherWindow(settings,new LauncherLog(Path.Combine(root,"check.log")));typeof(LauncherWindow).GetEvent("StartupReady",Flags)!.GetAddMethod(true)!.Invoke(window,[new EventHandler(async(_,_)=>{try{
 await Task.Delay(500);Set(window,"startupComplete",true);Call(window,"ApplyTheme",0);Call(window,"ResetToHome");await Task.Delay(500);
 var library=(SteamLibrary)Get(window,"library");var index=library.Collections.ToList().FindIndex(c=>string.Concat(c.Name.Where(char.IsLetterOrDigit)).Equals("ReadyToPlay",StringComparison.OrdinalIgnoreCase));if(index<0)throw new Exception("Ready to Play collection is missing");var collection=library.Collections[index];Console.WriteLine($"TEST COLLECTION {collection.Name}: {collection.Games.Count} games");
 foreach(var trial in new[]{"cold","warm","remembered"}){
  if(Get(window,"shelf").ToString()=="Members")await Back(window);else Call(window,"EnterStandardCollections",true);Set(window,"collectionIndex",index);Call(window,"Render",false);Call(window,"CancelCollectionPreparation");await Task.Delay(500);
  Call(window,"CancelCollectionPreparation");if(trial=="remembered")((Dictionary<string,int>)Get(window,"standardMembers"))[collection.Id]=Math.Min(80,collection.Games.Count-1);
  var gaps=new List<double>();var animationGaps=new List<double>();double ready=0, firstCover=0;var timer=Stopwatch.StartNew();double last=0;EventHandler frame=(_,_)=>{var now=timer.Elapsed.TotalMilliseconds;if(firstCover==0 && ((System.Collections.IDictionary)Get(Get(window,"MembersRow"),"tiles")).Contains((int)Get(window,"memberIndex")))firstCover=now;if(last>0){gaps.Add(now-last);if(ready>0)animationGaps.Add(now-last);}last=now;};CompositionTarget.Rendering+=frame;
  var cases=typeof(ThemeAssets).Assembly.GetType("FakeSteam.Presentation.GameCase")!;var builds=cases.GetField("UiBuildCount",BindingFlags.Static|BindingFlags.NonPublic);var startBuilds=(int?)builds?.GetValue(null)??0;Call(window,"OpenCollection",index);Console.WriteLine($"RESPONSE {trial}: {timer.Elapsed.TotalMilliseconds:F1} ms");if(Get(window,"shelf").ToString()!="Members")throw new Exception("Collection transition did not start immediately");while(timer.ElapsedMilliseconds<20000){if(Get(window,"shelf").ToString()=="Members"){ready=timer.Elapsed.TotalMilliseconds;break;}await Task.Delay(10);}
  while((bool)Get(window,"collectionOpening")&&timer.ElapsedMilliseconds<20000)await Task.Delay(10);Console.WriteLine($"STAGED {trial}: {timer.Elapsed.TotalMilliseconds:F0} ms");await Task.Delay(500);CompositionTarget.Rendering-=frame;if(firstCover==0||(bool)Get(window,"collectionOpening"))throw new Exception("Collection did not finish with the selected cover");Console.WriteLine($"FIRST {trial}: {firstCover:F0} ms");if(ready==0)throw new Exception("Collection did not open");if(((System.Collections.IDictionary)Get(Get(window,"MembersRow"),"tiles")).Count>=32)throw new Exception("Collection constructed too many simultaneous game visuals");if(((int?)builds?.GetValue(null)??0)!=startBuilds)throw new Exception("A game model was built on the UI thread during opening");var sorted=gaps.Order().ToArray();Console.WriteLine($"ANIMATION {trial}: max {animationGaps.DefaultIfEmpty().Max():F1} ms; >33ms {animationGaps.Count(g=>g>33.34)}/{animationGaps.Count}");Console.WriteLine($"UI MODEL BUILDS {trial}: {((int?)builds?.GetValue(null)??0)-startBuilds}");Console.WriteLine($"MEASURE {trial}: ready {ready:F0} ms; max frame {(sorted.LastOrDefault()):F1} ms; p95 {(sorted.Length==0?0:sorted[(int)((sorted.Length-1)*.95)]):F1} ms; >33ms {gaps.Count(g=>g>33.34)}/{gaps.Count}; tiles {((System.Collections.IDictionary)Get(Get(window,"MembersRow"),"tiles")).Count}");
 }
 if((int)Get(window,"memberIndex")!=Math.Min(80,collection.Games.Count-1))throw new Exception("Remembered selection was not restored.");
 await Scroll(window);
 await Back(window);((Dictionary<string,int>)Get(window,"standardMembers"))[collection.Id]=Math.Min(40,collection.Games.Count-1);Call(window,"Render",false);Call(window,"OpenCollection",index);await Task.Delay(20);await Back(window, viaInput:true);await Task.Delay(700);
 if(Get(window,"shelf").ToString()!="Collections"||Get(window,"openCollection") is not null)throw new Exception("Cancelled collection reopened unexpectedly");Console.WriteLine("PASS Back cancels staged opening without a delayed reopen");
 await CheckNavigationDuringLoad(window, index);
 Console.WriteLine(Get(window,"performance").GetType().GetMethod("Report",Flags)!.Invoke(Get(window,"performance"),null));
}catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}finally{Set(window,"ExitResident",true);window.Close();}})]);app.Run(window);}
static async Task CheckNavigationDuringLoad(LauncherWindow window, int index)
{
    var builds = typeof(ThemeAssets).Assembly.GetType("FakeSteam.Presentation.GameCase")!
        .GetField("UiBuildCount", BindingFlags.Static | BindingFlags.NonPublic)!;
    var initial = (int)builds.GetValue(null)!;
    Call(window, "OpenCollection", index);
    var expected = (int)Get(window, "memberIndex");
    for (int step = 0; step < 8; step++)
    {
        Call(window, "StepHorizontal", 1);
        expected++;
        await Task.Delay(25);
    }
    var timer = Stopwatch.StartNew();
    while ((bool)Get(window, "collectionOpening") && timer.ElapsedMilliseconds < 10000) await Task.Delay(10);
    var tiles = (System.Collections.IDictionary)Get(Get(window, "MembersRow"), "tiles");
    if ((bool)Get(window, "collectionOpening") || (int)Get(window, "memberIndex") != expected || !tiles.Contains(expected))
        throw new Exception("A selection made during opening was lost.");
    Call(window, "RefreshBackgroundCoverArtwork");
    for (var sample = 0; sample < 50; sample++)
    {
        if (!tiles.Contains(expected)) throw new Exception("Artwork refresh blanked the selected cover.");
        await Task.Delay(20);
    }
    if ((int)builds.GetValue(null)! != initial) throw new Exception("Navigation or refresh built a model on the UI thread.");
    Console.WriteLine("PASS Input during opening and background refresh preserve the selected cover");
}
static async Task Back(LauncherWindow window, bool viaInput = false)
{
    if (viaInput)
    {
        var action = typeof(LauncherWindow).GetMethod("Execute", Flags)!.GetParameters()[0].ParameterType;
        Call(window, "Execute", Enum.Parse(action, "Exit"));
    }
    else Call(window, "ReturnToCollections");
    var timer = Stopwatch.StartNew();
    while ((bool)Get(window, "collectionClosing") && timer.ElapsedMilliseconds < 5000) await Task.Delay(10);
    if (Get(window, "shelf").ToString() != "Collections") throw new Exception("Back did not finish.");
}
static async Task Scroll(LauncherWindow window)
{
    Console.WriteLine($"WPF tier {RenderCapability.Tier >> 16}, {window.ActualWidth} x {window.ActualHeight}");
    var row = Get(window, "MembersRow");
    var tiles = (System.Collections.IDictionary)Get(row, "tiles");
    var gaps = new List<double>();
    var input = new List<double>();
    var started = Stopwatch.StartNew();
    var last = 0d;
    var startIndex = (int)Get(window, "memberIndex");
    var builds = typeof(ThemeAssets).Assembly.GetType("FakeSteam.Presentation.GameCase")!
        .GetField("UiBuildCount", BindingFlags.Static | BindingFlags.NonPublic)!;
    var initial = (int)builds.GetValue(null)!;
    void Frame(object? sender, EventArgs args)
    {
        var now = started.Elapsed.TotalMilliseconds;
        if (last > 0) gaps.Add(now - last);
        last = now;
    }
    CompositionTarget.Rendering += Frame;
    try
    {
        for (var step = 0; step < 32; step++)
        {
            var before = Stopwatch.GetTimestamp();
            Call(window, "StepHorizontal", step < 16 ? 1 : -1);
            input.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
            await Task.Delay(100);
        }
        await Task.Delay(600);
    }
    finally { CompositionTarget.Rendering -= Frame; }
    if ((int)Get(window, "memberIndex") != startIndex || !tiles.Contains(startIndex) || tiles.Count >= 32)
        throw new Exception("Rapid reversal lost the selected cover or left too many visuals.");
    Console.WriteLine($"UI MODEL BUILDS scroll: {(int)builds.GetValue(null)! - initial}");
    double P95(List<double> samples) => samples.Order().ElementAt((int)((samples.Count - 1)*.95));
    Console.WriteLine($"SCROLL 32 steps: input p95 {P95(input):F1} ms, max {input.Max():F1} ms; frame p95 {P95(gaps):F1} ms, max {gaps.Max():F1} ms; >33ms {gaps.Count(g => g > 33.34)}/{gaps.Count}");
    if ((int)builds.GetValue(null)! != initial) throw new Exception("Scrolling built a model on the UI thread.");
}

static object Get(object o,string name)=>o.GetType().GetField(name,Flags)!.GetValue(o)!;
static void Set(object o,string name,object value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
static void Call(object o,string name,params object[] values)=>o.GetType().GetMethod(name,Flags|BindingFlags.DeclaredOnly)!.Invoke(o,values);
}

