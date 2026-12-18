"""Read 360sona GLBs in bind pose. All sampling uses embedded data only."""
import io
import json
import struct
from functools import lru_cache
from pathlib import Path

import numpy as np
from PIL import Image


class Model:
    def __init__(self, path):
        data = Path(path).read_bytes()
        if data[:4] != b'glTF' or struct.unpack_from('<I',data,4)[0] != 2:
            raise ValueError('Expected binary glTF 2')
        size, = struct.unpack_from('<I',data,12)
        doc = json.loads(data[20:20+size])
        buf = memoryview(data)[28+size:]

        def view(i):
            v = doc['bufferViews'][i]
            start = v.get('byteOffset',0)
            if v['buffer'] != 0 or 'byteStride' in v:
                raise ValueError('Expected tightly packed 360sona GLB')
            return buf[start:start+v['byteLength']]

        def read(i):
            a = doc['accessors'][i]
            fmt = {5126:'<f4', 5123:'<u2', 5125:'<u4', 5121:'u1'}[a['componentType']]
            n = {'VEC3':3,'VEC2':2,'SCALAR':1}[a['type']]
            return np.frombuffer(view(a['bufferView']),fmt,count=n*a['count'],
                                 offset=a.get('byteOffset',0)).reshape(-1,n)

        self.parts = {}
        bundled_lenses = []
        for node in doc['nodes']:
            if 'mesh' not in node:
                continue
            mesh = doc['meshes'][node['mesh']]
            name = mesh['name']
            if name.endswith('_uncovered'):
                continue
            for prim in mesh['primitives']:
                mat = doc['materials'][prim['material']]
                # Some close crops are entirely on a blended hair mesh.
                # Keep lens samples separate so they cannot recolour the rims.
                part = name
                if mat.get('alphaMode') == 'BLEND':
                    if name == 'glasses':
                        part = 'lenses'
                    elif name in ('hair','headwear') and any(
                            doc['materials'][p['material']].get('alphaMode') != 'BLEND'
                            for p in mesh['primitives']):
                        part = 'bundled'
                    elif name != 'hair':
                        continue
                a = prim['attributes']
                xyz = read(a['POSITION'])
                uv = read(a['TEXCOORD_0'])
                tris = read(prim['indices']).reshape(-1,3)
                pbr = mat['pbrMetallicRoughness']
                t = doc['textures'][pbr['baseColorTexture']['index']]['source']
                tex = Image.open(io.BytesIO(view(doc['images'][t]['bufferView']))).convert('RGB')
                piece = (xyz,uv,tris,np.asarray(tex))
                if part == 'bundled':
                    # Shared vertex buffers also contain the cap. Inspect
                    # only triangles referenced by this translucent surface.
                    points = xyz[np.unique(tris)]
                    if not len(points):
                        continue
                    lo,hi = points.min(0),points.max(0)
                    if (lo[0]<-.05 and hi[0]>.05 and lo[2]>.06 and
                            1.21<lo[1] and hi[1]<1.37 and hi[1]-lo[1]>.025 and
                            1.25<(lo[1]+hi[1])/2<1.33):
                        bundled_lenses.append(piece)
                else:
                    self.parts.setdefault(part,[]).append(piece)
        if bundled_lenses and 'glasses' not in self.parts:
            self.parts['lenses'] = bundled_lenses
        if 'head' not in self.parts:
            raise ValueError('No avatar head found')

    def vertices(self, name):
        return np.concatenate([piece[0] for piece in self.parts[name]])

    def samples(self, name):
        # Area-weighted samples at triangle interiors ignore unused texture padding.
        cols, weights = [], []
        for xyz,uv,tris,tex in self.parts[name]:
            a,b,c = xyz[tris].transpose(1,0,2)
            area = np.linalg.norm(np.cross(b-a,c-a),axis=1)
            for s in [[1/3]*3,[.7,.15,.15],[.15,.7,.15],[.15,.15,.7]]:
                u,v = np.einsum('j,ijk->ki', s,uv[tris])
                cols.append(tex[(v*len(tex)).astype(int)%len(tex),(u*tex.shape[1]).astype(int)%tex.shape[1]])
                weights.append(area)
        return np.concatenate(cols),np.concatenate(weights)

    def colours(self,name):
        c,w = self.samples(name)
        # A coarse histogram followed by a weighted mean in each dominant cluster.
        result = []
        for _ in range(4):
            if w.sum() < 1e-8:
                break
            keys = (c//32).astype(int) @ [64,8,1]
            peak = np.bincount(keys,weights=w).argmax()
            ref = np.average(c[keys==peak],axis=0,weights=w[keys==peak])
            keep = np.linalg.norm(c-ref,axis=1)<54
            result.append((np.average(c[keep],axis=0,weights=w[keep]).round().astype(int).tolist(),float(w[keep].sum())))
            c,w = c[~keep],w[~keep]
        return result

    @lru_cache(maxsize=24)
    def projection(self, angle, garment=False, trousers=False):
        # Orthographic depth test. Retain the visible component and its texel, not
        # the shaded render. This lets the drawing layer move eyes and add outlines.
        theta = np.radians(angle)
        co,si = np.cos(theta),np.sin(theta)
        n=128
        depth = np.full((n,n),-np.inf)
        ids = np.zeros((n,n),np.uint8)
        rgb = np.zeros((n,n,3),np.uint8)
        yy,xx = np.mgrid[:n,:n]
        names = ('shirt',) if garment else ('head','hair','headwear')
        center = .90 if garment else 1.32
        scale = 250
        if trousers:
            names, center, scale = ("trousers",), .44, 160
        for part,name in enumerate(names,1):
            for pos,uv,faces,tex in self.parts.get(name,[]):
                x,y,z = pos.T
                screen = np.stack([64+scale*(co*x+si*z), 64+scale*(center-y), co*z-si*x],axis=1)
                pts = screen[faces]
                limits = np.clip(np.c_[np.floor(pts.min(1)[:,:2]),np.ceil(pts.max(1)[:,:2])+1],0,n).astype(int)
                for (a,b,c),(l,t,r,h),face in zip(pts,limits,faces):
                    if l>=r or t>=h:
                        continue
                    bx,by,bz=b-a
                    cx,cy,cz=c-a
                    det=bx*cy-cx*by
                    if abs(det)<.001:
                        continue
                    sl=np.s_[t:h,l:r]
                    dx,dy=xx[sl]-a[0],yy[sl]-a[1]
                    m=(dx*cy-dy*cx)/det
                    k=(dy*bx-dx*by)/det
                    d=a[2]+m*bz+k*cz
                    ok=(m>=-1e-5)&(k>=-1e-5)&(m+k<=1.00001)&(d>depth[sl])
                    if not ok.any():
                        continue
                    depth[sl][ok]=d[ok]
                    ids[sl][ok]=part
                    s,p,q=uv[face]
                    u,v=(s+(p-s)*m[ok,None]+(q-s)*k[ok,None]).T
                    rgb[sl][ok]=tex[(v*len(tex)).astype(int)%len(tex),(u*tex.shape[1]).astype(int)%tex.shape[1]]
        return ids,rgb
