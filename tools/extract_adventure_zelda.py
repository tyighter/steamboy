"""Extract Kakariko scenery from the installed Zelda3 asset pack, without changing it."""
from pathlib import Path
import struct,re,zlib,json,hashlib
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'assets/Adventure/Imported';OUT.mkdir(parents=True,exist_ok=True)
GAME=Path('D:/games/recomps/The Legend of Zelda - A Link to the Past [1991]/zelda3')
source=GAME/'zelda3_assets.dat';raw=source.read_bytes();count,keys=struct.unpack_from('<II',raw,80);at=88+count*4+keys;assets=[]
for size in struct.unpack_from('<'+'I'*count,raw,88):
 at=(at+3)&~3;assets.append(raw[at:at+size]);at+=size
header=(GAME/'src/assets.h').read_text();ids={name:int(index)for name,index in re.findall(r'#define (\w+).*?g_asset_ptrs\[(\d+)\]',header)}
def asset(name):return assets[ids[name]]
def packed(data,index):
 n=struct.unpack_from('<H',data,len(data)-2)[0];size=2 if n<8192 else 4;n%=8192
 offset=lambda i:struct.unpack_from('<H'if size==2 else'<I',data,i*size)[0]
 begin=n*size+(offset(index-1)if index else 0);end=n*size+offset(index)if index<n else len(data)-2
 return data[begin:end]
def decomp(data,big=False):
 p=0;out=bytearray()
 while True:
  cmd=data[p];p+=1
  if cmd==255:return out
  if cmd&224==224:length=((cmd&3)<<8|data[p])+1;p+=1;cmd=(cmd<<3)&224
  else:length=(cmd&31)+1;cmd&=224
  if cmd==0:out.extend(data[p:p+length]);p+=length
  elif cmd&128:
   pos=int.from_bytes(data[p:p+2],'big'if big else'little');p+=2
   for i in range(length):out.append(out[pos+i])
  elif not cmd&64:out.extend([data[p]]*length);p+=1
  elif not cmd&32:
   pair=data[p:p+2];p+=2;out.extend((pair*((length+1)//2))[:length])
  else:
   value=data[p];p+=1;out.extend((value+i)&255 for i in range(length))
def png(path,w,h,pixels):
 def chunk(t,d):return struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d)&0xffffffff)
 scan=b''.join(b'\0'+bytes(pixels[y*w*4:(y+1)*w*4])for y in range(h))
 path.write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(scan))+chunk(b'IEND',b''))
code=(GAME/'src/load_gfx.c').read_text()
def values(name):
 body=re.search(r'\b'+name+r'\[[^=]*=\s*\{(.*?)\n\};',code,re.S)[1]
 body=re.sub(r'//[^\n]*','',body)
 return [int(x,0)for x in re.findall(r'-?0x[0-9a-fA-F]+|-?\d+',body)]
main=values('kMainTilesets')[32*8:33*8];aux=values('kAuxTilesets')[35*4:36*4];packs=main[:3]+[a or m for a,m in zip(aux,main[3:7])]+main[7:]
print('Kakariko packs',packs)
tiles=[]
for slot,pack in enumerate(packs):
 data=decomp(packed(assets[65],pack));print('pack',pack,len(data))
 high=slot in [0,3,4,5]
 for i in range(64):
  tile=[]
  for y in range(8):
   for x in range(8):
    bit=7-x;v=((data[i*24+y*2]>>bit)&1)|(((data[i*24+y*2+1]>>bit)&1)<<1)|(((data[i*24+16+y]>>bit)&1)<<2)
    tile.append(v+8 if high and v else v)
  tiles.append(tile)
