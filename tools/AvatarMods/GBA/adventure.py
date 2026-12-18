"""SteamBoy Adventure player. Eight clockwise facings from north, four frames each."""
import numpy as np
from PIL import Image

from pixels import mix
from style import reduce_grid

# Head layers include a one-pixel beanie rim and sideburns.
front="""
....rrrrrr......
..rrtaaaaoorr...
.rtoaapaooottr..
.rtoaoaootootr..
.rtaoaootoottrr.
.rtooootttttrrr.
..rrrmmmmmmrrr..
..iggggssggggi..
.idgwewggwewgdi.
.imgsewgmwesgmi.
..ikgggssgggki..
...ikkkkkkkki...
....ikhmmhki....
.....ikkkki.....
"""
side="""
...rrrrrr.......
.rrtoaaaaoor....
rtooaoapaaoor...
rtooaoaooaootr..
rttotooaooootr..
.rtttottooootr..
.rrttttrrrmmmi..
..ikkhkkmggggi..
..ikmdggggwegi..
..ihmsmkkgmegi..
...ikmdkkmggsi..
...ikkhkkkkkki..
....ikkkkmsmi...
.....iiikkki....
"""
back="""
.....rrrrrr.....
...rraaaaoorr...
..raapaoooottr..
..raoaooootttr..
.rtooaootooottr.
.rtototottottrr.
.rrttottttttrrr.
..irrrrtttrrri..
.idkhkkrrrkkkdi.
.imkkhhkkhkkkmi.
..ikhkkkkkkkki..
...ikkhkkhkki...
....ikkkkkki....
.....idmmmi.....
"""
torso="""
.....idmmdi.....
....izymmyzi....
...ilfyvuyfci...
...ilcbvubcci...
...iyybuubyyi...
...iffyvubyfi...
...ilfbuubfci...
...ilcbvubcci...
...ibcvvvvcbi...
...izcijjjczi...
"""
rear="""
.....idmmdi.....
....izyyyyzi....
...ilccccccci...
...illccccbci...
...icllcccbci...
...icclcccbci...
...iccclcccci...
...ibccccccbi...
...ibbccccbbi...
...izzbbbbzzi...
"""
profile="""
....idmmi...
...izyyyi...
..ilccclbi..
..ilccbcbi..
..iccbbcyi..
..iccbcffi..
..iccccfbi..
..ibccclbi..
..ibbcccci..
..izzbbczi..
"""

quarter = """
....rrrrrr......
..rrtaaaaoorr...
.rtoaapaooottr..
.rtoaoaootootr..
.rtaoaootoottrr.
.rtooootttttrrr.
..rrrtttmmmmmr..
..ikkmggggmgggi.
..ikdggwegggwgi.
..ihsmgseggsegi.
...ikmgggmssggi.
....ikkkkkkkki..
.....ikkhmmki...
......ikkkki....
"""
away = """
.....rrrrrr.....
...rraaaaoorr...
..raapaoooottr..
..raoaooootttr..
.rtooaootooottr.
.rtototottottrr.
.rrttottttttrrr.
..irrrrtttrrri..
..ikhkkrrrkdmi..
..ikkhhkkhksmi..
..ikhkkkkkkmdi..
...ikkhkkhkki...
....ikkkkkki....
.....idmmmi.....
"""
closed_side = """
....idmmi...
...ibccbi...
..ilccclbi..
..ilccbcbi..
..iccbbcbi..
..iccbccci..
..icccclbi..
..ibccclbi..
..ibbcccci..
..ibbbbcbi..
"""


