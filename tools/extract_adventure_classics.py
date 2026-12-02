"""Read-only extraction of personal Adventure assets from locally installed classics."""
from pathlib import Path
import struct,zlib,json,hashlib
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'assets/Adventure/Imported';OUT.mkdir(parents=True,exist_ok=True)
def png(path,w,h,pixels):
 def chunk(t,d):return struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d)&0xffffffff)
 raw=b''.join(b'\0'+bytes(pixels[y*w*4:(y+1)*w*4])for y in range(h))
 path.write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(raw))+chunk(b'IEND',b''))
def clear_edge_ground(pixels,w,h,background):
 from collections import deque
 result=bytearray(pixels);seen=set();queue=deque()
 for x in range(w):queue.extend([(x,0),(x,h-1)])
 for y in range(h):queue.extend([(0,y),(w-1,y)])
 while queue:
  x,y=queue.popleft()
  if not(0<=x<w and 0<=y<h)or(x,y)in seen:continue
  seen.add((x,y));i=(y*w+x)*4;color=tuple(pixels[i:i+4])
  if color[3] and not background(x,y,color):continue
  result[i+3]=0;queue.extend([(x-1,y),(x+1,y),(x,y-1),(x,y+1)])
 return result
def lz(rom,p):
 assert rom[p]==16
 size=int.from_bytes(rom[p+1:p+4],'little');p+=4;out=bytearray()
 while len(out)<size:
  bits=rom[p];p+=1
  for bit in range(7,-1,-1):
   if len(out)>=size:break
   if bits&(1<<bit):
    a,b=rom[p:p+2];p+=2;length=(a>>4)+3;distance=((a&15)<<8|b)+1
    for _ in range(length):out.append(out[-distance])
   else:out.append(rom[p]);p+=1
 return out[:size]