pal=[(0,0,0,0)]*128
def colors(name,start):
 words=struct.unpack('<'+'H'*(len(asset(name))//2),asset(name))
 return [((c&31)*255//31,((c>>5)&31)*255//31,((c>>10)&31)*255//31,255)for c in words[start:]]
def fill(name,start,dest,rows):
 cols=colors(name,start)
 for row in range(rows):pal[dest+row*16:dest+row*16+7]=cols[row*7:row*7+7]
fill('kPalette_OverworldBgMain',0,33,5)
a,b,c=values('kOwBgPalInfo')[8*3:8*3+3]
fill('kPalette_OverworldBgAux12',max(0,a)*21,41,3);fill('kPalette_OverworldBgAux12',max(0,b)*21,89,3);fill('kPalette_OverworldBgAux3',max(0,c)*7,113,1)
meta=asset('kMap16ToMap8');atlas=bytearray(256*((len(meta)//8+15)//16*16)*4)
for i in range(len(meta)//8):
 entries=struct.unpack_from('<4H',meta,i*8)
 for q,v in enumerate(entries):
  tile=v&1023
  if tile>=len(tiles):continue
  for y in range(8):
   for x in range(8):
    index=tiles[tile][(7-y if v&32768 else y)*8+(7-x if v&16384 else x)];color=pal[((v>>10)&7)*16+index]
    px=i%16*16+q%2*8+x;py=i//16*16+q//2*8+y;atlas[(py*256+px)*4:(py*256+px)*4+4]=bytes(color)
png(OUT/'zelda-kakariko-tiles.png',256,len(atlas)//1024,atlas)
map32={}
for line in (GAME/'assets/map32_to_map16.txt').read_text().splitlines():
 m=re.match(r'\s*(\d+):\s*(\d+),\s*(\d+),\s*(\d+),\s*(\d+)',line)
 if m:map32[int(m[1])]=list(map(int,m.groups()[1:]))
scenes={}
for area in [24,25,32,33]:
 hi=decomp(packed(assets[105],area),True);lo=decomp(packed(assets[106],area),True);print('map',area,len(lo))
 side=int(len(lo)**.5);w=side*32;scene=bytearray(w*w*4)
 for i in range(len(lo)):
  cell=map32.get(lo[i]|hi[i]<<8,[0]*4)
  for q,tile in enumerate(cell):
   for y in range(16):
    a=((tile//16*16+y)*256+tile%16*16)*4;b=(((i//side)*32+q//2*16+y)*w+(i%side)*32+q%2*16)*4
    scene[b:b+64]=atlas[a:a+64]
 png(OUT/f'zelda-kakariko-{area}.png',w,w,scene)
 scenes[area]=scene
def cutout(name,area,x0,y0,w,h,tree=False):
 from collections import deque
 original=scenes[area];pixels=bytearray(w*h*4)
 for y in range(h):pixels[y*w*4:(y+1)*w*4]=original[((y+y0)*512+x0)*4:((y+y0)*512+x0+w)*4]
 corners={tuple(pixels[(y*w+x)*4:(y*w+x)*4+4])for x,y in [(0,0),(w-1,0),(0,h-1),(w-1,h-1)]}
 queue=deque([(x,0)for x in range(w)]+[(x,h-1)for x in range(w)]+[(0,y)for y in range(h)]+[(w-1,y)for y in range(h)]);seen=set()
 while queue:
  x,y=queue.popleft()
  if not(0<=x<w and 0<=y<h)or(x,y)in seen:continue
  seen.add((x,y));i=(y*w+x)*4;r,g,b,a=pixels[i:i+4]
  background=tuple(pixels[i:i+4])in corners if tree else g>r*1.12 and g>b*1.1
  if a and not background:continue
  pixels[i+3]=0;queue.extend([(x-1,y),(x+1,y),(x,y-1),(x,y+1)])
 assert all(pixels[(y*w+x)*4+3]==0 for x,y in [(0,0),(w-1,0),(0,h-1),(w-1,h-1)]),name
 if not tree:
  for yy in range(h):
   for xx in range(w):
    i=(yy*w+xx)*4
    if yy>=78 and not(36<=xx<60):pixels[i+3]=0
    if 8<=xx<w-8 and 58<=yy<76 and pixels[i+3]==0:
     source_at=((y0+yy)*512+x0+xx)*4;r,g,b,a=original[source_at:source_at+4]
     if g>r*1.12 and g>b*1.1:pixels[i:i+4]=bytes((117,105,77,255))
  # Distinguish painted/stone trim from the grass without removing the architecture.
  for i in range(0,len(pixels),4):
   r,g,b,a=pixels[i:i+4]
   if a and g>r*1.03 and g>b*1.12:
    light=(r+g+b)//3;pixels[i:i+3]=bytes((min(255,light+35),min(255,light+17),max(0,light-15)))
 if not tree:
  occupied=[y for y in range(h)if any(pixels[(y*w+x)*4+3]for x in range(w))]
  h=max(occupied)+1;pixels=pixels[:w*h*4]
 png(OUT/(name+'.png'),w,h,pixels)
cutout('zelda-tree',24,352,128,64,80,True)
cutout('zelda-house-0',24,160,304,96,96)
cutout('zelda-house-1',33,80,80,96,96)
cutout('zelda-house-2',33,272,64,96,96)
(OUT/'zelda-provenance.json').write_text(json.dumps({'source':str(source),'sha256':hashlib.sha256(raw).hexdigest(),'format':'Local Zelda3 decoded overworld graphics; Kakariko palette 8, auxiliary tileset 35. Personal assets; not bundled into the executable.'},indent=2))