def colours(artist):

    def dye(part, index=0, default=(50,40,46)):
        samples = artist.colours.get(part, ())
        return np.array(samples[index][0] if index < len(samples) else default, float)

    hat = dye('headwear')
    coat = dye('shirt', default=artist.palette[10])
    gold = dye('shirt',1,coat)
    shirt = dye('shirt',2,[235,229,217])
    skin = dye('head',default=artist.palette[6])
    denim = dye('trousers',default=artist.palette[8])
    shoe = dye('shoes',default=skin)
    hair = dye('hair')
    rim = dye('glasses')
    if not artist.garment.open or artist.garment.pattern:
        coat = np.array(artist.palette[10],float)
        gold = np.array(artist.palette[12],float)
        shirt = [235,230,221]
    ink=np.array([44,27,38])
    pal={
     'i':ink, 'k':mix(hair,[42,36,51],.49),'h':mix(hair,[95,78,89],.65),
     'r':mix(hat,[57,10,31],.66),'t':mix(hat,[95,20,36],.36),'o':hat,
     'a':mix(hat,[255,148,48],.58),'p':mix(hat,[255,199,98],.8),
     'g':mix(rim,[108,60,43],.50),'e':[36,24,33],'w':[255,249,222],
     's':skin,'m':mix(skin,[212,115,83],.41),'d':mix(skin,[128,50,46],.69),
     'b':mix(coat,[45,23,41],.55),'c':coat,'l':mix(coat,[222,185,119],.34),
     'y':gold,'f':mix(gold,[255,235,67],.80),'z':mix(gold,[150,62,12],.64),
     'u':mix(shirt,[255,250,227],.68),'v':mix(shirt,[79,61,98],.39),
     'j':mix(denim,[32,20,44],.38),'n':mix(denim,[92,120,158],.48),
     'q':mix(denim,[130,163,192],.62),'x':mix(shoe,[74,58,79],.5),
     'W':mix(shoe,[255,252,237],.6), 'B':mix(dye('shoes',3,shoe*.4),ink,.5)
    }
    pal['L'] = artist.palette[artist.lens]
    if artist.hat and hair.mean()>90:
        pal['k'], pal['h'] = mix(hair,ink,.35), mix(hair,[95,78,89],.35)
    pal['H'] = mix(hair,[255,218,160],.32)
    pal['K'] = mix(hair,ink,.37)
    pal['A'] = hair
    if not artist.shod:
        pal['x'],pal['W'],pal['B'] = pal['m'],pal['s'],pal['d']
    elif shoe.mean()<115:
        pal['W'],pal['x'] = shoe,mix(shoe,ink,.5)
    return {k:tuple(map(int,v))+(255,) for k,v in pal.items()}


