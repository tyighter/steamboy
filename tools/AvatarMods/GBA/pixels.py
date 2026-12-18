"""Original pixel templates. Coordinates are final pixels, never anti-aliased."""
from functools import lru_cache
from math import sin,cos,radians
import numpy as np
from PIL import Image,ImageDraw,ImageFilter

def mix(a,b,f):
    return np.clip(np.rint(np.array(a)*(1-f)+np.array(b)*f),0,255).astype(int).tolist()

def outline(im):
    a=np.asarray(im)
    m=a!=0
    v=np.pad(m,1)
    edge=(v[:-2,1:-1]|v[2:,1:-1]|v[1:-1,:-2]|v[1:-1,2:])&~m
    im.paste(1,(0,0,*im.size),Image.fromarray(edge))
    return im

def stamp(dst,im,x,y):
    dst.paste(im,(x,y),Image.fromarray(np.asarray(im)!=0))

def disc(draw,x,y,r,col):
    draw.ellipse((x-r,y-r,x+r,y+r),col)

def limb(d,points,r,c):
    d.line(points,c,2*r+1,joint='curve')
    for x,y in points:
        disc(d,x,y,r,c)

def shrink(mask,n):
    return np.asarray(Image.fromarray(mask.astype('uint8')*255).resize((n,n),Image.Resampling.BOX))>110

class Artist:
    def __init__(self, model):
        self.model=model
        self.colours={name:model.colours(name) for name in model.parts}
        def dominant(name,fallback):
            return self.colours.get(name,[(fallback,0)])[0][0]
        skin=dominant('head',[235,174,134])
        hair=dominant('hair',[57,39,38])
        shirt=dominant('shirt',dominant('costume',[90,155,178]))
        pants=dominant('trousers',[64,77,98])
        hat=dominant('headwear',hair)
        glasses=dominant('glasses',[32,22,28])
        self.hat='headwear' in model.parts
        self.goggles='lenses' in model.parts and 'glasses' not in model.parts
        self.specs=self.goggles or 'glasses' in model.parts
        self.shod='shoes' in model.parts
        self.shorts='trousers' in model.parts and model.vertices('trousers')[:,1].min()>.24
        self.sleeve='shirt' in model.parts and abs(model.vertices('shirt')[:,0]).max()>.4
        ids,rgb=model.projection(0)
        jaw=rgb[90:101,45:83][ids[90:101,45:83]==1]
        self.beard=bool(len(jaw) and np.mean(np.linalg.norm(jaw-np.array(skin),axis=1)>95)>.28)
        # Facial hair is painted on the head, independent of the hair mesh.
        # Use the outline ink for dark stubble, even under light hair.
        self.beard_ink=1 if self.beard and np.percentile(jaw.mean(1),25)<48 else 2
        self.trim=False
        accent=mix(shirt,[106,20,32],.46)
        if len(self.colours.get('shirt',[]))>1:
            (c,w),(second,w2)=self.colours['shirt'][:2]
            self.trim=w2>w*.24
            if self.trim:
                # Choose a warm or cool contrast panel from the actual garment.
                shirt,accent=second,c
            else:
                accent=second
        stripe=mix(hat,[255,248,146],.5)
        self.striped=len(self.colours.get('headwear',[]))>1 and self.colours['headwear'][1][1]>.07*self.colours['headwear'][0][1]
        if self.striped: stripe=self.colours['headwear'][1][0]
        ink=[30,22,42]
        dark=[49,29,62]
        self.frames=1 if np.mean(glasses)<95 else (15 if self.hat else 14)
        self.shoe=2 if not self.shod or np.mean(dominant('shoes',ink))<96 else 7
        self.palette=[[0,0,0],ink,mix(hair,[57,36,54],.32),mix(hair,[255,208,162],.32),
             mix(skin,[126,36,63],.55),mix(skin,[209,87,46],.35),skin,[255,249,233],
             mix(pants,dark,.38),mix(pants,[216,222,255],.19),
             shirt,mix(shirt,[85,16,49],.42),accent,
             mix(hat,dark,.37) if self.hat else mix(hair,[208,151,113],.20),
             hat if self.hat else glasses, stripe if self.hat else [66,115,154]]
        # Convert once to GBA RGB555 and back for exact on-screen previews.
        self.palette=[[(v>>3)*255//31 for v in col] for col in self.palette]

    def image(self,w,h):
        im=Image.new('P',(w,h))
        im.putpalette(sum(self.palette,[]))
        im.info['transparency']=0
        return im


