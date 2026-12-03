"""Read local game data for complete, assembled indoor furnishings."""
import runpy,struct,re
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
g=runpy.run_path(str(ROOT/'tools/extract_adventure_classics.py'))
OUT=g['OUT'];png=g['png'];primary,pal,meta,_=g['tileset'](0x3df884,128);secondary,pal2,meta2,_=g['tileset'](0x3dfb6c,8192)
pal[96:208]=pal2[96:208];chips=primary.ljust(512*32,b'\0')+secondary;meta=meta.ljust(512*16,b'\0')+meta2;pixels=bytearray(256*1024*4)
for index in range(1024):
 for layer in range(2):
  for q in range(4):
   v=struct.unpack_from('<H',meta,index*16+(layer*4+q)*2)[0]
   for y in range(8):
    for x in range(8):
     sx=7-x if v&1024 else x;sy=7-y if v&2048 else y;at=(v&1023)*32+sy*4+sx//2
     if at>=len(chips):continue
     c=(chips[at]>>(4*(sx%2)))&15
     if c==0 and layer:continue
     px=index%16*16+q%2*8+x;py=index//16*16+q//2*8+y;pixels[(py*256+px)*4:(py*256+px)*4+4]=bytes(pal[(v>>12)*16+c])
png(OUT/'emerald-interior.png',256,1024,pixels)
rooms={}
for name,offset,mw,mh in [('house1',0x426ca8,10,9),('house2',0x426d7c,11,8),('house3',0x427170,10,8)]:
 scene=bytearray(mw*16*mh*16*4)
 for i,tile in enumerate(struct.unpack_from('<'+'H'*(mw*mh),g['rom'],offset)):
  tile&=1023
  for row in range(16):
   a=((tile//16*16+row)*256+tile%16*16)*4;b=((i//mw*16+row)*mw*16+i%mw*16)*4
   scene[b:b+64]=pixels[a:a+64]
 png(OUT/('emerald-'+name+'.png'),mw*16,mh*16,scene)
 rooms[name]=(scene,mw*16)
def crop_emerald(name,x,y,w,h,rotate=False):
 data=bytearray(w*h*4)
 for row in range(h):data[row*w*4:(row+1)*w*4]=pixels[((y+row)*256+x)*4:((y+row)*256+x+w)*4]
 if rotate:
  turned=bytearray(w*h*4)
  for yy in range(h):
   for xx in range(w):
    at=(xx*h+h-1-yy)*4;turned[at:at+4]=data[(yy*w+xx)*4:(yy*w+xx)*4+4]
  data=turned;w,h=h,w
 png(OUT/('emerald-'+name+'.png'),w,h,data)
crop_emerald('floor',64,544,16,16)
crop_emerald('wall',0,528,16,16)
crop_emerald('rug',80,560,48,32)
crop_emerald('bed',160,592,32,32)
def clean_furniture(data,w,h,floor_colors):
 from collections import deque
 queue=deque([(x,0)for x in range(w)]+[(x,h-1)for x in range(w)]+[(0,y)for y in range(h)]+[(w-1,y)for y in range(h)]);seen=set()
 while queue:
  x,y=queue.popleft()
  if not(0<=x<w and 0<=y<h)or(x,y)in seen:continue
  seen.add((x,y));i=(y*w+x)*4
  if tuple(data[i:i+4])not in floor_colors:continue
  data[i+3]=0;queue.extend([(x-1,y),(x+1,y),(x,y-1),(x,y+1)])
 visible=[(x,y)for y in range(h)for x in range(w)if data[(y*w+x)*4+3]]
 if not visible:return data,w,h
 x0=min(x for x,y in visible);x1=max(x for x,y in visible)+1;y0=min(y for x,y in visible);y1=max(y for x,y in visible)+1;trim=bytearray((x1-x0)*(y1-y0)*4)
 for row in range(y1-y0):trim[row*(x1-x0)*4:(row+1)*(x1-x0)*4]=data[((y0+row)*w+x0)*4:((y0+row)*w+x1)*4]
 return trim,x1-x0,y1-y0

def room_object(name,room,x,y,w,h):
 scene,pitch=rooms[room];data=bytearray(w*h*4)
 for row in range(h):data[row*w*4:(row+1)*w*4]=scene[((y+row)*pitch+x)*4:((y+row)*pitch+x+w)*4]
 if name not in ('floor','wall'):
  floor_colors={tuple(scene[((80+yy)*pitch+32+xx)*4:((80+yy)*pitch+33+xx)*4])for yy in range(16)for xx in range(16)}
  if room=="house2":floor_colors.update({(156,148,16,255),(189,180,49,255),(222,213,82,255)})
  if name=="stove":floor_colors.add(tuple(data[:4]))
  data,w,h=clean_furniture(data,w,h,floor_colors)
 png(OUT/('emerald-'+name+'.png'),w,h,data)
room_object('floor','house2',32,48,16,16)
room_object('wall','house2',48,0,16,32)
room_object('table','house2',80,64,24,32)
room_object('cabinet','house3',96,16,32,24)
room_object('stove','house2',128,16,32,24)
room_object('album','house3',16,16,32,24)
for name,x,y,w,h in [('rug',80,560,48,32),('bed',160,592,32,32)]:
 data=bytearray(w*h*4)
 for row in range(h):data[row*w*4:(row+1)*w*4]=pixels[((y+row)*256+x)*4:((y+row)*256+x+w)*4]
 data,w,h=clean_furniture(data,w,h,{(156,148,16,255),(189,180,49,255),(222,213,82,255)})
 png(OUT/('emerald-'+name+'.png'),w,h,data)
z=runpy.run_path(str(ROOT/'tools/extract_adventure_zelda.py'));GAME=z['GAME'];assets=z['assets'];packed=z['packed'];decomp=z['decomp'];values=z['values'];asset=z['asset']
main=values('kMainTilesets')[3*8:4*8];aux=values('kAuxTilesets')[3*4:4*4];packs=main[:3]+[a or m for a,m in zip(aux,main[3:7])]+main[7:];tiles=[]
for slot,pack in enumerate(packs):
 data=decomp(packed(assets[65],pack))
 for i in range(64):
  tile=[]
  for y in range(8):
   for x in range(8):
    bit=7-x;v=((data[i*24+y*2]>>bit)&1)|(((data[i*24+y*2+1]>>bit)&1)<<1)|(((data[i*24+16+y]>>bit)&1)<<2)
    tile.append(v+8 if slot<=3 and v else v)
  tiles.append(tile)
code=(GAME/'src/dungeon.c').read_text()
def vals(name):
 body=re.search(r'\b'+name+r'\[[^=]*=\s*\{(.*?)\n\};',code,re.S)[1];body=re.sub(r'//[^\n]*','',body)
 return [int(v,0)for v in re.findall(r'0x[0-9a-fA-F]+|\d+',body)]
mainpal=vals('kDungPalinfos')[21*4];words=struct.unpack('<'+'H'*(len(asset('kPalette_DungBgMain'))//2),asset('kPalette_DungBgMain'));pal=[(0,0,0,0)]*128
for bank in range(6):
 for i,c in enumerate(words[(mainpal//2)*90+bank*15:(mainpal//2)*90+bank*15+15]):pal[(bank+2)*16+i+1]=((c&31)*255//31,((c>>5)&31)*255//31,((c>>10)&31)*255//31,255)
pre=asset('kPredefinedTileData')
def furniture(name,offset,w,h,column=False,entries=None):
 entries=entries or struct.unpack_from('<'+'H'*(w*h),pre,offset);pixels=bytearray(w*h*64*4)
 for i,v in enumerate(entries):
  tile=v&1023
  if tile>=len(tiles):continue
  tx,ty=(i//h,i%h)if column else(i%w,i//w)
  for y in range(8):
   for x in range(8):
    c=tiles[tile][(7-y if v&32768 else y)*8+(7-x if v&16384 else x)];px=tx*8+x;py=ty*8+y
    pixels[(py*w*8+px)*4:(py*w*8+px)*4+4]=bytes(pal[((v>>10)&7)*16+c])
 png(OUT/('zelda-'+name+'.png'),w*8,h*8,pixels)
params=vals('kObjectSubtype2Params');params1=vals('kObjectSubtype1Params')
furniture('bed',params[0x28],4,5)
furniture('table',params[0x23],4,3,True)
furniture('decoration',params[0x29],4,4,True)
furniture('wall',params1[1],2,4,True)
furniture('rug',params1[0x33],4,4,True)
furniture('floor',0x30,4,2)
furniture('album',params[0x2a],4,2)
furniture('rug-edge',params1[0x34],1,1)
print('Exported complete Emerald and Zelda interior objects')
