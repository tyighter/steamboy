using System.Collections;
using Expression=System.Linq.Expressions.Expression;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam.Presentation;

internal static class CarouselSmoke
{
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    public static void Run(){var thread=new Thread(Check);thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;}
    static Exception? failure;
    static void Check(){try{
        var assembly=typeof(ThemeAssets).Assembly;var rowType=assembly.GetType("FakeSteam.Presentation.CarouselRow")!;
        var create=assembly.GetType("FakeSteam.Presentation.GameCase")!.GetMethod("Create",Flags)!;
        object Case(int i){var args=create.GetParameters().Select(p=>p.HasDefaultValue?p.DefaultValue:null).ToArray();args[0]="Fixture "+i;args[3]=.16;return create.Invoke(null,args)!;}
        var item=assembly.GetType("FakeSteam.Presentation.CarouselVisual")!;var input=Expression.Parameter(typeof(int));
        var factory=Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(int),item),Expression.Convert(Expression.Invoke(Expression.Constant((Func<int,object>)Case),input),item),input).Compile();
        var row=(FrameworkElement)Activator.CreateInstance(rowType,true)!;row.Width=1800;row.Height=300;
        object? Call(string method,params object?[] args)=>rowType.GetMethod(method,Flags)!.Invoke(row,args);
        void Items(int count,bool square){Call("SetItems",count,square,factory,new Func<int,string>(i=>"Item "+i),new Action<int>(_=>{}),false,null,0d);}
        var host=new Canvas();host.Children.Add(row);var window=new Window{Width=1900,Height=1000,Content=host,ShowActivated=false};window.Show();window.UpdateLayout();
        object Tile(int i)=>((IDictionary)rowType.GetField("tiles",Flags)!.GetValue(row)!)[i]!;
        double X(int i)=>((TranslateTransform)Tile(i).GetType().GetProperty("Offset")!.GetValue(Tile(i))!).X;
        void Select(int i){Call("Select",i,true,false);window.UpdateLayout();}
        Items(30,false);Select(2);var anchor=X(2);Select(3);Require(Math.Abs(X(3)-anchor)<.01,"Selector holds at item three as carousel scrolls right");Select(12);Require(Math.Abs(X(12)-anchor)<.01,"Selector stays anchored through the middle of the row");Select(11);Require(Math.Abs(X(11)-anchor)<.01,"Reverse navigation uses the same selector anchor");Select(29);Require(X(29)>anchor,"Selector moves toward the last item once the end is visible");Select(0);Require(X(0)<anchor,"Selector can reach the first item");
        Call("Select",29,true,true);
        Require(double.IsFinite(X(29)),"An animated artwork rebuild can lay out a new row with no surviving tiles");
        Items(4,true);rowType.GetProperty("FillWidth")!.SetValue(row,true);Call("SetPresentation",140d,700d,false,0,false);window.UpdateLayout();
        Require(Math.Abs(X(3)-X(0)-(row.Width-140*.89-16))<.1,"Minimized collection spacing fills available width dynamically");
        row.Width=1500;window.UpdateLayout();Select(0);Require(Math.Abs(X(3)-X(0)-(row.Width-140*.89-16))<.1,"Collection spacing adapts after viewport resize");
        rowType.GetProperty("FillWidth")!.SetValue(row,false);Call("SetPresentation",570d,400d,false,0,true);window.UpdateLayout();
        double Top(){var tile=Tile(0);var root=(Grid)tile.GetType().GetProperty("Root")!.GetValue(tile)!;var child=(FrameworkElement)root.Children[0];var scale=(ScaleTransform)child.RenderTransform;return row.Margin.Top+((TranslateTransform)row.RenderTransform).Y+((TranslateTransform)root.RenderTransform).Y+570*.23*(1-scale.ScaleY);}
        var last=Top();Call("SetPresentation",140d,700d,true,0,false);
        for(var frame=0;frame<28;frame++){Pump();if(frame==6)Call("SetPresentation",140d,701d,false,0,false);var top=Top();RequireQuiet(top>=last-1,"Collection minimization reversed upward");last=top;}
        Console.WriteLine("PASS Upper collection minimization remains monotonic through a layout retarget");window.Close();
    }catch(Exception ex){failure=ex;}}
    static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
    static void Require(bool ok,string text){RequireQuiet(ok,text);Console.WriteLine("PASS "+text);}
    static void RequireQuiet(bool ok,string text){if(!ok)throw new Exception(text);}
}
