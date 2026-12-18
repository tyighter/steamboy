"""Pixel templates for the field and battle use different scales."""
from pixels import Artist as Base, mix, stamp
from PIL import Image, ImageDraw
import numpy as np
from functools import lru_cache
from poses import Battle
from style import Garment, Hair, Trousers

def grid(im,x,y,rows):
    for j,row in enumerate(rows.strip().split()):
        for i,p in enumerate(row):
            if p!='.' and 0<=x+i<im.width and 0<=y+j<im.height:
                im.putpixel((x+i,y+j),int(p,16))

def tint(c):
    return [(int(v)>>3)*255//31 for v in c]

class Artist(Battle,Base):
    def __init__(self,model):
        super().__init__(model)
        p=self.palette
        p[1]=[24,24,41]
        p[2]=mix(p[2],[58,30,26],.25)
        p[3]=mix(p[3],[179,100,69],.22)
        # Scale the actual lit cheek. A fixed peach tint can make a
        # shadow brighter than the base colour on darker complexions.
        skin=np.asarray(p[6])
        p[4]=np.rint(skin*[.66,.54,.55])
        p[5]=np.rint(skin*[.90,.80,.78])
        if self.trim:
            p[10],p[12]=p[12],p[10]
            p[11]=mix(p[10],[43,22,33],.50)
        else:
            p[11]=mix(p[10],[132,33,21],.55)
        # Compare the visor to the crown width so a short knitted peak
        # does not inherit the silhouette of a long baseball bill.
        self.brim=self.short_peak=False
        lenses=self.colours.get('lenses',[])
        dark=sum(w for c,w in lenses if max(c)<55)
        self.shades=self.specs and dark > .32*sum(w for _,w in lenses)
        if self.hat:
            hat=model.vertices('headwear')
            reach=hat[:,2].max()
            self.brim=reach > max(.194,.77*np.ptp(hat[:,0]))
            self.short_peak=not self.brim and reach>.194
            ids,rgb=model.projection(0)
            face=ids==3
            # Reject false stripes caused by woven dark fibres or texture padding.
            row=np.median(rgb[face],axis=0)
            self.striped=bool(self.striped and any(np.mean(rgb[i][face[i]],axis=0).mean()>row.mean()+24
                                   for i in range(8,64) if face[i].sum()>25))
            p[13]=mix(p[14],[75,17,33],.54)
            p[15]=p[15] if self.striped else mix(p[14],[255,206,119],.45)
        else:
            p[15]=[208,50,44]
        self.longhair='hair' in model.parts and model.vertices('hair')[:,1].min()<1.15
        self.garment=Garment(self)
        self.trousers=Trousers(self)
        self.hair=Hair(self)
        if self.hair.visible:
            p[13]=mix(p[2],p[3],.39)
            p[3]=mix(p[3],[255,199,174],.18)
            # Fade out the warm neutral ramp as the source dye gets stronger.
            # Most of the silhouette is shade 2, so keep it close to the dye.
            dye=np.array(self.colours['hair'][0][0],dtype=float)
            strength=np.clip((np.ptp(dye)-40)/60,0,1)
            p[2]=mix(p[2],dye*.86,strength)
            p[13]=mix(p[13],dye,strength)
            p[3]=mix(p[3],np.minimum(255,dye*1.19+10),strength)
            if self.hair.flared:
                p[2]=mix(p[2],dye*.53,.6)
        self.emblem=False
        if self.brim:
            ids,rgb=model.projection(0)
            self.emblem=bool(np.sum((ids[18:49,56:72]==3)&(rgb[18:49,56:72].min(2)>190))>40)
        self.palette=[tint(c) for c in p]

    @lru_cache(maxsize=8)
    def field_head(self,angle,flip=False):
        im=self.image(16,14)
        d=ImageDraw.Draw(im)
        back=angle>=135
        # Separate ear, eye and jaw clusters. No nose or mouth on a 16px sprite.
        if angle in (0,180):
            grid(im,1,5,"""
            ..1222222221..
            .122222222221.
            .225555555522.
            45266666666254
            45666666666654
            .456666666654.
            ..4455555544..
            ....444444....
            """)
        elif angle==45:
            grid(im,1,5,"""
            ..1222222221..
            .122222222221.
            .122225555551.
            .125526666665.
            .1254566666664
            ..12456666665.
            ...1245555554.
            .....4444444..
            """)
        elif angle==90:
            grid(im,1,5,"""
            ..122222221...
            .12222222221..
            .12222222555..
            .12222552666..
            .122225456665.
            ..12222466665.
            ...1224455554.
            .....444444...
            """)
        elif angle==135:
            grid(im,1,5,"""
            ..122222221...
            .12222222221..
            .122222222221.
            .1222222222554
            .1222222222454
            ..12222222254.
            ...12444444...
            .....44444....
            """)
        if back:
            d.polygon([(3,6),(12,6),(12,9),(10,11),(5,11),(3,9)],2)
            d.line((4,10,6,11,10,11,11,10),1)
            d.line((5,12,10,12),4)
        if self.beard and not back:
            start=[3,5,8][angle//45]
            d.line((start,10,start+2,12,10 if not angle else 12,12),2)
            if angle==0:d.line((5,11,10,11),5)
            d.line((start+1,12,10 if not angle else 12,12),1)
            if angle==0:d.line((12,10,10,12),2)
            elif angle==45:d.line((7,11,9,12,12,12),2)
        if self.short_peak:
            grid(im,2,0,"""
            ....dddd....
            ..ddeeeedd..
            .deeeeeeeed.
            .deeeeeeeed.
            deeeeeeeeeed
            deeeeeeeeeed
            deeeeeeeeeed
            dddddddddddd
            """)
            if self.striped:
                grid(im,2,1,'....ffff.... ..ffffffff.. ..eeeeeeee.. .dffffffffd.')
            if angle in (45,90):grid(im,10,6,'eeeed. dddddd')
        elif self.brim:
            # The visor rotates out of sight on the far side of the head.
            if angle in (0,180):
                grid(im,2,0,"""
                ....dddd....
                ..ddffeedd..
                .dffeeeeeed.
                .dfeeeeeeed.
                deeeeeeeeeed
                deeeeeeeeeed
                """)
                if back:
                    grid(im,2,5,'deeed11deeed ddd122221ddd .dddeeeeddd.')
                else:
                    grid(im,2,5,'deeeffffeeed dffeddddeffd dd11111111dd')
            elif angle==135:
                grid(im,2,0,"""
                ....ddddd.....
                ..ddfffeedd...
                .dfeeeeeeeed..
                .deeeeeeeeed..
                deeeeeeeeeeed.
                deeeddeeeeeedd
                ded1221deeeedd
                dddeeeeddddd..
                """)
            elif angle==90:
                grid(im,1,0,"""
                ....ddddd......
                ..ddfffeedd....
                .dffeeeeeeed...
                .dfeeeeeeeed...
                deeeeeeeeeed...
                deeeeeeeeeed...
                deeeeeedffffeed
                ddddddd1111111d
                """)
            else:
                grid(im,1,0,"""
                ....ddddd......
                ..ddfffeedd....
                .dffeeeeeeed...
                .dfeeeeeeeed...
                deeeeeeeeeeed..
                deeeeeeeffffed.
                deeeeeddeeeeeed
                dddddd1111111dd
                """)
            if self.striped:d.line((4,4,11,4),15)
        elif self.hat:
            if angle in (0,180):
                grid(im,1,0,"""
                .....dddd.....
                ...ddffffed...
                ..dffeeeeeed..
                .dffeeeeeeedd.
                .deeeeeeeeddd.
                .dddeeeeedddd.
                .deeffeeeeeed.
                .d111dddd111d.
                """)
            else:
                grid(im,1,0,"""
                ...dddddd.....
                .ddffffffdd...
                .dfeeeeeeeed..
                deeeddeeeeeed.
                dddeeeeeeeeed.
                .ddeeedddeeed.
                .ddeeeeffeeedd
                .d1ddddddd111.
                """)
            if self.striped:
                d.line((3,4,12,4),15)
                d.line((4,2,11,2),15)
            if angle!=180:d.line((3,6,3,7),1)
            if angle in (45,90): d.point((14,7),0)
        elif not self.hair.visible:
            d.ellipse((2,2,13,8),5)
            d.ellipse((3,3,12,9),6)
        if not back:
            if angle==45:d.point((14,9),0)
            for cx in {0:[5,10],45:[8,12],90:[11]}[angle]:
                # Preserve clear two-pixel eyes under hats and bangs.
                d.rectangle((cx-1,8,cx+1,10),6)
                d.line((cx,9,cx,10),1)
                if angle==90:d.point((cx-2,8),4)
        if self.beard:
            if angle==0:grid(im,3,11,'2255555522 .12222221.')
            if angle==45:grid(im,6,11,'2225555 .122222')
            if angle==90:grid(im,9,11,'2255 1222')
        if angle==90:d.point((13,10),5)
        if self.specs and not back:
            # Four-pixel rims and an opaque highlight. No pupils under the lenses.
            rim = format(self.frames,'x')
            x,pattern = {
                0:(2, 'rrrrr..rrrrr .r77rrrr77r. .r77r66r77r. ..rr.55.rr..'),
                45:(4,'rrrrrr.rrrr ..r77rrr77r ..r77r6r77r ...rr.55rr.'),
                90:(6,'rrrrrrrr ....r77r ....r77r .....rr.')
            }[angle]
            if self.shades:
                pattern=pattern.replace('77','11')
            grid(im,x,8,pattern.replace('r',rim))
            if self.frames!=1:
                for i,c in enumerate(pattern.split()[-1]):
                    if c=='r':d.point((x+i,11),4)
        if self.emblem and angle in (0,45):
            grid(im,7 if not angle else 9,2,'77 .7')
        self.hair.draw(im,'field',angle,flip)
        return im

    def walk(self,angle,step=0,run=False):
        flip=angle<0
        if flip:
            angle,step=-angle,-step
        im=self.image(16,32)
        d=ImageDraw.Draw(im)
        back=angle>=135
        profile=angle==90
        slant=angle in (45,135)
        top=10 if step==0 else 9
        y=top+12
        # Articulated steps are drawn over a fixed baseline, with opposed arms.
        def foot(x,floor,shade):
            x=max(1,min(12,x))
            d.line((x-1,floor,x+2,floor),1)
            d.line((x,floor-1,x+2,floor-1),shade)
            d.point((x-1,floor-1),8)
        shoe=(7 if self.shoe==7 else 9) if self.shod else 5
        if not step:
            if profile:
                grid(im,5,25,'18881 18981 18881 11881')
                foot(7,30,shoe)
            else:
                for x in [4,9]:
                    grid(im,x-1,25,'18811 18981 18881 1181')
                    foot(x,30,shoe)
        else:
            for sign in [step,-step]:
                near=sign<0
                a=sign*step
                if back:a=-a
                x=7+sign*2
                if profile:
                    x=7
                    dx=4 if run else 3
                elif slant:dx=2 if run else 1
                else:dx=0
                footx=x+a*dx
                floor=30 if a==1 else 28-int(run)
                if profile and a<0:floor+=1
                if slant and abs(footx-7)<2:footx=x
                d.line((x,25,footx,floor-2),1,4)
                d.line((x,25,footx,floor-2),9 if near else 8,2)
                foot(footx,floor,shoe if a>0 else 9)
        if self.trousers.pattern:
            # Put the lights on the legs before stamping the shirt and pack.
            for px in ([7] if profile else [5,10]):
                if im.getpixel((px,27)) in (8,9):d.point((px,27),7)
        if self.shorts and not step:d.line((5,28,10,28),5)
        x0=4 if profile else 3
        x1=11 if profile else 12
        # Jacket, undershirt and trim.
        d.rectangle((x0,y,x1,y+4),1)
        d.rectangle((x0+1,y,x1-1,y+3),11)
        d.rectangle((x0+2,y+1,x1-2,y+3),10)
        if self.trim:
            d.line((x0+1,y+2,x1-1,y+2),12)
        self.garment.field(im,y,angle)
        if back or profile:
            # Compact day pack with a contrasting flap and a clasp.
            bx={90:2,135:3,180:5}[angle]
            grid(im,bx,y,'.1111. 199981 18cc81 19c991 188881 .1111.' if back else '1181 1981 1881 1c81 1881 .11.')
        def hand(x,dy,fwd):
            x=max(1,min(12,x))
            end=y+dy
            d.rectangle((x-1,end-2,x+2,end),1)
            d.line((x,end+1,x+1,end+1),1)
            if not profile and not slant:
                d.point((x-1 if x<7 else x+2,end-2),0)
            d.line((x,end-2,x+1,end-2),10)
            d.line((x,end-1,x+1,end-1),12 if self.trim or (self.sleeve and self.garment.cuffs) else 11)
            d.line((x,end,x+1,end),6 if fwd else 5)
            if fwd:d.point((x,end),5)
        if profile:
            hand(7-step*(4 if run else 3),3-int(step!=0),step<0)
        else:
            for sign in [1,-1]:
                swing=step*sign*(-1 if back else 1)
                x=7+sign*(4+int(not slant and bool(step)))
                if slant:x-=swing*2
                hand(x,3 if swing==0 else 3+swing-int(run),swing<=0)
        stamp(im,self.field_head(angle,flip and bool(self.hair.sweep)),0,top)
        return im.transpose(Image.Transpose.FLIP_LEFT_RIGHT) if flip else im

    def profile(self):
        """Profile for the battle view. Local ear anchor (14,19)."""
        im=self.image(36,33)
        d=ImageDraw.Draw(im)
        P=d.polygon
        L=d.line
        # cheek, jaw, chin, lit temple
        P([(9,12),(23,8),(26,12),(26,17),(28,19),(27,20),(27,23),
           (25,25),(21,26),(17,26),(13,25),(8,21)],1)
        P([(9,12),(23,9),(25,12),(25,17),(27,19),(26,20),(26,23),
           (24,25),(18,25),(12,23)],4)
        P([(13,13),(24,10),(25,17),(27,19),(25,20),(26,23),
           (23,24),(19,23),(16,19)],5)
        P([(17,15),(24,12),(25,17),(27,19),(25,20),(25,23),
           (22,24),(18,21)],6)
        # Hairline, nape and loose locks
        P([(4,12),(23,10),(20,13),(18,15),(17,20),(15,23),
           (16,26),(12,25),(11,27),(9,25),(7,25),(8,24),(5,22),(6,22),(4,20)],1)
        P([(5,13),(21,11),(16,18),(14,23),(10,25),(6,21)],2)
        L((6,16,7,20,9,22),3)
        L((10,18,11,21),1)
        if self.beard:
            P([(15,17),(17,18),(18,21),(22,22),(25,21),(26,22),(24,22),
               (22,23),(23,25),(19,26),(15,24)],2)
            L((16,23,19,25,22,25),1)
        else:
            L((17,14,16,19),2)
        # ear
        P([(12,17),(15,17),(17,19),(16,22),(14,22),(12,20)],4)
        L((13,19,13,18,15,18,16,19,16,21,15,21),5)
        L((14,18,15,18),6)
        if self.short_peak:
            P([(3,16),(3,10),(6,5),(10,2),(15,1),(21,3),(25,7),(26,10),
               (30,12),(24,12),(15,15),(7,17)],1)
            P([(4,15),(4,10),(7,5),(12,2),(16,2),(21,4),(25,9),
               (25,11),(17,14),(7,16)],13)
            P([(4,12),(6,7),(9,4),(14,2),(18,3),(23,6),(25,10),(10,13),(5,15)],14)
            if self.striped:
                L((7,7,13,5,20,4),15,2)
                L((5,11,14,8,23,7),15)
            L((18,12,24,11,28,11),14)
            L((16,14,23,12,28,12),13)
        elif self.brim:
            # Fitted crown, low at the nape. Keep the bill above the brow.
            P([(3,15),(3,10),(5,6),(9,3),(14,1),(19,1),(23,3),(26,7),
               (27,11),(22,12),(16,14),(9,16),(5,16)],1)
            P([(4,14),(4,10),(6,6),(11,3),(15,2),(19,2),(23,4),(25,7),
               (26,11),(19,12),(12,14),(5,15)],13)
            P([(6,12),(6,8),(9,5),(13,3),(16,2),(19,2),(23,4),(25,7),
               (25,10),(18,11),(11,13),(6,14)],14)
            L((8,8,11,5,15,3,18,3),15)
            L((16,2,17,2),14)
            d.point((24,5),1)
            if self.striped:L((6,11,17,8,25,7),15)
            if self.emblem:grid(im,23,6,'7. 77 .7')
            P([(16,13),(23,10),(27,9),(32,9),(34,11),(33,12),(22,12)],1)
            L((18,12,24,10,31,10,33,11),14)
            L((20,12,25,11,32,11),13)
            L((21,11,26,10,29,10),15)
        elif self.hat:
            P([(1,9),(3,6),(8,3),(15,3),(23,4),(27,8),(28,11),
               (25,12),(18,14),(10,17),(4,17),(3,15),(4,13),(1,12)],1)
            P([(2,9),(5,6),(10,3),(16,3),(22,5),(26,8),(27,11),
               (18,13),(9,16),(4,16),(5,13),(2,11)],13)
            P([(3,9),(7,6),(12,3),(16,3),(22,5),(26,8),(26,10),
               (15,11),(8,14),(6,13),(9,10)],14)
            P([(6,7),(11,4),(17,4),(22,6),(17,5),(11,6),(8,8)],15)
            L((3,9,6,9,9,11,12,11),13)
            L((6,15,12,12,21,10,26,10),14,2)
            L((3,9,5,8,8,8),15)
            L((8,11,10,11,14,9),13)
            L((13,13,21,11,26,11),15)
            if self.striped:
                L((4,8,16,6,23,7),15)
                L((5,10,17,8,25,9),15)
            L((10,13,11,15),1,2)
            d.point((11,14),9)
        # A single face pass avoids accumulating outlines under the frames.
        if self.hat and not self.brim:
            grid(im,16,12,"""
            ...ddd11111
            ..111555551
            .2256666661
            22566666661
            """)
        else:
            grid(im,17,13,"""
            ....5665
            ...566665
            ..5666666
            """)
        grid(im,18,16,"""
        566666661
        566666661
        5666666661
        56666666661
        5666666661
        5666666651
        5566666451
        .556666651
        ..4556651
        ...44441
        """)
        if self.beard:
            grid(im,16,19,"""
            522
            52222666666
            52222222222
            .2222224442
            .2222226662
            ..122222221
            ...1122221
            """)
        else:
            grid(im,22,21,'....4 .4446')
            if self.longhair:
                L((17,18,17,22),2)
                L((15,21,16,21),2)
        if self.specs:
            rim=format(self.frames,'x')
            grid(im,14,14,"""
            ........gggg.
            ..gggggg6666g
            .....g677117g
            .....g677116g
            ......g6619sg
            .......ssss6
            """.replace('g',rim).replace('s','4' if self.frames==1 else rim))
            if self.shades:
                grid(im,20,15,'gggggg 71111g 11111g g1111g'.replace('g',rim))
            if self.hat and not self.brim:
                d.line((18,14,21,14),6)
                d.line((19,13,24,13),5)
                d.point((25,14),3)
                d.point((18,15),self.frames)
        else:
            grid(im,20,14,'2222 6666 7111 7711 6716')
        self.hair.draw(im,'profile')
        return im