romfile=Path('D:/games/recomps/Early Pokemon/roms/Pokemon - Emerald Version (USA, Europe).gba');rom=romfile.read_bytes()
assert rom[0xac:0xb0]==b'BPEE'
# Headers verified against pret/pokeemerald metadata and this exact US ROM.
assert hashlib.sha256(rom).hexdigest()=='a9dec84dfe7f62ab2220bafaef7479da0929d066ece16a6885f6226db19085af'
def tileset(header,meta_size):
 tile,pal,meta=struct.unpack_from('<III',rom,header+4)
 tile-=0x8000000;pal-=0x8000000;meta-=0x8000000
 data=lz(rom,tile)if rom[header]else rom[tile:tile+16384]
 colors=[]
 for c in struct.unpack_from('<256H',rom,pal):colors.append(((c&31)*255//31,((c>>5)&31)*255//31,((c>>10)&31)*255//31,255))
 return data,colors,rom[meta:meta+meta_size],meta
primary,palette,meta,offset=tileset(0x3df704,8192)
secondary,pal2,meta2,_=tileset(0x3df71c,2304)
palette[6*16:13*16]=pal2[6*16:13*16]
chips=primary+secondary
w=256;h=((len(meta)+len(meta2))//16+15)//16*16;pixels=bytearray(w*h*4)
for index in range((len(meta)+len(meta2))//16):
 values=struct.unpack_from('<8H',meta+meta2,index*16)
 for layer in range(2):
  for q in range(4):
   v=values[layer*4+q];tile=v&1023;bank=v>>12
   for y in range(8):
    for x in range(8):
     sx=7-x if v&1024 else x;sy=7-y if v&2048 else y;pos=tile*32+sy*4+sx//2
     if pos>=len(chips):continue
     col=(chips[pos]>>(4*(sx%2)))&15
     if layer and col==0:continue
     px=index%16*16+q%2*8+x;py=index//16*16+q//2*8+y
     pixels[(py*w+px)*4:(py*w+px)*4+4]=bytes(palette[bank*16+col])
png(OUT/'emerald-town.png',w,h,pixels)
scene=bytearray(480*480*4)
for i,tile in enumerate(struct.unpack_from('<900H',rom,0x3dfe1c)):
 tile&=1023
 for y in range(16):
  a=((tile//16*16+y)*w+tile%16*16)*4;b=((i//30*16+y)*480+i%30*16)*4
  scene[b:b+64]=pixels[a:a+64]
png(OUT/'emerald-petalburg.png',480,480,scene)

# Preserve the original map assembly for the tree, not atlas storage order.
tree=bytearray(32*32*4)
for y in range(32):tree[y*32*4:(y+1)*32*4]=scene[y*480*4:y*480*4+32*4]
grass_colors={tuple(pixels[(y*w+x)*4:(y*w+x)*4+4])for y in range(16)for x in range(16,32)}
tree=clear_edge_ground(tree,32,32,lambda x,y,c:c in grass_colors)
assert all(tree[(y*32+x)*4+3]==0 for x,y in [(0,0),(31,0),(0,31),(31,31)])
png(OUT/'emerald-tree.png',32,32,tree)
# Decode Chrono Trigger's already-imported native tileset container.
ctfile=Path('D:/games/recomps/Chrono Trigger (1995)/belthasarproject/ct_assets.dat');data=ctfile.read_bytes();assert data[:4]==b'CTAS'
version,count=struct.unpack_from('<II',data,4);entries={}
for i in range(count):
 typ,key,at,size=struct.unpack_from('<IIII',data,12+i*16);entries[typ,key]=data[at:at+size]
for (typ,key),blob in entries.items():
 if typ!=5:continue
 header=next((v for(t,k),v in entries.items()if t==3 and v[1]==key),None)
 if header is None or (1,header[3])not in entries:continue
 pal=entries[1,header[3]];out=bytearray(256*512*4);metas=blob[768*64+768:768*64+768+512*16]
 for i in range(512):
  for q in range(4):
   chip,base,flags=struct.unpack_from('<HBB',metas,i*16+q*4)
   if chip>=768:continue
   for y in range(8):
    for x in range(8):
     sx=7-x if flags&1 else x;sy=7-y if flags&2 else y;color=blob[chip*64+sy*8+sx]
     if not color:continue
     at=(base+color)*3
     if at+3>len(pal):continue
     px=i%16*16+q%2*8+x;py=i//16*16+q//2*8+y
     out[(py*256+px)*4:(py*256+px)*4+4]=pal[at:at+3]+b'\xff'
 png(OUT/f'chrono-tiles-{key:02d}.png',256,512,out)
 if key==1:
  tree=bytearray(96*112*4)
  for y in range(112):tree[y*96*4:(y+1)*96*4]=out[((352+y)*256+160)*4:((352+y)*256+256)*4]
  def ground(x,y,c):
   r,g,b,a=c
   foliage=g>r*1.02 and g>b*1.4
   trunk=96*.38<=x<=96*.65 and y>=112*.64
   return not foliage and not trunk
  tree=clear_edge_ground(tree,96,112,ground)
  assert all(tree[(y*96+x)*4+3]==0 for x,y in [(0,0),(95,0),(0,111),(95,111)])
  png(OUT/'chrono-tree.png',96,112,tree)
manifest={'sources':[{'path':str(romfile),'sha256':hashlib.sha256(rom).hexdigest(),'metatiles_offset':hex(offset)},{'path':str(ctfile),'sha256':hashlib.sha256(data).hexdigest()}],'notes':'Personal ROM-derived assets. Do not redistribute. Pokémon Emerald town atlas: General + Petalburg. Metadata reference: https://github.com/pret/pokeemerald; all image pixels read from local game data.'}
(OUT/'provenance.json').write_text(json.dumps(manifest,indent=2))
print('Extracted Emerald town atlas and',len(list(OUT.glob('chrono-tiles-*.png'))),'Chrono tilesets')
