using System.Windows;
using System.Windows.Media;

namespace FakeSteam.Presentation;

internal sealed partial class AdventureWorld
{
    private enum Garden { Tree, Orchard, Hedge, Fence, Lamp, Flowers, Pot, Market }
    private readonly record struct Plant(Garden Kind, Rect Bounds);
    private readonly Dictionary<int,List<Plant>> gardens=[];
    private (int Region,int Count) gardenKey=(-1,-1);

    private List<Plant> GardenRow(int row)
    {
        if(gardenKey!=(townStyle,games.Count))
        {
            gardens.Clear();
            gardenKey=(townStyle,games.Count);
        }
        if(gardens.TryGetValue(row,out var saved))return saved;

        var plants=new List<Plant>();
        var paths=Enumerable.Range(Math.Max(0,row-1),row>0?2:1)
            .Where(r=>r<TownRows).SelectMany(TownRoadBounds).ToArray();
        void Add(Garden kind,double x,double y,double scale=1)
        {
            double width=kind switch
            {
                Garden.Tree or Garden.Orchard=>3.2,
                Garden.Hedge or Garden.Fence=>3,
                Garden.Market=>2.85,
                Garden.Lamp=>1.35,
                _=>1.9
            }*scale;
            double height=kind switch
            {
                Garden.Fence=>.95, Garden.Hedge=>1.35, Garden.Flowers=>.85,
                Garden.Lamp=>2.95, Garden.Market=>3, Garden.Pot=>1.45, _=>width*1.2
            };
            double foot=row*BlockDepth+y;
            var bounds=new Rect(x-width/2,foot-height,width,height);
            if(townStyle==1 && bounds.Right>CanalX-1.7 && bounds.Left<CanalX+1.7)return;
            var clearance=bounds;
            clearance.Inflate(.12,.12);
            if(paths.Any(clearance.IntersectsWith))return;
            if(row==0 && bounds.IntersectsWith(new Rect(9,6.6,2,3.2)))return;
            plants.Add(new(kind,new Rect(bounds.X*Tile,bounds.Y*Tile,width*Tile,height*Tile)));
        }
        void Grove(double x,double y,int n)
        {
            int variation=RoadNoise(n,row+townStyle*83);
            Add(variation==2?Garden.Orchard:Garden.Tree,x,y,1+variation*.055);
        }

        if(row==0)
        {
            // Deep treeline behind the first roofs, including the edges of wide displays.
            for(int i=-12;i<TownWidth/2.5+14;i++)
            {
                Grove(i*2.5,-1.6+RoadNoise(i,21)*.25,i);
                Grove(i*2.5+1,1.3+RoadNoise(i,22)*.32,i+17);
            }
        }
        if(row==TownRows)
        {
            for(int band=0;band<5;band++)
            for(int i=-12;i<TownWidth/2.5+14;i++)
                Grove(i*2.5+band%2,6+band*2.3+RoadNoise(i,band)*.55,i+band);
        }
        else
        {
            // Frame the entrances, filling vacant lots with orchards and produce stalls.
            for(int col=0;col<LotsPerRow;col++)
            {
                int id=row*LotsPerRow+col;
                var door=TownDoor(id);
                double x=door.X,y=door.Y-row*BlockDepth;
                if(id>=games.Count)
                {
                    Grove(x-1.4,y-2.5,col);
                    Grove(x+1.3,y-2,col+10);
                    Add(col%2==1?Garden.Market:Garden.Orchard,x,y,col%2==1?1.15:.88);
                }
                else
                {
                    Add(Garden.Pot,x+(id%2==0?2.4:-2.4),y+.42);
                    Add(Garden.Flowers,x+(id%2==0?-2.15:2.15),y+.67);
                }
                if(Growth==3)
                {
                    if(col%2==0)Add(Garden.Lamp,x+3.35,9.7);
                    if(col%2==1 && id%3==0)Add(Garden.Flowers,x-3.1,9.45);
                    if(row%3==0)Add(Garden.Flowers,x,14.7);
                    continue;
                }
                if(col==0||col==LotsPerRow-1)Add(Garden.Lamp,x+(col==0?3.5:-3.5),9.6);
                Add(Garden.Hedge,x-1.65,15.5);
                Add(Garden.Fence,x+1.35,15.5);
            }
            for(int i=-7;i<=TownWidth/4+7;i++)
            {
                if(i>0 && i*4<TownWidth-2)continue;
                Grove(i*4+.3,5.5+RoadNoise(i,row)*.33,i);
                Add(Garden.Hedge,i*4+.3,9.3);
            }
            if(Growth==3)
            {
                if(row%3==0)
                {
                    Add(Garden.Lamp,12.6,9.6);
                    Add(Garden.Flowers,6.4,9.8);
                }
                plants.Sort((a,b)=>a.Bounds.Bottom.CompareTo(b.Bounds.Bottom));
                return gardens[row]=plants;
            }
            if(row>0)Grove(2,1.8,0);
            Grove(8.7,4.3,1);
            Grove(30.5,4,2);
            if(Growth==0)
            {
                for(int group=0;group<3;group++)
                {
                    Grove(31+group*3,4.4+group*.4,group+2);
                    Grove(31.5+group*3,8.2+group*.2,group+4);
                    Add(Garden.Hedge,31+group*3,10);
                }
                Add(Garden.Market,20,8.2);
            }
            if(Growth==1 && townStyle==3)
            {
                Grove(22,4.5,3); Grove(25,5.5,5); Grove(27,4,6);
                Add(Garden.Fence,23.2,7.8);Add(Garden.Hedge,26.2,7.8);
            }
            if(Growth==1 && townStyle==4)
            {
                Grove(15,5,3);Grove(26,4.5,5);
                Add(Garden.Market,14,9);Add(Garden.Market,26.8,9);
            }
            if(Growth==2 || Growth==1 && townStyle is 0 or 2)
            {
                Grove(20.1,4,3);Add(Garden.Market,20,7.7);
            }
            if(townStyle==1)
            {
                Add(Garden.Lamp,17.8,9.6);Add(Garden.Lamp,22.2,9.6);
                Add(Garden.Flowers,17,15.7);Add(Garden.Flowers,23,15.7);
            }
            if(Growth<2)
            {
                Add(Garden.Flowers,8.6,9.5);
                Add(Garden.Flowers,11.5,9.6);
            }
            for(int i=0;i<14;i++)
            {
                double x=1+i*3;
                Add(i%3==0?Garden.Hedge:Garden.Flowers,x,16.7+RoadNoise(i,row)*.2);
                if(i%3!=0 && row+1<TownRows)Grove(x,18.6+RoadNoise(i,row)*.16,i+9);
            }
        }
        plants.Sort((a,b)=>a.Bounds.Bottom.CompareTo(b.Bounds.Bottom));
        return gardens[row]=plants;
    }