class Player:

    def __init__(self, artist):
        self.artist = artist
        self.pal = colours(artist)
        self.open = artist.garment.open
        self.heads = {angle:self.head(angle) for angle in range(0,181,45)}

    def stamp(self, im, ox, oy, rows, flip=False, arm=False, leg=False):
        a = self.artist
        for j,row in enumerate(rows.split()):
            for i,key in enumerate(row):
                if key == '.':
                    continue
                x = 15-ox-i if flip else ox+i
                if arm:
                    if not a.sleeve and j>=3 and key != 'i':
                        key = 'm' if key in 'bzd' else 's'
                    elif not self.open and key in 'yfz':
                        key = 'y' if a.garment.cuffs and key=='z' else 'c'
                if leg and key in 'jnq':
                    if a.shorts and j>=3:
                        key = 'm' if key=='j' else 's'
                    elif a.trousers.pattern:
                        tone = a.trousers.legs[int(x>=8)][min(j*3,18),(x*2)%7]
                        im.putpixel((x,oy+j),tuple(a.palette[tone])+(255,))
                        continue
                    elif j==4 and a.trousers.knees and a.trousers.knees[int(x>=8)] is not None:
                        key = 'q'
                im.putpixel((x,oy+j),self.pal[key])

    def head(self, angle):
        a = self.artist
        im = Image.new('RGBA',(16,14))
        rows = {0:front,45:quarter,90:side,135:away,180:back}[angle].split()
        if not a.hat:
            rows[:7] = ['................','.....iiiiii.....','...immssssmmi...',
                        '..imssssssssmi..','..imssssssssmi..','..imssssssssmi..',
                        '..imssssssssmi..']
            if a.hair.visible:
                # Let the projected hairline define the edges above the temples.
                # Keeping the full skin dome here pokes through very short crops.
                rows[1:5] = ['................','.....AAAAAA.....',
                             '....KAAAAAAK....','...KAAAAAAAAK...']
            if angle>=135 and a.hair.visible:
                rows[5:7] = [row.replace('s','A').replace('m','K') for row in rows[5:7]]
                rows[7:9] = [row.replace('r','K') for row in rows[7:9]]
            elif angle>=135:
                rows[7:13] = [r.translate(str.maketrans('khr','msm')) for r in rows[7:13]]
            elif angle==90:
                rows[6]='..ikkkkmmmssmi..'
        if angle<135 and not a.specs:
            rows[7:11] = {
                0:['..ikmmssssmmki..','.idkwessssewkdi.','.imkmesmssemkmi.','..ikmmssssmmki..'],
                45:['..ikkmmsssmmsi..','..ikdmswesmwei..','..ihsmssesmsmi..','...ikmmssssmmi..'],
                90:['..ikkhkkmmmmsi..','..ikmdkkmswei...','..ihmsmkkmsemi..','...ikmdkkmsssi..']
            }[angle]
        if a.shades and angle<135:
            # Remove pupils even on light, reflective lenses.
            rows[8:10] = {
                0: ['.idgwLLggwLLgdi.', '.imgLLLggLLLgmi.'],
                45: ['..ikdggwLLggwLg.', '..ihsmgLLLggLLg.'],
                90: ['..ikmdggggwLLg..', '..ihmsmkkgLLLg..']
            }[angle]
        if not a.beard and angle<135:
            rows[11:] = {
                0:['...imssddssmi...','....imssssmi....','.....iimmii.....'],
                45:['....imsssddsi...','.....imssssmi...','......iimmii....'],
                90:['...ikkhmssddi...','....ikkmssmi....','.....iimmii.....']
            }[angle]
        self.stamp(im,0,0,' '.join(rows))
        if a.hat and (a.brim or a.short_peak or a.pompom):
            # Keep the same rotating bill, knit bands and logo as the field export.
            top = a.field_head(angle)
            for y in range(8):
                for x in range(16):
                    idx = top.getpixel((x,y))
                    if idx or y<7:
                        im.putpixel((x,y),tuple(a.palette[idx])+(255,) if idx else (0,0,0,0))
        elif not a.hat and a.hair.visible:
            locks = a.image(16,14)
            a.hair.draw(locks,'field',angle)
            for y,x in np.argwhere(np.isin(np.asarray(locks),[2,3,13])):
                if a.goggles and 7<=y<=10 and angle<135 and x>=angle//10:
                    continue
                key = {2:'K',3:'H',13:'A'}[locks.getpixel((int(x),int(y)))]
                im.putpixel((int(x),int(y)),self.pal[key])
        return im

    def body(self, im, y, back_view, diagonal):
        a = self.artist
        g = a.garment
        pattern = rear if back_view or not self.open else torso
        if not self.open:
            pattern = pattern.replace('y','c').replace('z','b')
        if diagonal and self.open and not back_view:
            pattern = ' '.join(r[:5] + r[4:11] + r[12:] for r in pattern.split())
        self.stamp(im,0,y,pattern)
        if g.printed:
            art = g.back if back_view else g.front
            # Reduce colour coverage independently to keep narrow strokes visible.
            for index in (10,11,12,7,1):
                hits = reduce_grid((art==index)*255,(7,6))
                for row,col in np.argwhere(hits>=65):
                    x = 5+int(col)+(1 if diagonal else 0)
                    im.putpixel((x,y+2+int(row)),tuple(a.palette[index])+(255,))
        elif g.zipper and not back_view:
            self.stamp(im,8+int(diagonal),y+2,'v b v b v b v')
        elif g.pattern:
            for x in (4,10):
                self.stamp(im,x,y+3,'yf .y .. fy y.')

    def leg(self, im, mirror, step, lateral):
        # Contact, passing, and receding feet share the same hip joint.
        if step==0:
            rows='ijnnnj ijnqni ijnni. ijnni. ijni.. ijni.. ixWi.. iWWi.. iBBi..'
        elif step>0:
            rows='..ijnnj .ijnqni .ijnni. .ijnni. .ijni.. .ijni.. .ixWi.. iWWWi.. iBBBi..'
        else:
            rows='ijnnnj ijnnni ijnni. ijni.. ijni.. ixWi.. iBBi..'
        # A forward step moves right on a southeast heading, left on a northwest one.
        offset = (-1 if mirror else 1) * step * lateral
        self.stamp(im,(2 if step>0 else 3)+offset,23,rows,mirror,leg=True)

    def sleeve(self, im, mirror, swing, y, diagonal):
        if swing==0:rows='..ib .ilc .icc .iyy .iff .ibc .icb .izy .ims .idi'
        elif swing>0:rows='..ib .ilc .icc .iyy .iff .ilc .icc .izy .ims .idm ..ii'
        else:rows='..ib .ilc .iyy .iff .ibc .ibc .izz .idm ..ii'
        self.stamp(im,1 if diagonal and not mirror else 0,y+2,rows,mirror,arm=True)

    def sideleg(self, im, near, step):
        if step==0:
            rows='ijnnni ijnqni ijnni. ijnni. ijnni. ijjji. ixWWi. ixWWWi iBBBBi'
            x=5 if near else 6
        elif step>0:
            x=5
            rows='ijnnni. .ijnnni .ijnqni ..ijnni. ...ijnni ...ijjni ....ixWWi ....iWWWWi ....iBBBBi'
        else:
            x=1
            rows='....ijnnni ...ijnnni ...ijnni ..ijnni. .ijnni.. .ijji... ixWWi... iBWWWi.. .iBBBi..'
        if not near:rows=rows.translate(str.maketrans('nqW','jnx'))
        self.stamp(im,x,23,rows,leg=True)

    def drawframe(self, facing, s):
        if facing>4:
            return self.drawframe(8-facing,-s).transpose(Image.Transpose.FLIP_LEFT_RIGHT)
        angle = (4-facing)*45
        back = angle>=135
        diagonal = angle in (45,135)
        im=Image.new('RGBA',(16,32))
        y=int(s==0)
        if angle!=90:
            lateral = {45:1,135:-1}.get(angle,0)
            for side_i in (0,1):
                step=s*(1 if side_i else -1)
                if back:step=-step
                self.leg(im,side_i,step,lateral)
            self.body(im,y+13,back,diagonal)
            for side_i in (0,1):
                swing=s*(-1 if side_i else 1)
                if back:swing=-swing
                self.sleeve(im,side_i,swing,y+13,diagonal)
        else:
            self.sideleg(im,False,-s)
            self.sideleg(im,True,s)
            if s>0:self.stamp(im,10,y+16,'ib.. ibi. izbi .ibi .izi .idmi ..ii',arm=True)
            elif s<0:self.stamp(im,1,y+16,'...ib ..ibi ..izi .ibi. .izi. idmi. .ii..',arm=True)
            self.stamp(im,2,y+13,profile if self.open else closed_side)
            if s==0:
                self.stamp(im,5,y+15,'ilci icci iyyi iffi ibci icci izyi imsi .idi',arm=True)
            elif s>0:
                self.stamp(im,1,y+15,'.....ilci ....ilcci ....iyyyi ...ifffi. ..ibcci.. .ibcci... .izzi.... imsi..... .ii......',arm=True)
            else:
                self.stamp(im,5,y+15,'ilci...... ilcci..... iyyyi..... .ifffi.... ..iccci... ...ibcci.. ....izzyi. .....imsi. ......ii..',arm=True)
        head = self.heads[angle]
        im.paste(head,(0,y),head)
        return im


def render(artist):
    player = Player(artist)
    sheet = Image.new('RGBA',(64,256))
    for direction in range(8):
        idle = player.drawframe(direction,0)
        for col,step in enumerate((0,1,0,-1)):
            frame = idle if not step else player.drawframe(direction,step)
            sheet.paste(frame,(16*col,32*direction))
    return sheet
