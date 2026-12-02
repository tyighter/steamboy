"""Extract complete Emerald exteriors on transparent cells, including the full Mart roof."""
import runpy
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];g=runpy.run_path(str(ROOT/'tools/extract_adventure_classics.py'));OUT=g['OUT'];scene=g['scene'];atlas=g['pixels'];png=g['png']
background=set(g['grass_colors'])
for y in range(288,304):
 for x in range(16,32):background.add(tuple(atlas[(y*256+x)*4:(y*256+x)*4+4]))
for name,x0,y0 in [('center',304,208),('mart',384,144),('house0',144,256),('house1',304,336)]:
 pixels=bytearray(64*64*4)
 for y in range(64):pixels[y*256:(y+1)*256]=scene[((y0+y)*480+x0)*4:((y0+y)*480+x0+64)*4]
 pixels=g['clear_edge_ground'](pixels,64,64,lambda x,y,c:c in background)
 if name=='mart':
  for y in range(8):
   for x in range(64):pixels[(y*64+x)*4+3]=0
 png(OUT/('emerald-building-'+name+'.png'),64,64,pixels)
print('Exported complete transparent Emerald buildings; Mart roof starts at source row 144')
