"""Garment layout and hair silhouettes sampled in avatar space, before posing."""
import numpy as np
from PIL import Image, ImageDraw
from math import sin
from pixels import mix


def reduce_grid(values, size):
    return np.asarray(Image.fromarray(values.astype(np.uint8)).resize(size, Image.Resampling.BOX))


class Garment:
    def __init__(self, artist):
        self.detailed = False
        self.open = self.zipper = self.pattern = self.printed = False
        self.front = self.back = None
        self.patches = []
        self.panels = False
        self.cuffs = False
        self.plain_collar = False
        if 'shirt' not in artist.model.parts:
            return

        mask, rgb = artist.model.projection(0, garment=True)
        chest = rgb[28:104, 36:93].astype(float)
        if mask[28:104, 36:93].mean() < .75:
            return
        # An open garment exposes a continuous vertical panel. A light logo
        # across the chest should not turn a pullover into an open jacket.
        light = chest.mean(2)
        center = light[:, 24:33]
        sides = np.hstack((light[:, :14], light[:, -14:]))
        self.open = bool((center > 170).mean() > .68 and
                         np.median(center) - np.median(sides) > 36)
        # A fastener is a much narrower bright ridge, flanked by dark seams.
        peak = light[:, 27:30].mean(1)
        edge = light[:, [22,23,32,33]].mean(1)
        self.zipper = not self.open and np.mean(peak - edge > 38) > .62
        self.pattern = np.mean(np.abs(np.diff(sides, axis=0))) > 23
        main = artist.colours['shirt'][0][0]
        # The body of the shirt, away from the collar, printing and hem.
        plain = np.median(chest[-16:], axis=(0,1))
        # A lower print can occupy most of the hem. Confirm the fabric
        # against the upper chest and sleeves before assigning arm colours.
        sleeve = rgb[20:36,:28][mask[20:36,:28]!=0]
        if (len(sleeve) and np.linalg.norm(plain-main)>65 and
                np.linalg.norm(np.median(sleeve,axis=0)-main)<30 and
                np.linalg.norm(np.median(chest[:40],axis=(0,1))-main)<30):
            plain = np.array(main)
        self.printed = (not self.open and not self.zipper and not self.pattern
                        and max(np.mean(np.linalg.norm(region-plain,axis=2)>88)
                                for region in (chest[:49],chest[49:])) > .075)
        p = artist.palette
        if self.open and not self.pattern:
            self.patches = self.jacket_prints(mask, rgb)
        if self.printed:
            # A second fabric runs down both flanks. Ignore background
            # outside the waist, logos in the middle and narrow collar trim.
            core = np.median(rgb[30:88,56:72], axis=(0,1))
            edges = [rgb[42:88,s][mask[42:88,s]!=0] for s in (slice(36,44),slice(85,93))]
            if all(len(edge)>150 for edge in edges):
                side = np.median(np.vstack(edges),axis=0)
                self.panels = (np.linalg.norm(core-side)>95 and
                               all((np.linalg.norm(edge-side,axis=1)<35).mean()>.6 for edge in edges))
                if self.panels:
                    p[10] = core.astype(int).tolist()
                    p[11] = mix(core,[23,15,29],.58)
                    p[12] = side.astype(int).tolist()
                    self.front = self.panel_map(mask, rgb, core, side)
                    self.back = self.panel_map(*artist.model.projection(180, garment=True), core, side)
        if self.pattern:
            # Pick the saturated fabric, not the neutral inner shirt or the
            # average of many tiny highlights. Reserve one ink for the print.
            fabric = np.vstack((chest[:,:14],chest[:,-14:])).reshape(-1,3)
            chroma = np.ptp(fabric,axis=1)
            vivid = fabric[chroma >= np.percentile(chroma,70)]
            p[10] = np.median(vivid,axis=0).astype(int).tolist()
            p[11] = mix(p[10],[50,17,29],.46)
            p[12] = np.percentile(fabric,80,axis=0).astype(int).tolist()
        elif self.zipper:
            p[10] = mix(main,[145,154,175],.22)
            p[11] = mix(main,[27,24,39],.25)
            p[12] = artist.colours['shirt'][1][0] if len(artist.colours['shirt'])>1 else [191,183,170]
        elif self.printed and not self.panels:
            p[10] = plain.astype(int).tolist()
            p[11] = mix(p[10],[50,24,40],.43)
            # A real ribbed collar can be a different colour from the print.
            collar = rgb[7:20,55:74][mask[7:20,55:74] != 0]
            if len(collar):
                p[12] = np.median(collar,axis=0).astype(int).tolist()
            self.cuffs = np.linalg.norm(np.array(p[12])-plain)>60
            self.plain_collar = not self.cuffs
            if self.plain_collar:
                # Reuse the accent ink for printed artwork on a plain tee.
                marks=chest[np.linalg.norm(chest-plain,axis=2)>75]
                if len(marks):
                    p[12]=np.median(marks,axis=0).astype(int).tolist()
            self.front = self.print_map(rgb, p)
            self.back = self.print_map(artist.model.projection(180, garment=True)[1], p)
        elif not self.open and not self.panels:
            # Plain fabric without a contrast panel needs no invented insignia.
            p[10] = main
            p[11] = mix(main,[52,27,41],.41)
        self.detailed = self.zipper or self.printed or self.pattern
        if self.detailed or not self.open:
            artist.trim = False

    @staticmethod
    def jacket_prints(mask, rgb):
        # Reduce each high-contrast mark independently of the bright undershirt.
        # Preserve its actual shape, without guessing the letter or number.
        marks = []
        for src, dest in ((slice(29,47),25),(slice(82,100),34)):
            cloth = rgb[30:96,src]
            valid = mask[30:96,src]!=0
            bright = (cloth.min(2)>185) & valid
            if not .06*valid.sum()<bright.sum()<.65*valid.sum():
                continue
            # Reject isolated piping pixels before fitting the bounding box.
            rows,cols = np.where(bright & (bright.sum(1)>2)[:,None] & (bright.sum(0)>3))
            if not len(rows):
                continue
            if np.ptp(cols) < 6 or np.ptp(rows)<9:
                continue
            region = bright[rows.min():rows.max()+1,cols.min():cols.max()+1]
            reduced = reduce_grid(region*255,(4,6))
            marks.append((dest, reduced>=160))
        return marks

    @staticmethod
    def panel_map(mask, rgb, core, side):
        # Use a coverage map for fine ink so thin dark linework survives
        # downsampling alongside much larger regions of coloured cloth.
        cloth = rgb[21:115,33:96].astype(float)
        valid = mask[21:115,33:96]!=0
        flank = np.linalg.norm(cloth-side,axis=2)<np.linalg.norm(cloth-core,axis=2)
        shadow = (cloth.mean(2)<min(core.mean(),side.mean())*.69) & valid
        def coverage(region):
            return reduce_grid(region*255,(13,14))
        out = np.full((14,13),10,np.uint8)
        out[coverage(flank & valid)>115] = 12
        lines = coverage(shadow)
        out[lines>=70] = 11
        ink = coverage((cloth.max(2)<45)&valid)
        out[(ink>68) | ((ink>25)&(lines>100))] = 1
        out[coverage(valid)<110] = 0
        return out

    @staticmethod
    def print_map(rgb, palette):
        # Reduce separate colour masks rather than averaging fabric into the
        # artwork. Preserve small bright shapes even on dark fabric.
        cloth = rgb[21:108,35:94].astype(float)
        # Exclude uncovered background outside a tapered waist.
        cloth[cloth.max(axis=2)==0]=palette[10]
        inks = np.array([palette[i] for i in (10,12,7,11)])
        nearest = np.linalg.norm(cloth[:,:,None,:]-inks,axis=3).argmin(2)
        out = np.zeros((14,13),np.uint8)
        # Small badges at the top of the source would fall under the
        # trainer collar. Fit their bounding box below it and preserve
        # thin bright strokes against an outline in the fabric shadow.
        contrast = np.linalg.norm(cloth-inks[0],axis=2)>65
        rows = np.flatnonzero(contrast.sum(1)>3)
        # A repeating horizontal print can have two clipped copies at the
        # edges. Resample the complete centre repeat once to avoid broken
        # motifs on the flanks and preserve the fabric gaps between them.
        if len(rows)>12 and contrast[:,0].sum()>8 and contrast[:,-1].sum()>8:
            gaps=np.flatnonzero(contrast.sum(0)<3)
            left=gaps[(gaps>6)&(gaps<24)]
            right=gaps[(gaps>35)&(gaps<53)]
            if len(left) and len(right):
                tile=np.s_[rows[0]:rows[-1]+1,left[-1]+1:right[0]]
                size=(3,6)
                glyph=np.zeros((6,3),np.uint8)
                glyph[reduce_grid(contrast[tile]*255,size)>65]=11
                for idx,pigment in ((1,12),(2,7)):
                    glyph[reduce_grid((nearest[tile]==idx)*255,size)>65]=pigment
                for start in (0,4,8):
                    out[4:10,start:start+3]=glyph
                return out
        if len(rows) and rows[-1]<cloth.shape[0]//2 and contrast.mean()>.04:
            area = contrast[rows[0]:rows[-1]+1]
            cols = np.flatnonzero(area.sum(0)>2)
            if len(cols)>5:
                box = np.s_[rows[0]:rows[-1]+1,cols[0]:cols[-1]+1]
                width = min(11,max(5,round(len(cols)/4)))
                height = min(7,max(3,round(width*len(rows)/len(cols))))
                size = (width,height)
                patch = out[3:3+height,(13-width)//2:(13-width)//2+width]
                patch[reduce_grid(contrast[box]*255,size)>46] = 11
                for k,ink in ((1,12),(2,7)):
                    hits = (nearest[box]==k) & contrast[box]
                    patch[reduce_grid(hits*255,size)>68] = ink
                return out
        if len(rows) and rows[0]>4 and rows[-1]>cloth.shape[0]*.7 and inks[0].mean()>170:
            # On pale fabric keep the background empty and fine dark
            # contours separate from the main colour of the artwork.
            accent = contrast & (nearest==1)
            line = contrast & (cloth.mean(2)<inks[1].mean()*.70)
            # Leave a fabric border around the upper and lower marks.
            patch=out[2:,1:12]
            region=np.s_[rows[0]:rows[-1]+1,2:-2]
            patch[reduce_grid(accent[region]*255,(11,12))>56]=12
            patch[reduce_grid(line[region]*255,(11,12))>36]=1
            return out
        for k,ink,threshold in ((3,11,128),(1,12,68),(2,7,58)):
            out[reduce_grid((nearest==k)*255,(13,14)) >= threshold] = ink
        return out

    def chest(self, im):
        d = ImageDraw.Draw(im)
        if self.open:
            d.polygon([(29,22),(35,22),(34,31),(35,36),(30,36)],7)
            d.line((29,23,29,36),11)
            d.line((31,35,34,35),9)
            if self.patches:
                d.line((33,25,33,33),11)
                d.line((34,25,34,33),10)
                # Give both marks a fabric margin, including where the
                # sleeve normally overlaps the outer edge of the jacket.
                d.line((24,27,24,30),1)
                d.line((25,25,25,30),11)
                for left, mark in self.patches:
                    for y,x in np.argwhere(mark):
                        px,py=left+int(x),25+int(y)
                        if im.getpixel((px,py)) in (10,11):
                            im.putpixel((px,py),7)
            if self.pattern:
                d.line((26,21,28,25,29,23),12)
                d.line((35,23,36,25,38,22),12)
                d.line((30,22,32,25,34,22),9)
                d.point((32,26),7)
        elif self.zipper:
            d.line((31,23,31,36),1)
            d.line((32,23,32,36),9)
            d.line((32,23,32,24),7)
            d.line((26,25,28,25),7)
            d.point((36,25),12)
            d.line((26,30,30,30),11)
            d.line((34,30,37,30),11)
            d.line((26,34,28,32),1)
            d.line((37,34,35,32),1)
            d.line((25,36,31,36,32,37,38,36),11)
        elif self.printed:
            for y,x in np.argwhere(self.front):
                px,py = int(x)+(25 if self.panels else 26),int(y)+22
                if im.getpixel((px,py)) in (10,11):
                    im.putpixel((px,py),int(self.front[y,x]))
            if self.panels:
                # Carry the side fabric through the contour of the bent torso.
                for y in range(26,35):
                    for x in (24,38):
                        if im.getpixel((x,y)) in (10,11):
                            im.putpixel((x,y),12)
            if self.cuffs:
                d.line((25,36,31,37,38,36),12)
        else:
            d.line((27,34,30,35,34,34),11)

    def field(self, im, y, angle):
        d = ImageDraw.Draw(im)
        cx = 7 if angle==0 else 9
        if angle >= 90:
            return
        if self.zipper:
            d.line((cx,y+1,cx,y+3),9)
            d.point((cx-2,y+1),12)
        elif self.panels:
            for row in range(3):
                for col in range(5):
                    px=cx-2+col
                    if im.getpixel((px,y+row+1)) in (10,11):
                        d.point((px,y+row+1),int(self.front[4+3*row,1+col*2]) or 10)
        elif self.printed:
            row = self.front[1:10]
            for x in range(3):
                block = row[:,x*4:(x+1)*4]
                if (block==7).any():
                    d.point((cx+x-1,y+2),7)
            if self.cuffs:
                d.line((cx-2,y+3,cx+2,y+3),12)
            elif (self.front[9:]==12).any():
                d.line((cx-1,y+3,cx+1,y+3),12)
        elif self.open:
            d.rectangle((cx,y+1,cx+1,y+3),7)
            if self.pattern:
                d.point((cx-2,y+2),12)
            elif self.patches and angle==0:
                for left,_ in self.patches:
                    d.point((cx-2 if left<30 else cx+3,y+2),7)

    def fabric(self, im, rect):
        # A staggered repeat gives a readable textile at the two battle scales.
        if not self.pattern:
            return
        x0,y0,x1,y1 = rect
        for y in range(y0,y1):
            for x in range(x0,x1):
                if im.getpixel((x,y)) not in (10,11):
                    continue
                u,v = (x + (y//4)*2)%4, y%4
                if (u,v) in ((1,1),(2,1),(1,2)):
                    im.putpixel((x,y),12 if (u,v)!=(1,1) else 7)
                elif (u,v)==(2,2):
                    im.putpixel((x,y),11)


class Trousers:
    """Reduce strongly patterned cloth to two fabric inks and a highlight."""
    def __init__(self, artist):
        self.pattern = False
        colours = artist.colours.get('trousers', [])
        self.knees = []
        if artist.shorts or len(colours)<2:
            return
        mask, rgb = artist.model.projection(0, trousers=True)
        if len(colours)<3 or colours[2][1] < .12*colours[0][1]:
            # Fit local high-contrast patches independently to each knee.
            # Compare against the same columns above to ignore side shading.
            for side in (slice(30,64),slice(64,98)):
                light = rgb[55:94,side].mean(2)
                valid = mask[55:94,side]!=0
                base = np.median(light[:14],axis=0)
                area = valid[14:] & (base>80)
                dark = area & (light[14:] < base-36)
                if dark.sum()<45 or dark.sum()>.58*area.sum():
                    self.knees.append(None)
                    continue
                cols = np.flatnonzero(area.sum(0)>10)
                if len(cols)<5:
                    self.knees.append(None)
                    continue
                window=np.s_[:,cols[0]:cols[-1]+1]
                patch=reduce_grid(dark[window]*255,(6,5))
                self.knees.append(patch>104)
            return
        area = mask[1:] & mask[:-1]
        contrast = np.abs(np.diff(rgb.astype(float).mean(2), axis=0))
        if np.count_nonzero((contrast>38) & (area!=0)) < .12*mask.sum():
            return
        self.pattern = True
        # Keep the hue of the print even if the dominant cluster is white.
        fabric = rgb[mask!=0].astype(float)
        chroma = np.ptp(fabric,axis=1)
        dye = fabric[chroma>=np.percentile(chroma,65)]
        self.legs = []
        for side in (slice(30,64),slice(64,98)):
            rows = []
            for ok,row in zip(mask[15:117,side],rgb[15:117,side]):
                pixels = row[ok!=0]
                if len(pixels):
                    rows.append(reduce_grid(pixels[None],(7,1))[0])
            if not rows:
                self.pattern = False
                return
            tone = reduce_grid(np.array(rows),(7,19)).mean(2)
            dark,light = np.percentile(tone,[38,79])
            self.legs.append(np.where(tone<dark,8,np.where((tone>light)&(tone>200),7,9)))

        artist.palette[8] = np.percentile(dye,27,axis=0).astype(int).tolist()
        artist.palette[9] = np.percentile(dye,80,axis=0).astype(int).tolist()

    def draw(self, im):
        for knee,(lo,hi) in zip(self.knees,((21,31),(33,45))):
            if knee is None:continue
            for row,patch in enumerate(knee):
                y=47+row
                xs=[x for x in range(lo,hi) if im.getpixel((x,y)) in (8,9)]
                for j,x in enumerate(xs):
                    col=j*6//len(xs)
                    if patch[col]:
                        im.putpixel((x,y),8)
                    elif row and knee[row-1,col]:
                        im.putpixel((x,y),7 if 1<=col<=3 else 9)
        if not self.pattern:
            return
        # Refit each row of the straight mesh to the bent leg in this pose.
        for side,(start,end) in enumerate(((21,32),(32,46))):
            for row in range(19):
                y = row+37
                xs = [x for x in range(start,end) if im.getpixel((x,y)) in (8,9)]
                for i,x in enumerate(xs):
                    im.putpixel((x,y),int(self.legs[side][row,i*7//len(xs)]))


class Hair:
    """Project visible locks over the facial features using the same depth
    test as the GLB reader. The face beneath stays on the original pixel rig."""
    def __init__(self, artist):
        self.model = artist.model
        self.visible = not artist.hat and 'hair' in self.model.parts
        self.sweep = 0
        self.flared = False
        self.long = artist.longhair
        self.cropped = self.visible and not self.long
        if self.visible:
            ids,_ = self.model.projection(0)
            # A wide hem at shoulder height needs locks instead of a flat edge.
            self.flared = self.long and (ids[105:114]==2).mean()>.46
            left,right = [(ids[64:80,x:x+14]==2).mean() for x in (42,72)]
            if abs(left-right)>.45:
                self.sweep = -1 if left>right else 1

    def draw(self, im, view, angle=0, flip=False):
        if not self.visible:
            return
        # Use the full projected hair silhouette, including the swept side.
        # Front and field eyes are registered to the GLB's eye line at y=70.
        if view=='front':
            x,y,w,h = 20,2,22,18
        elif view=='profile':
            x,y,w,h = 0,2,31,28
            angle = 55
        else:
            x,y,w,h = 0,1,16,13
        ids,_ = self.model.projection(-angle if flip else angle)
        raw = ids[11:121,10:118]==2
        if flip:
            raw = raw[:,::-1]
        mask = reduce_grid(raw*255,(w,h)) >= 109
        if self.cropped:
            # A tight crop can expose the gap between projected hair and
            # the fixed brow. Continue its hairline to the temple.
            d=ImageDraw.Draw(im)
            if view=='profile':
                d.polygon([(13,8),(23,8),(23,10),(16,15),(12,15)],2)
                d.polygon([(17,14),(22,10),(24,10),(25,13),(23,14)],5)
                d.line((19,14,23,11,24,11),6)
            elif view=='field':
                for r in range(2,5):
                    cols=np.flatnonzero(mask[r-1])
                    if len(cols):
                        d.line((int(cols[0]),y+r,int(cols[-1]),y+r),2)
                if angle in (45,90):
                    d.line((8,5,11,5),5)
                    d.line((8,6,12,6),6)
                    d.line((9,7,12,7),6)
        if self.flared:
            # Stagger the ends and scallop the sides of full, wavy hair.
            # Work on the silhouette so the underlying shoulders stay intact.
            for c in range(w):
                depth = (0,1,2,1,0,0,1)[(c*22//w)%7]
                stop = round(h*(.97-.06*depth))
                mask[stop:,c] = False
            for r in range(h//2,h):
                cols = np.flatnonzero(mask[r])
                if len(cols)>4 and (r*18//h)%5 in (0,1):
                    mask[r,cols[[0,-1]]] = False
            if view=='profile':
                # The far-side locks project below the chin in a flat mask.
                # Keep the nape visible and the fringe above the temple.
                mask[24:,13:] = False
                mask[7:10,20:24] = True
                mask[10:12,20:22] = True
            if view in ('front','field'):
                # Round the side locks without adding stray single pixels.
                for r in range(h//2,h-1):
                    mask[r] &= mask[r-1] | mask[r+1]
                if view=='field':
                    mask[-1] = False
                    if angle==0:
                        mask[8:11,1:3]=True
                        mask[8:11,13:15]=True
                        mask[10:,5:11]=False
                    if angle<90:
                        # Under a centre part, the base sprite's generic
                        # fringe would otherwise run across the forehead.
                        d=ImageDraw.Draw(im)
                        d.rectangle((4 if not angle else 7,5,11,6),5)
                        d.line((5 if not angle else 8,6,10,6),6)
                        if angle==45:
                            mask[3:6,12:14]=True
                if view=='front':
                    mask[10:14,4:6] = True
                    mask[10:14,17:19] = True
                    mask[13:16,5] = True
                    mask[16:18,7:9] = True
                    mask[16:18,14:16] = True
                    mask[17,5:7] = True
                    mask[17,16:18] = True
            # Suppress isolated tips left behind by the taper.
            below = np.pad(mask,1)
            mask &= (below[:-2,1:-1] | below[2:,1:-1] |
                     below[1:-1,:-2] | below[1:-1,2:])
        # Make space for the near eye, even when a lock spans the whole
        # profile. The opposite eye can remain hidden under a deep fringe.
        sweep = -self.sweep if flip else self.sweep
        if view=='profile':
            for row in range(10,h):
                limit = 21 + max(0,14-row) + max(0,row-17)//3
                mask[row,limit:] = False
        elif view=='front':
            for c,side in [(9,-1),(15,1)]:
                if sweep!=side:
                    mask[7:12,c-2:c+3]=False
        elif angle<135:
            for cx in {0:[5,10],45:[8,12],90:[11]}[angle]:
                if angle==90 or not sweep or (cx<8 if sweep==1 else cx>8):
                    mask[7:11,cx-1:cx+2]=False
        # Fill the exposed forehead between the GLB parting and the
        # fixed brow. Do not let clear pixels cut through the skull.
        if view=='field':
            for r in range(2,6):
                cols=np.flatnonzero(mask[r])
                if len(cols):
                    for c in range(max(3,cols[0]),min(13,cols[-1])):
                        if not mask[r,c] and not im.getpixel((c,y+r)):
                            im.putpixel((c,y+r),5 if angle<135 else 2)
        if view=='profile':
            for row in range(4,10):
                mask[row,26:] = False
            for row in range(14,22):
                mask[row,20:] = False
        for row,col in np.argwhere(mask):
            r,c = int(row),int(col)
            # A light band follows the crown. Keep the edge and the lower
            # locks in shadow so hair still separates from the face at 1x.
            edge = (not r or not c or c==w-1 or r==h-1 or
                    not (mask[r-1,c] and mask[r+1,c] and mask[r,c-1] and mask[r,c+1]))
            u,v = (c+.5)/w,(r+.5)/h
            # Follow the part with curved clusters, tapering the highlight
            # before it reaches the tips. Use broad shapes in the field.
            part = .68 if sweep<0 else .32
            curve = (u-part) + (1 if u<part else -1)*(.23*sin(3.5*v))
            band = v - 1.05*(u-.47)**2
            ink = 2 if edge or v>.66 else 13
            if not edge:
                if .08<band<.22 and .13<u<.72 and abs(curve)>.04:
                    ink=3
                elif .3<v<.72 and -.21<curve<-.15:
                    ink=2
                elif .49<v<.84 and .08<curve<.21:
                    ink=13
                elif .21<v<.31 and -.16<curve<-.03:
                    ink=3
            if self.cropped and ink==3:
                ink=13
            if self.flared and not edge and v>.39:
                wave = (c + round(1.3*sin(14*v))) % (5 if w>=20 else 4)
                if wave in (1,2):
                    ink = 13
                if wave==1 and .48<v<.64:
                    ink = 3
            im.putpixel((x+c,y+r),ink)

        # Three tones for un-hatted hair. Draw strands along the part and
        # taper the outermost lock to avoid a helmet shape at portrait scale.
        d=ImageDraw.Draw(im)
        if view=='front' and self.sweep:
            def stroke(points, ink, width=1):
                d.line([(u if self.sweep<0 else 62-u,v) for u,v in points],ink,width)
            stroke([(34,4),(27,11),(26,14),(28,18),(30,20)],2,2)
            stroke([(33,4),(27,10),(25,14),(26,17),(28,19)],13)
            stroke([(32,4),(30,5),(27,8)],3)
            stroke([(31,9),(28,12),(27,15),(29,18)],2)
            stroke([(29,4),(25,7),(24,10)],13)
        elif view=='profile' and self.long:
            if sweep<0:
                d.polygon([(21,9),(17,18),(19,24),(23,29),(19,28),(21,31),(13,25),(13,16)],2)
                d.line((22,7,16,15,16,21,19,26),13,2)
                d.line((20,9,18,12,17,17),3)
                d.line((14,16,14,21,17,26),13)
            else:
                d.line((21,11,17,15,18,20,20,22,19,25),2,2)
                d.line((19,12,16,15,17,20,19,22),13)
                d.line((6,19,7,22,11,25,10,23),2)
                d.line((10,18,11,21,14,24,13,21),13)
                d.line((12,13,13,10,17,7),3)
        elif view=='field' and sweep and angle==0:
            d.line((10 if sweep<0 else 5,4,5 if sweep<0 else 10,9),2)
            d.line((5 if sweep<0 else 10,9,4 if sweep<0 else 11,11,6 if sweep<0 else 9,13),2)
