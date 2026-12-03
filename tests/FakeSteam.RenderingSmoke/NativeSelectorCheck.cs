using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam;
static class NativeSelectorCheck {
 public static void Run(){
  const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
  var type=typeof(Settings).Assembly.GetType("FakeSteam.Presentation.CartridgeVisual")!;
  var lazy=type.GetField("Layouts",flags)!.GetValue(null)!;var layouts=(IDictionary)lazy.GetType().GetProperty("Value")!.GetValue(lazy)!;
  var layout=layouts["switch 2"]!;var file=(string)layout.GetType().GetProperty("File")!.GetValue(layout)!;
  var uri=(Uri)type.GetMethod("Resource",flags)!.Invoke(null,new object[]{file})!;
  var shell=BitmapFrame.Create(uri);var width=244*(double)layout.GetType().GetProperty("Scale")!.GetValue(layout)!;var height=width*shell.PixelHeight/shell.PixelWidth;
  var arguments=new object[]{shell,width,height,new Rect()};var geometry=(Geometry)type.GetMethod("VectorOutline",flags)!.Invoke(null,arguments)!;
  var outline=new System.Windows.Shapes.Path{Data=geometry,Stroke=Brushes.White,StrokeThickness=3,Opacity=1};Canvas.SetLeft(outline,-8);Canvas.SetTop(outline,-8);
  var mask=type.GetMethod("CartridgeProtection",flags)!.Invoke(null,new object?[]{shell,null,layout,width,height,outline})!;
  var brush=(VisualBrush)mask.GetType().GetField("Item1")!.GetValue(mask)!;var pen=(Pen)mask.GetType().GetField("Item3")!.GetValue(mask)!;var color=(SolidColorBrush)mask.GetType().GetField("Item4")!.GetValue(mask)!;
  color.Opacity=1;
  IEnumerable<GeometryDrawing> Shapes(Drawing drawing){if(drawing is GeometryDrawing shape)yield return shape;if(drawing is DrawingGroup group)foreach(var child in group.Children)foreach(var item in Shapes(child))yield return item;}
  if(!Shapes(((DrawingVisual)brush.Visual).Drawing).Any(shape=>shape.Pen is not null&&shape.Pen.Thickness==outline.StrokeThickness&&shape.Pen.Brush.Opacity==1))throw new Exception("Actual cartridge mask omits its selector stroke");
  Console.WriteLine("PASS actual Switch 2 cartridge protection includes the visible selector stroke");
 }
}
