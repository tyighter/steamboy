from pathlib import Path
import json,struct,zlib,hashlib
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'assets/Adventure/Imported';R=Path('D:/games/recomps/The Legend of Zelda - The Minish Cap [2004]/assets/usa')
def pak(name):
 d=(R/(name+'.pak')).read_bytes();n,names=struct.unpack_from('<II',d,8);out={}
 for i in range(n):
  a,l,p,s=struct.unpack_from('<IIQQ',d,40+i*24);out[d[names+a:names+a+l].decode()]=d[p:p+s]
 return out
packs={n:pak(n)for n in ['maps','gfx','palettes']};files={k:v for pack in packs.values()for k,v in pack.items()}
def js(n):return json.loads((R/(n+'.json')).read_text())
def lz(d):
 if d[0]!=16:return d
 size=int.from_bytes(d[1:4],'little');p=4;out=bytearray()
 while len(out)<size:
  bits=d[p];p+=1
  for bit in range(7,-1,-1):
   if len(out)>=size:break
   if bits&(1<<bit):
    a,b=d[p:p+2];p+=2
    for _ in range((a>>4)+3):out.append(out[-(((a&15)<<8|b)+1)])
   else:out.append(d[p]);p+=1
 return out[:size]
def get(e):
 d=files[e['file']];return lz(d)if e.get('compressed')else d
def png(path,w,h,pixels):
 def c(t,d):return struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d)&0xffffffff)
 raw=b''.join(b'\0'+bytes(pixels[y*w*4:(y+1)*w*4])for y in range(h));path.write_bytes(b'\x89PNG\r\n\x1a\n'+c(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6,0,0,0))+c(b'IDAT',zlib.compress(raw))+c(b'IEND',b''))
vram=bytearray(65536);desc=js('area_tile_sets')['2'][0]
for e in desc:
 if 'file'in e:
  d=get(e);at=e['dest']-0x6000000;vram[at:at+len(d)]=d
palette=[(0,0,0,0)]*256
for group in js('palette_groups')[str(desc[-1]['palette_group'])]['entries']:
 at=group['dest_palette_num']*16
 for e in group.get('palette_files',[]):
  d=files[e['file']];words=struct.unpack('<'+'H'*(len(d)//2),d)
  for c in words:palette[at]=((c&31)*255//31,((c>>5)&31)*255//31,((c>>10)&31)*255//31,255);at+=1
W,H=1008,960;scene=bytearray(W*H*4)
for layer in range(2):
 metas=get(js('area_tiles')['2'][layer]);maps=get(js('area_room_maps')['2'][0][layer]);print('layer',layer,len(metas),len(maps),hex(max(struct.unpack('<'+'H'*(len(maps)//2),maps))))
 for i,index in enumerate(struct.unpack('<'+'H'*(len(maps)//2),maps)):
  index&=4095
  if index*8+8>len(metas):continue
  for q,v in enumerate(struct.unpack_from('<4H',metas,index*8)):
   for y in range(8):
    for x in range(8):
     sx=7-x if v&1024 else x;sy=7-y if v&2048 else y;p=(v&1023)*32+sy*4+sx//2;color=(vram[p]>>(4*(sx%2)))&15
     if not color and layer:continue
     px=i%(W//16)*16+q%2*8+x;py=i//(W//16)*16+q//2*8+y;at=(py*W+px)*4
     scene[at:at+4]=bytes(palette[(v>>12)*16+color])
preview=ROOT/'.build/minish-town.png';png(preview,W,H,scene)
print('Rendered',preview)

def crop(name,x,y,w,h):
 pixels=bytearray(w*h*4)
 for row in range(h):pixels[row*w*4:(row+1)*w*4]=scene[((y+row)*W+x)*4:((y+row)*W+x+w)*4]
 png(OUT/(name+'.png'),w,h,pixels)

# Isolate the Hyrule Town water monument from its neighbouring wall/grass.
# The upper silhouette is three separate spouts, not a rectangular map crop.
def foreground(x,y):
 if y<2:return 26-y*2<=x<38+y*2 or 14<=x<19 or 45<=x<50
 if y<6:return 14<=x<19 or 24<=x<40 or 45<=x<50
 if y<11:return 14<=x<22 or 24<=x<40 or 42<=x<50
 if y<16:return 15<=x<24 or 24<=x<40 or 40<=x<49
 if y<19:return 6<=x<58
 if y<36:return True
 if y<40:return 2<=x<62
 return 9<=x<17 or 48<=x<56
pixels=bytearray(64*44*4)
for y in range(44):
 for x in range(64):
  at=((384+y)*W+320+x)*4;color=scene[at:at+4];r,g,b,a=color
  if foreground(x,y) and not(g>r*1.25 and g>b*1.3):pixels[(y*64+x)*4:(y*64+x)*4+4]=color
png(OUT/'minish-fountain.png',64,44,pixels)
# Hyrule Town's noticeboard: retain the whole sign and post, clear grass.
pixels=bytearray(16*20*4)
for y in range(20):
 for x in range(16):
  color=scene[((752+y)*W+464+x)*4:((752+y)*W+465+x)*4];r,g,b,a=color
  if (y<15 or 6<=x<10) and not(g>r*1.15 and g>b*1.2):pixels[(y*16+x)*4:(y*16+x)*4+4]=color
png(OUT/'minish-noticeboard.png',16,20,pixels)
# Read Emerald's original sign metatiles using the already verified extractor.
import runpy
em=runpy.run_path(str(ROOT/'tools/extract_adventure_classics.py'))
scene_em=em['scene'];pixels=bytearray(16*16*4)
for y in range(16):
 for x in range(16):
  color=scene_em[((144+y)*480+128+x)*4:((144+y)*480+129+x)*4];r,g,b,a=color
  if not(g>r*1.1 and g>b*1.05):pixels[(y*16+x)*4:(y*16+x)*4+4]=color
png(OUT/'emerald-map-sign.png',16,16,pixels)
manifest={'source':str(R),'sha256':{name:hashlib.sha256((R/name).read_bytes()).hexdigest()for name in ['maps.pak','gfx.pak','palettes.pak']},'area':'Hyrule Town, area 2, room 0','fountain_crop':[320,384,64,44],'noticeboard_crop':[464,752,16,20],'notes':'Native game pixels, keyed grass and explicit foreground silhouette; no filtering or generated replacement artwork. Emerald sign uses the verified Petalburg extraction.'}
(OUT/'landmarks-provenance.json').write_text(json.dumps(manifest,indent=2))
print('Extracted native fountain, noticeboard and Emerald sign')