    private bool GardenBlocks(Point point)
    {
        int current=(int)(point.Y/BlockDepth);
        for(int row=Math.Max(0,current-1);row<=Math.Min(TownRows,current);row++)
        foreach(var plant in GardenRow(row))
        {
            // Only the trunk or stall base occupies the ground under an overhang.
            var r=plant.Bounds;
            double width=plant.Kind switch
            {
                Garden.Tree or Garden.Orchard=>r.Width*.23,
                Garden.Market=>r.Width*.8,
                _=>0
            };
            if(width==0 || Math.Abs(point.X*Tile-(r.X+r.Width/2))>width/2)continue;
            if(point.Y*Tile>=r.Bottom-14 && point.Y*Tile<=r.Bottom)return true;
        }
        return false;
    }

    private void DrawGardens(DrawingContext dc)
    {
        int start=Math.Max(0,(int)(townViewport.Top/Tile/BlockDepth)-1);
        int end=Math.Min(TownRows,(int)(townViewport.Bottom/Tile/BlockDepth)+1);
        for(int row=start;row<=end;row++)
        foreach(var plant in GardenRow(row))
        {
            var r=plant.Bounds;
            if(!townViewport.IntersectsWith(r))continue;
            var foot=new Point(r.X+r.Width/2,r.Bottom);
            if(plant.Kind is Garden.Tree or Garden.Orchard)
            {
                townTreeBounds.Add(r);
                ContactShadow(dc,new Rect(foot.X-r.Width*.36,foot.Y-13,r.Width*.72,17));
            }
            else if(plant.Kind==Garden.Flowers)townFlowerBounds.Add(r);
            else if(plant.Kind==Garden.Lamp && HDActive)
                dc.DrawEllipse(Glow(Color.FromArgb(116,255,194,84)),null,foot,36,20);
            var sprite=AdventureSprites.Prop(townStyle,(int)plant.Kind);
            StandingOrFlat(dc,sprite,r,foot);
        }
    }
}
