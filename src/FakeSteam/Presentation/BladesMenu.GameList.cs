using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace FakeSteam.Presentation;
public sealed partial class BladesMenu
{
    private const double ListRowHeight = 96;
    private const double ListRowPitch = 98;
    private const double ListFrameInset = 4;
    private static Brush SelectorJoinFade(double width, double fadeWidth)
    {
        var start = Math.Max(0, 1 - fadeWidth / width);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(Colors.White, 0),
                new GradientStop(Colors.White, start),
                new GradientStop(Color.FromArgb(128, 255, 255, 255), (start + 1) / 2),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
            }
        };
    }
    private void GameList(Canvas content,int focus,IReadOnlyList<BladeTile> items,bool animate){
        var width=(BodyWidth-246)*.49;
        const double listInsetTop = ListFrameInset + BladePosterGrid.ListVerticalInset;
        var listHeight=Math.Max(1,Math.Floor((stage.Height-350)/ListRowPitch))*ListRowPitch+2*listInsetTop;
        var well=ListWell(width,listHeight);Place(well,100,140);content.Children.Add(well);
        collectionGrid.ListMode=true;collectionGrid.Width=width-ListFrameInset;collectionGrid.Height=listHeight-2*ListFrameInset;
        collectionGrid.ListOffsetChanged = null;
        if (focus >= 0 && focus < items.Count)
        {
            // Cut the selected row out of the recessed well, including its right rim.
            var opening = new RectangleGeometry(Rect.Empty, 12, 12);
            var visibleOpening = new CombinedGeometry(GeometryCombineMode.Intersect, opening,
                new RectangleGeometry(new Rect(0, listInsetTop, width, listHeight - listInsetTop * 2)));
            well.Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, width, listHeight)), visibleOpening);
            collectionGrid.ListOffsetChanged = offset => opening.Rect =
                new Rect(4, listInsetTop + focus * ListRowPitch - offset, width + 16, ListRowHeight);
        }
        var key="list/"+WhiteText+"/"+CoverKey+"/"+width.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+"/"+string.Join('|',items.Select(i=>i.Title+i.Artwork+i.Game?.Key+i.Subtitle));
        collectionGrid.Configure(key,items,focus,ListRowPitch,ListRowHeight-14,false,(tile,on)=>GameListRow(tile,width-8,on),animate);
        Place(collectionGrid,100+ListFrameInset,140+ListFrameInset);content.Children.Add(collectionGrid);
        if(items.Count==0){content.Children.Add(At(Text("Nothing here yet",28,Brushes.Black),100,180));return;}
        var game=items[Math.Clamp(focus,0,items.Count-1)];var x=128+width;var previewWidth=BodyWidth-118-x;
        var preview=Picture(game.Preview,previewWidth,previewWidth*9/16);Place(preview,x,140);content.Children.Add(preview);
        if(string.IsNullOrEmpty(game.Preview)){var empty=Text(game.Preview==""?"Loading screenshot…":"Screenshot unavailable",23,Brushes.Black);empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;preview.Child=empty;}
        var caption=Text(game.Description??game.Title,26,Brushes.Black);caption.Width=previewWidth;caption.TextWrapping=TextWrapping.Wrap;
        caption.MaxHeight=Math.Max(100,stage.Height-330-preview.Height);caption.TextTrimming=TextTrimming.CharacterEllipsis;Place(caption,x,156+preview.Height);content.Children.Add(caption);
        content.Children.Add(At(Text($"{focus+1} / {items.Count}",19,Brushes.Black),100,stage.Height-135));
    }
    private static Border ListWell(double width,double height){
        var well=new Border{Tag="GamesListWell",Width=width,Height=height,CornerRadius=new CornerRadius(3),Background=new SolidColorBrush(Color.FromArgb(89,12,33,8)),BorderBrush=new SolidColorBrush(Color.FromArgb(143,18,43,9)),BorderThickness=new Thickness(1),IsHitTestVisible=false};
        var edges=new Grid();well.Child=edges;
        edges.Children.Add(new Border{Width=19,HorizontalAlignment=HorizontalAlignment.Left,Background=new LinearGradientBrush(Color.FromArgb(142,9,25,6),Color.FromArgb(0,9,25,6),0)});
        edges.Children.Add(new Border{Width=14,HorizontalAlignment=HorizontalAlignment.Right,Background=new LinearGradientBrush(Color.FromArgb(0,9,25,6),Color.FromArgb(108,9,25,6),0)});
        edges.Children.Add(new Border{Height=22,VerticalAlignment=VerticalAlignment.Top,Background=new LinearGradientBrush(Color.FromArgb(143,8,25,5),Color.FromArgb(0,8,25,5),90)});
        edges.Children.Add(new Border{Height=13,VerticalAlignment=VerticalAlignment.Bottom,Background=new LinearGradientBrush(Color.FromArgb(0,8,25,5),Color.FromArgb(118,8,25,5),90)});return well;
    }
    private Border GameListRow(BladeTile tile,double width,bool selected){
        var visibleWidth=width+(selected?4:0);
        var row=new Border{Width=visibleWidth,Height=ListRowHeight,CornerRadius=selected?new CornerRadius(12,0,0,12):new CornerRadius(1),BorderBrush=selected?new SolidColorBrush(Color.FromArgb(105,28,67,12)):Brushes.Transparent,BorderThickness=selected?new Thickness(1,0,0,0):new Thickness(1),
            Background=selected?Brushes.Transparent:new SolidColorBrush(Color.FromArgb(21,236,255,217))};
        var canvas=new Canvas();row.Child=canvas;
        if(selected){
            var finish = SelectorJoinFade(visibleWidth, visibleWidth * .64);
            var insetShadow=new System.Windows.Shapes.Path{Data=Geometry.Parse($"M 12,1 H {visibleWidth-1} V 19 H 2 V 12 Q 2,1 12,1 Z"),Fill=new LinearGradientBrush(Color.FromArgb(112,22,45,12),Color.FromArgb(0,22,45,12),90),OpacityMask=finish,IsHitTestVisible=false};canvas.Children.Add(insetShadow);
            var shoulder=new System.Windows.Shapes.Path{Tag="SelectorShoulder",Data=Geometry.Parse("M 12,2 Q 2,2 2,13 V 82 Q 2,94 12,94 H 30 V 2 Z"),Fill=new LinearGradientBrush(Color.FromArgb(97,22,45,12),Color.FromArgb(0,22,45,12),0),IsHitTestVisible=false};canvas.Children.Add(shoulder);
        }
        if(!selected)
        {
            var divider=new System.Windows.Shapes.Rectangle{Width=visibleWidth-4,Height=1,Fill=new SolidColorBrush(Color.FromArgb(105,17,43,11))};
            Place(divider,1,93);canvas.Children.Add(divider);
        }
        var picture=Picture(TileArtwork(tile),80,80,Stretch.UniformToFill);picture.BorderBrush=new SolidColorBrush(Color.FromArgb(150,23,47,13));picture.BorderThickness=new Thickness(1);if(selected){picture.Background=new SolidColorBrush(Color.FromArgb(15,230,255,207));picture.BorderBrush=new SolidColorBrush(Color.FromArgb(85,52,79,29));}Place(picture,7,8);canvas.Children.Add(picture);
        var title=Text(tile.Title,23,Brushes.Black);title.Width=Math.Max(50,width-108);title.TextTrimming=TextTrimming.CharacterEllipsis;Place(title,100,16);canvas.Children.Add(title);
        var studio=Text(tile.Subtitle??"",18,Brushes.Black);studio.Width=title.Width;studio.TextTrimming=TextTrimming.CharacterEllipsis;studio.Opacity=.88;Place(studio,100,48);canvas.Children.Add(studio);
        row.Cursor=Cursors.Hand;return row;
    }
}
