"""Independent 64-pixel trainer poses for the isolated review."""
from PIL import ImageDraw
from pixels import stamp

def motif(im,x,y,pattern,**keys):
    for j,row in enumerate(pattern.split()):
        for i,ch in enumerate(row):
            if ch!='.':
                im.putpixel((x+i,y+j),keys[ch] if ch in keys else int(ch,16))

# One shared skeleton. Rear frames in storage order, beginning at index 3.
# Neck anchors, plus projected shoulder / elbow / wrist joint centres.
# The left shoulder advances as the torso unwinds. Wristband always stays left.
TIMING=((0,24),(1,9),(2,24),(0,9),(3,50))
NECK=((34,41),(34,42),(25,44),(31,41))
THROW=(((25,47),(12,60),(6,48)),((37,48),(20,48),(12,36)),
       ((32,44),(44,39),(52,34)),((22,46),(15,56),(12,65)))
LEAD=(((45,46),(59,52),(50,58)),((41,49),(38,61),(48,67)),
      ((24,50),(15,59),(9,68)),((40,47),(49,56),(57,63)))

class Battle:
    def face(self,im):
        d=ImageDraw.Draw(im)
        # Head turned slightly toward the raised hand.
        motif(im,21,3,"""
        ........11111......
        .....1122222211....
        ....122222222221...
        ...12222222222221..
        ..122222255555521..
        ..122225666666651..
        ..122256666666661..
        ..145556666666661..
        ..156456666666661..
        ..145456666666661..
        ...14456666666651..
        ....1225666566651..
        .....12456666651...
        ......124556651....
        ........144441.....
        """)
        if self.pompom:
            motif(im,21,0,"""
            ......1ddd1........
            .....1ddddd1.......
            ......1ddd1........
            .....111111111.....
            ....17777eeeeee1...
            ...177eeeeeeeeee1..
            ..17eeeeeeeeeeeee1.
            .1ffffffffffffffff1
            .1ff1ff1ff1ff1ff1f1
            ..1111111111111111.
            """)
        elif self.short_peak:
            motif(im,22,0,"""
            ......ddddd.........
            ....ddeeeeedd.......
            ...deeeeeeeeed......
            ..deeeeeeeeeeed.....
            ..deeeeeeeeeeeed....
            .deeeeeeeeeeeeed....
            .deeeeeeeeeeeeeed...
            deeeeeeeeeeeeeeed...
            deeeeeeeeeeeeeeedd..
            dddddd55555555dddd..
            """)
            if self.striped:
                motif(im,24,1,'..ddfffdd... .ddffffffdd. .deeeeeeeed. dfffffffffed')
        elif self.brim:
            # Nearly head-on. Curve the bill around the forehead, leaving
            # a row of skin between the shaded underside and the eyebrows.
            motif(im,21,0,"""
            ......ddddddd........
            ....ddffffeeedd......
            ...dffeeeeeeeeed.....
            ..dfeeeeeeeeeeeed....
            ..deeeeeeeeeeeeed....
            ..deeeeeeeeeeeeed....
            ..deeeeeeffffeeed....
            ..deeeeffeeeeffeed...
            ..ddeefeddddddeefd...
            ..d22dd55666655dd....
            """)
            if self.striped:d.line((23,5,36,4),15)
            if self.badge is not None:
                for row, pixels in enumerate(self.badge):
                    for col, ink in enumerate(pixels):
                        if ink:d.point((31-len(pixels)//2+col,2+row),int(ink))
        elif self.hat:
            motif(im,19,1,"""
            .......dddddd.......
            .....ddffffffdd.....
            ...ddffeeeeeeeed....
            ..dffeeeeeeeeeeed...
            .deeeedeeeeeeeeeedd.
            .dddeeeddddddeeeeed.
            .dddeefffeeefffeeed.
            ..d1deeeeeeeeeeeeed.
            ...1ddddddeeeeeddd..
            """)
            if self.striped:d.line((22,5,35,4),15)
        # Keep the cheek clear below the lenses. The upper rims do double
        # duty as the brow, with a lighter lower edge to separate the iris.
        if self.short_peak:
            motif(im,23,8,'deeeeeeeeeeeeeedd ddd22555555555ddd')
        elif self.hat and not self.brim and not self.pompom:
            motif(im,23,8,'..dddeeeeedddd1 ..2256666666661')
        if self.beard:
            motif(im,26,13,"""
            bb5666666661
            1bb5666665b1
            .1bbbbbbbb1
            ..1bb666b1
            ...1bbbb1
            .....111
            """,b=self.beard_ink)
        else:
            motif(im,28,13,"""
            .56666666
            ..6666645
            ..564445
            ...5665
            """)
        if self.round_lenses:
            motif(im,26,9,"""
            .ggg...ggg.
            g7llg6g7llg
            glllggglllg
            glllg6glllg
            .ggg565ggg.
            """,g=self.frames,l=self.lens)
        elif self.specs:
            motif(im,24,10,"""
            .gggggg66gggg.
            ..g7716gg67166g
            ..g67165667166g
            ...sss56665ss.
            """,g=self.frames,s=4 if self.frames==1 else self.frames)
            if self.shades:
                motif(im,26,11,'g7lllgg7llg10 gllllgglllg10 .ggg.66ggg.',g=self.frames,l=self.lens)
            if self.frames==1 and not self.shades:
                for x in (29,35):
                    d.point((x,10),3)
                d.point((32,11),3)
        else:
            for x in (29,35):
                d.line((x-1,10,x+1,10),2)
                d.line((x,11,x,12),1)
                d.line((x-1,11,x-1,12),7)

        self.hair.draw(im,'front')
        if self.goggles and not self.round_lenses:
            motif(im,25,10,'..1111..1111. 117lll117lll1 .1llll11llll1 ..1111661111.',l=self.lens)

    def _arm(self,im,points,left):
        # A joint is shared by both tapered sections. The skin and the sleeve
        # are drawn on the same layer before any foreground occlusion.
        d=ImageDraw.Draw(im)
        import math
        shoulder,elbow,wrist=points
        def at(a,b,t):
            return tuple(round(x+(y-x)*t) for x,y in zip(a,b))
        def section(a,b,start,end):
            dx,dy=b[0]-a[0],b[1]-a[1]
            length=math.hypot(dx,dy)
            nx,ny=-dy/length,dx/length
            if ny>0:nx,ny=-nx,-ny
            def edge(t,w):
                x,y=at(a,b,t)
                return round(x+nx*w),round(y+ny*w)
            def strip(t,u,width,c,shift=0.0):
                def side(k,s):
                    radius=start+(end-start)*k
                    return edge(k,shift+s*width*radius)
                d.polygon([side(t,-1),side(t,1),side(u,1),side(u,-1)],c)
            return strip
        def cap(p,r,c):
            x,y=p
            d.ellipse((x-r,y-r,x+r,y+r),c)
        upper=section(shoulder,elbow,4,3)
        lower=section(elbow,wrist,3,2.5)
        upper(0,1,1,1)
        lower(0,1,1,1)
        for point,r in zip(points,[4,3,2]):cap(point,r,1)
        upper(0,1,.68,4)
        lower(0,1,.68,4)
        cap(elbow,2,4)
        upper(0,1,.40,5,.6)
        lower(0,1,.42,5,.65)
        lower(.18,.8,.18,6,1)
        upper(0,.64,.72,11)
        cap(shoulder,3,11)
        upper(.02,.6,.47,10,.55)
        if self.sleeve:
            upper(.55,1,.69,11)
            cap(elbow,2,11)
            lower(0,1,.66,11)
            upper(.56,.92,.35,10,.7)
            lower(.1,.89,.35,10,.55)
        if self.sleeve and self.garment.cuffs:
            lower(.76,.90,.75,12)
        elif not self.garment.detailed:
            upper(.5,.6,.78,12)
        if left:
            lower(.80,1,1,1)
            lower(.85,.94,.80,9)
            d.point(at(elbow,wrist,.89),7)

    def _neck(self,im,phase):
        # Draw behind the collar and jaw. On release the neck leans into
        # the turn, but the top stays registered to the same ear anchor.
        nx,ny=NECK[phase]
        shift=-2 if phase==2 else 0
        d=ImageDraw.Draw(im)
        def fill(col,*pts):
            d.polygon([(nx+x+(shift if y>=0 else 0),ny+y) for x,y in pts],col)
        fill(1,(-5,-9),(4,-9),(4,-3),(5,0),(0,3),(-6,0),(-5,-3))
        fill(4,(-4,-8),(3,-8),(3,-3),(4,0),(0,2),(-5,0),(-4,-3))
        fill(5,(-3,-3),(2,-4),(3,0),(0,2),(-3,0))
        fill(6,(1,-3),(2,-3),(3,0),(1,1))

    def _strap(self, im, phase):
        # The upper end rolls over the shoulder beside the collar. Only the
        # lower end follows the pouch as the back turns away from the viewer.
        nx,ny=NECK[phase]
        if phase==2:
            # Just the outside edge shows behind the near sleeve.
            motif(im,nx-10,ny-1,"""
            ..111.
            .1891.
            .1991.
            .1981.
            1891..
            1891..
            1891..
            181...
            """)
        elif phase==1:
            motif(im,nx-8,ny-1,"""
            ..111.
            .1891.
            .1991.
            .1891.
            .18991
            ..1891
            ..18991
            ...1891
            ...18991
            ....1881
            """)
        else:
            motif(im,nx-9,ny-1,"""
            .111......
            18991.....
            18991.....
            .18991....
            ..18991...
            ...18991..
            ....18991.
            .....18991
            ......18991
            """)
            if phase==0:
                motif(im,nx-2,ny+8,'18991 .18991 ..1881')
            else:
                motif(im,nx-2,ny+8,'18991 .1881 ..11.')

    def _release_torso(self,im):
        # The near shoulder turns towards the viewer. Draw the side of the
        # ribcage and the small visible edge of the back in shoulder space.
        sx,sy=LEAD[2][0]
        d=ImageDraw.Draw(im)
        def path(pts):return [(sx+x,sy+y) for x,y in pts]
        def fill(col,*pts):d.polygon(path(pts),col)
        def seam(col,*pts,w=1):d.line(path(pts),col,w)

        # Side seam slopes back to the waist. The far sleeve is already
        # underneath this layer, so it disappears cleanly into the chest.
        fill(1,(-13,15),(-10,3),(-7,-4),(-4,-7),(5,-9),(10,-6),
             (10,-2),(7,2),(4,8),(2,15))
        fill(12 if self.garment.panels else 11,(-12,15),(-9,3),(-6,-4),(-3,-6),(5,-8),(9,-5),
             (9,-2),(6,2),(3,8),(1,15))
        fill(10,(-3,-4),(5,-7),(8,-4),(7,0),(3,6),(1,13),
             (-5,14),(-3,6))
        if self.trim:
            fill(12,(0,1),(8,-4),(7,0),(2,4),(-3,5))
        seam(11,(3,4),(-1,7),(-3,7))
        seam(11,(2,9),(-4,11))

        # In profile the collar is seen on a diagonal, and the shoulder strap
        # curves away around the back instead of crossing the visible chest.
        self._neck(im,2)
        seam(1,(-8,-5),(-3,-3),(2,-4),(6,-7),w=4)
        seam(10 if self.garment.panels or self.garment.plain_collar else 12,(-8,-6),(-3,-4),(2,-5),(5,-7),w=2)

        # The foreshortened pack sits behind the upper arm. Keep the clasp
        # and leading edge visible so the change in orientation reads at 1x.
        fill(1,(-19,15),(-18,8),(-12,1),(-8,0),(-5,4),(-6,10),(-10,15))
        fill(8,(-18,15),(-17,8),(-11,2),(-8,1),(-6,4),(-7,10),(-11,15))
        fill(9,(-17,9),(-12,3),(-9,2),(-10,7),(-15,11))
        seam(1,(-17,11),(-13,9),(-9,4))
        seam(12,(-15,9),(-14,11),w=2)
        seam(7,(-15,9),(-14,9))
        self._strap(im,2)
        self._arm(im,LEAD[2],False)
        if self.sleeve:
            seam(11,(-12,10),(-14,13))
        # Join the sleeve cap to the sloped yoke and shade the armpit.
        seam(10,(-3,-1),(-1,-3),(1,-3))
        seam(11,(3,-1),(3,1),(1,3))
        seam(1,(4,0),(3,2),(0,4))

    def rear(self,phase):
        im=self.image(64,64)
        d=ImageDraw.Draw(im)
        P,L=d.polygon,d.line
        nx,ny=NECK[phase]
        # The pitching arm is on the far side of the body. It is composited
        # once, including the cuff and fingers, never repainted over the ribs.
        self._arm(im,THROW[phase],True)
        if phase in (0,1):
            u,v=THROW[phase][2]
            # Keep the ball on its own layer so the brief return to pose 0
            # after release never puts a second ball in the hand.
            motif(im,u-5,v-7,"""
            ..11..11.
            .15611551
            .15666541
            .15665541
            ..146651.
            ...1451..
            ....11...
            """)
        elif phase==2:
            motif(im,50,27,"""
            .....11.......
            ....15611111..
            ...1566666651.
            ..1566655111..
            ..156666551...
            .156655511....
            15555541......
            155441........
            .1411.........
            """)
        if phase==2:
            self._release_torso(im)
            self.garment.fabric(im,(0,34,54,64))
            stamp(im,self.profile(),nx-15,ny-30)
            return im
        right_in_front = phase == 1
        if not right_in_front:
            self._arm(im,LEAD[phase],False)
        # Separate silhouette for each torso angle. At the turn the back narrows
        # and the seam, shoulder strap and pouch all move toward the far edge.
        bottom=[36,35,19,31][phase]
        width=[12,9,11,11][phase]
        def point(x,y):
            t=(y-ny)/(64-ny)
            return (round(nx+(bottom-nx)*t+x*width/11),y)
        def shape(c,*pts):P([point(*p) for p in pts],c)
        def seam(c,w,*pts):L([point(*p) for p in pts],c,w)
        shape(1,(-10,64),(-12,49),(-9,ny+2),(-5,ny-2),(4,ny-2),
              (10,ny+2),(12,50),(9,64))
        shape(11,(-9,64),(-11,49),(-8,ny+3),(-4,ny-1),(5,ny),(9,ny+3),(11,50),(8,64))
        shape(10,(-6,64),(-9,48),(-5,ny+1),(4,ny),(9,ny+4),(8,55),(7,64))
        if self.trim:
            shape(12,(-10,ny+5),(1,ny+9),(10,ny+4),(10,ny+7),(1,ny+12),(-10,ny+8))
        if self.garment.printed:
            for row,col in zip(*self.garment.back.nonzero()):
                x,y=point((int(col)-6)*1.35,ny+3+int(row)*2)
                if y<64 and im.getpixel((x,y)) in (10,11):
                    d.rectangle((x,y,x+1,y+1),int(self.garment.back[row,col]))
        # Collar just behind the nape.
        self._neck(im,phase)
        seam(1,4,(-7,ny),(0,ny+3),(7,ny))
        seam(10 if self.garment.panels or self.garment.plain_collar else 12,2,(-7,ny),(0,ny+3),(7,ny))
        shift=[1,-5,-2,0][phase]
        def bag(x,y):return point(x+shift,y)
        def line(c,w,*pts):L([bag(*p) for p in pts],c,w)
        def patch(c,*pts):P([bag(*p) for p in pts],c)
        patch(1,(-8,64),(-8,59),(1,50),(6,50),(9,54),(8,58),(3,64))
        patch(8,(-7,64),(-7,59),(2,51),(6,51),(8,54),(7,58),(2,64))
        patch(9,(-6,59),(2,51),(5,51),(7,54),(0,60))
        line(1,1,(-6,61),(-1,62),(7,55))
        line(12,2,(-1,59),(1,61))
        line(7,1,(-1,59),(0,59))
        self._strap(im,phase)
        if phase==0:
            motif(im,44,55,'.11111.. 1566551. 15555541 .144441.')
        if right_in_front:
            self._arm(im,LEAD[phase],False)
        self.garment.fabric(im,(0,36,64,64))
        stamp(im,self.profile(),nx-15,ny-30)
        return im

    def front(self):
        im=self.image(64,64)
        d=ImageDraw.Draw(im)
        P,L=d.polygon,d.line
        # Weight carried on the nearer leg. Pants end at separate shoe cuffs.
        P([(26,35),(37,35),(40,41),(41,47),(45,56),(39,58),(33,47),
           (31,44),(29,49),(28,58),(21,58),(22,48)],1)
        P([(27,36),(36,36),(39,41),(40,47),(44,55),(40,57),(34,46),
           (31,42),(28,49),(27,57),(22,57),(23,48)],8)
        P([(27,37),(31,38),(26,49),(25,55),(23,55),(24,47)],9)
        P([(34,39),(37,39),(39,47),(43,54),(41,54),(37,47)],9)
        L((23,50,26,48),8)
        L((37,47,39,47),8)
        self.trousers.draw(im)
        if self.shorts:
            P([(23,46),(28,47),(26,56),(23,56)],5)
            P([(36,47),(40,46),(44,55),(40,56)],5)
            L((25,48,24,54),6,2)
            L((38,48,42,54),6,2)
        shoe=7 if self.shod and self.shoe==7 else (1 if self.shod else 5)
        motif(im,18,55,'....111111. ...19sss91. ..1ssss991. .1ss99sss1. 1sssssss81. 199999991.. .1111111...',s=shoe)
        motif(im,39,54,'..11111.... .199ss11... 19sssss11.. 1sss99sss1. 18ssssssss1 19999999991 .111111111.',s=shoe)
        # Arms: a relaxed fist below the right elbow, the left palm up.
        skin=6 if not self.sleeve else 10
        shadow=4 if not self.sleeve else 11
        P([(27,21),(23,21),(18,28),(16,36),(20,38),(23,31),(27,27)],1)
        P([(24,23),(19,28),(17,35),(20,36),(22,30),(26,26)],shadow)
        L((19,35,21,29),skin,2)
        P([(27,21),(23,22),(19,27),(23,30),(27,26)],11)
        P([(25,22),(23,23),(20,26),(23,27)],10)
        L((20,27,23,29),11 if self.garment.detailed else 12,2)
        L((19,28,22,30),1)
        motif(im,15,34,'..1111. .156651 1566551 1555541 .14541. ..111..')
        P([(35,22),(39,22),(44,29),(49,27),(52,31),(44,35),(41,35),(35,28)],1)
        P([(37,24),(43,31),(49,28),(51,30),(43,34),(40,32)],shadow)
        L((42,32,49,29),skin,2)
        P([(36,22),(39,23),(43,29),(39,31),(36,27)],11)
        P([(37,22),(40,25),(42,28),(39,28)],10)
        L((39,29,41,27),11 if self.garment.detailed else 12,2)
        L((39,31,43,29),1)
        L((44,32,47,30),skin)
        L((47,28,49,31),1,3)
        L((47,28,49,31),9)
        if self.sleeve and self.garment.cuffs:
            L((17,33,20,34),12,2)
            L((46,29,47,31),12,2)
        # The palm and ball are shaped together so the grip doesn't float.
        motif(im,48,20,"""
        ...1111...
        ..1rhrr1..
        .1hrrrrr1.
        .1rr11rr1.
        .11177111.
        .17711771.
        1517777151
        1561111651
        .15666541.
        .1555441..
        ..1411....
        """,r=14 if self.hat else 15,h=7)
        # Keep the front of the shirt free of bag straps or jewellery.
        P([(23,22),(29,19),(36,19),(40,23),(38,31),(39,37),(32,38),(23,37),(25,30)],1)
        P([(24,23),(29,20),(35,20),(39,23),(37,31),(38,36),(32,37),(24,36),(26,30)],11)
        P([(26,22),(34,21),(38,23),(36,30),(37,35),(27,35),(27,28)],10)
        if self.trim:
            P([(25,25),(32,28),(38,25),(38,28),(32,31),(26,28)],12)
        self.garment.fabric(im,(17,22,44,36))
        self.garment.chest(im)
        if not self.garment.pattern:
            plain=self.garment.panels or self.garment.plain_collar
            L((27,21,32,24,36,21),11 if plain else 12,1 if plain else 2)
        if self.garment.zipper:
            motif(im,25,19,'...cc......cc .cccc.....ccc 1ccc.......cc .cc.........c')
            L((29,23,31,24),11)
            L((33,24,35,22),11)
        P([(29,17),(34,17),(34,22),(32,23),(29,21)],4)
        L((31,21,33,21),5)
        head=self.image(64,64)
        self.face(head)
        stamp(im,head.crop((19,0,42,21)),19,2)
        if self.hair.visible:
            # A tapered lock beside the jaw can leave a one-pixel hole
            # once the head is joined to the neck. Keep open gaps intact.
            pixels=im.load()
            for y in range(16,22):
                for x in range(20,42):
                    if pixels[x,y]==0 and pixels[x-1,y] and pixels[x+1,y] and pixels[x,y-1] and pixels[x,y+1]:
                        pixels[x,y]=2
        return im

