from collections import defaultdict
from pathlib import Path
import hashlib
import importlib.util
import io
import json
import os
import struct
import subprocess
import sys
import types

from face_presets import TEXTURES

kit = Path(os.environ.get('STEAMBOY_TOTK_KIT', Path(__file__).resolve().parent))
sys.path.insert(0, str(kit/'deps'))
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
import zstandard

game = Path(os.environ.get('STEAMBOY_GAME_ROOT', kit.parents[1]))
# The exporter labels this knitted item as a reflective material. Select the
# material treatment by its stable wardrobe ID so later exports keep it matte.
WOOL_BEANIE = '00000040-fac2-d2c1-ceab-c52358580830'
FITTED_HAIR_HATS = {
    WOOL_BEANIE: 0,
    '00000040-59c6-42f3-c0e0-9e48354107d1': .024,  # Snowquill outfit's pom-pom hat
    '00000040-b346-32e3-cad0-ba084d5309d5': .027,  # Desert Voe outfit's baseball cap
}
FITTED_HAIR_REFERENCE = Path(__file__).with_name('hatted_hair.npz')
SCALP_UV_ORIGIN = np.array([-.23,-.10])
SCALP_UV_SIZE = .46

pkg = types.ModuleType('compression')
pkg.zstd = zstandard.ZstdDecompressor()
sys.modules['compression'] = pkg
sys.modules['compression.zstd'] = pkg.zstd
spec = importlib.util.spec_from_file_location('txtg', game / 'Textures2K_Patcher/txtg.py')
txtg = importlib.util.module_from_spec(spec)
spec.loader.exec_module(txtg)

base = kit/'donor'
out = Path(sys.argv[2]).resolve()
(out/'Model').mkdir(parents=True, exist_ok=True)
(out/'TexToGo').mkdir(exist_ok=True)
def accessor(index):
    a = gltf['accessors'][index]
    v = gltf['bufferViews'][a['bufferView']]
    dtype = np.dtype({5121:'u1',5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']])
    dim = {'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
    return np.ndarray((a['count'],dim), dtype, blob, v.get('byteOffset',0)+a.get('byteOffset',0),
                      (v.get('byteStride',dim*dtype.itemsize),dtype.itemsize))


def load_source(path):
    global gltf, blob, skin, origins, parents, joint_names
    source = Path(path).read_bytes()
    if source[:8] != b'glTF\x02\0\0\0':
        raise ValueError('Expected a Steamboy GLB 2.0 export')
    size = struct.unpack_from('<I', source, 12)[0]
    gltf = json.loads(source[20:20+size])
    blob = memoryview(source)[28+size:]
    skin = gltf['skins'][0]
    origins = np.linalg.inv(accessor(skin['inverseBindMatrices']).reshape(-1,4,4))[:,3,:3]
    parents = {child:i for i,node in enumerate(gltf['nodes']) for child in node.get('children',[])}
    joint_names = [gltf['nodes'][j]['name'] for j in skin['joints']]


load_source(sys.argv[1])

mapping = {'Hips':'Waist','Spine':'Spine_1','Chest':'Spine_2','Neck':'Neck','Head':'Head'}
for side, suffix in [('Left','L'),('Right','R')]:
    parts = {'Shoulder':'Clavicle', 'UpperArm':'Arm_1','LowerArm':'Arm_2','Hand':'Wrist',
             'UpperLeg':'Leg_1','LowerLeg':'Leg_2','Foot':'Ankle','Toes':'Toe'}
    for part,bone in parts.items():
        mapping[side+part] = bone+'_'+suffix
    for digit,finger in zip('ABCDE',('Thumb','Index','Middle','Ring','Little')):
        for i,segment in enumerate(('Proximal','Intermediate','Distal'),1):
            mapping[side+finger+segment] = f'Finger_{digit}_{i}_{suffix}'
    mapping['Special'+side] = mapping['Prop'+side] = 'Wrist_'+suffix


def rotation(angles):
    x,y,z = angles[:3]
    a,b,c = np.cos([x,y,z])
    d,e,f = np.sin([x,y,z])
    return np.array([[c,-f,0],[f,c,0],[0,0,1]]) @ np.array([[b,0,e],[0,1,0],[-e,0,b]]) @ np.array([[1,0,0],[0,a,-d],[0,d,a]])


def skeleton(meta):
    transforms = []
    for b in meta['bones']:
        local = np.eye(4)
        local[:3,:3] = rotation(b['Rotation']) @ np.diag(b['Scale'])
        local[:3,3] = b['Position']
        parent = b['ParentIndex']
        transforms.append(local if parent == -1 else transforms[parent] @ local)
    matrices = meta['MatrixToBoneList'][:meta['NumSmoothMatrices']]
    return {b['Name']: (transforms[i][:3,3],matrices.index(i) if i in matrices else None)
            for i,b in enumerate(meta['bones'])}


def part(name, ids=None):
    m = next((m for m in gltf['meshes'] if m['name']==name), None)
    if m is None:
        return []
    pieces = []
    for p in m['primitives']:
        if ids is not None and p['material'] not in ids:
            continue
        a = p['attributes']
        attrs = [accessor(a[k]) for k in ('POSITION','NORMAL','TEXCOORD_0','JOINTS_0','WEIGHTS_0')]
        pieces.append((p['material'],attrs,accessor(p['indices']).reshape(-1,3)))
    return pieces


def image_for(i):
    tex = gltf['materials'][i]['pbrMetallicRoughness']['baseColorTexture']['index']
    image = gltf['images'][gltf['textures'][tex]['source']]
    view = gltf['bufferViews'][image['bufferView']]
    offset = view.get('byteOffset',0)
    return Image.open(io.BytesIO(blob[offset:offset+view['byteLength']])).convert('RGB')


def game_albedo(image, *, matte_wool=False):
    # GLB base color is sRGB. The native armor textures use a linear UNORM
    # sampler. Convert the texels explicitly and reserve lighting headroom for
    # the highlights baked into the avatar's diffuse texture.
    rgb = np.asarray(image, dtype=np.float32) / 255
    linear = np.where(rgb <= .04045, rgb / 12.92, ((rgb + .055) / 1.055) ** 2.4)
    luma = linear @ np.array([.2126,.7152,.0722],dtype=np.float32)
    # Saturated colors can have a bright channel without being a highlight.
    # Use luminance for the shoulder and keep channel ratios together.
    extra = np.maximum(luma-.30,0)
    compressed = np.minimum(luma,.30) + .32 * (1-np.exp(-extra/.32))
    gain = np.minimum(compressed/np.maximum(luma,1e-6),1) * .88
    peak = linear.max(axis=2)
    gain = np.minimum(gain,.78/np.maximum(peak,1e-6))
    if matte_wool:
        # Keep the yarn's fine color detail and soften the exporter-baked
        # saturation. Actual reflections are disabled by the zero specular map.
        linear = .68 * linear + .32 * luma[:,:,None]
    return Image.fromarray(np.rint(np.clip(linear * gain[:,:,None], 0, 1) * 255).astype(np.uint8))



def atlas(images, replacements=None, *, headwear=False):
    images = list(dict.fromkeys(images))
    tiles = 1 if len(images) <= 1 else 2 if len(images) <= 4 else 4
    if len(images) > 16:
        raise ValueError('This armor part uses more than 16 texture materials.')
    cell = 1024
    gutter = 16
    size = cell * tiles
    result = Image.new('RGB', (size, size))
    rects = {}
    for index, material in enumerate(images):
        source_image = (replacements or {}).get(material)
        settings = gltf['materials'][material] if material >= 0 else {}
        matte_wool = headwear and settings.get('extras', {}).get('item') == WOOL_BEANIE
        image = game_albedo(source_image if source_image is not None else image_for(material),
                            matte_wool=matte_wool)
        image.thumbnail((cell - 2*gutter, cell - 2*gutter), Image.Resampling.LANCZOS)
        x = index % tiles * cell
        y = index // tiles * cell
        pixels = np.asarray(image)
        pixels = np.pad(pixels, ((gutter, cell - gutter - image.height),
                                 (gutter, cell - gutter - image.width), (0, 0)), mode='edge')
        result.paste(Image.fromarray(pixels), (x, y))
        rects[material] = (np.array([(x + gutter)/size, (y + gutter)/size]),
                           np.array([image.width/size, image.height/size]))
    return result, rects



def texture(name, image, template, fmt=0x202):
    w,h = image.size
    head = bytearray((base/template).read_bytes()[:80])
    head[:2] = struct.pack('<H',80)
    struct.pack_into('<HHH',head,8,w,h,1)
    head[14] = max(w,h).bit_length()
    struct.pack_into('<H',head,60,fmt)
    bpb = txtg.FORMATS[fmt][1]
    block_width,block_height = (1,1) if fmt==0xA0A else (4,4)
    struct.pack_into('<I',head,68,0x7f00 if fmt==0xA0A else 0x7f33)
    index, sizes, chunks = bytearray(), bytearray(), []
    compressor = zstandard.ZstdCompressor(level=8)
    geo = types.SimpleNamespace(w=w,h=h,bw=block_width,bh=block_height,bpb=bpb)
    for mip in range(head[14]):
        dim = (max(1,w>>mip),max(1,h>>mip))
        sub = image.resize(dim,Image.Resampling.LANCZOS).convert('RGB')
        if fmt==0xA0A:
            linear = sub.convert('RGBA').tobytes()
        elif fmt in (0x202,0x203,0x302):
            dds = io.BytesIO()
            sub.save(dds,format='DDS',pixel_format='DXT1')
            linear = dds.getvalue()[128:]
        elif fmt==0x606:
            value = image.getpixel((0,0))[0]
            linear = bytes([value,value,0,0,0,0,0,0])*((dim[0]+3)//4)*((dim[1]+3)//4)
        else:
            color = image.getpixel((0,0))
            linear = b''.join(bytes([v,v,0,0,0,0,0,0]) for v in color[:2])*((dim[0]+3)//4)*((dim[1]+3)//4)
        g = txtg.Txtg.geom(geo,*dim)
        assert len(linear)==g['Linear'],(fmt,dim,len(linear),g)
        swizzled = bytearray(g['Gob'])
        txtg.transfer(linear.ljust(g['Gob'],b'\0'),swizzled,g,False)
        # Native uncompressed mips omit unwritten trailing GOB bytes. Since
        # these maps are opaque, their last written alpha byte is nonzero.
        packed = compressor.compress(swizzled.rstrip(b'\0') if fmt==0xA0A else swizzled)
        index += struct.pack('<I',0x01000000 | (mip<<16))
        sizes += struct.pack('<II',len(packed),6)
        chunks.append(packed)
    target = out/'TexToGo'/f'{name}.txtg'
    payload = index+sizes+b''.join(chunks)
    head[28:60] = hashlib.sha256(target.name.encode()+payload).digest()
    target.write_bytes(head+payload)
    txtg.validate(target,w,h,head[14])


def replace_textures(data, source_names, label, image):
    old = source_names[0]
    gear = label in {'Hat', 'Pants', 'Shirt'}
    if gear:
        # The armor system also constructs TexToGo names from the equipped
        # item's dye index. Keep its native bindings and fill every variant.
        assert old.endswith('.0')
        if label=='Hat':
            texture(old,image,'NativeRGBA8-header.bin',0xA0A)
        else:
            texture(old,image,'Armor_001_Hood_Alb.0.txtg')
        folder = out/'TexToGo'
        payload = (folder/f'{old}.txtg').read_bytes()
        for dye in range(1,16):
            target = folder/f'{old[:-1]}{dye}.txtg'
            variant_data = bytearray(payload)
            variant_data[28:60] = hashlib.sha256(target.name.encode()+payload[80:]).digest()
            target.write_bytes(variant_data)
        for name in source_names[1:]:
            if name.endswith('_Emc'):
                # The long-sleeve donor has an emissive sampler, even on
                # materials where the visible shirt should never emit light.
                texture(name,Image.new('RGB',(16,16)),
                        'Armor_1071_Upper_Emc.txtg',0x302)
            elif name.endswith(('_Nrm','_Spm')):
                color = (128,128,255) if name.endswith('_Nrm') else (0,0,0)
                texture(name,Image.new('RGB',(16,16),color),'Armor_001_Hood_Alb.0.txtg',0x707)
        return

    suffix = ('_'+label).encode()
    variant_suffix = old[-2:] if old.endswith('.0') else ''
    length = len(old) - len(variant_suffix)
    new_name = (b'SteamBoy'+suffix).ljust(length,b'_')[:length].decode() + variant_suffix
    replace_string(data,old,new_name)
    texture(new_name,image,'Armor_001_Hood_Alb.0.txtg')
    for old in source_names[1:]:
        kind = old.rsplit('_',1)[-1]
        if not old.startswith(('Link_Head_', 'Link_RaulSkin_', 'Armor_001_Hood_', 'Armor_1043_','Armor_999_Hair_')):
            continue
        if old.endswith(('Gn5','Emc')):
            continue
        # Same original normal/spec names can be repeated across outfit shaders.
        seed = hashlib.sha256(f'{label}/{old}'.encode()).hexdigest()[:5]
        new = f'SB_{kind}_{seed}'.ljust(len(old),'_')[:len(old)]
        if old.encode()+b'\0' not in data:
            continue
        replace_string(data,old,new)
        if old == 'Link_Head_Red_Alb':
            # The stock head's cold-blush texture is predominantly white.
            # Black marks the area to tint, so the old black fallback tinted
            # the entire avatar. White keeps this layer neutral.
            texture(new,Image.new('RGB',(16,16),(255,255,255)),
                    'Link_Head_Red_Alb.txtg',0x606)
        elif old == 'Link_Head_AO':
            texture(new,Image.new('RGB',(16,16),(255,0,0)),
                    'Link_Head_AO.txtg',0x707)
        else:
            rg = kind=='Nrm' or old.startswith('Armor_')
            value = (128,128,255) if kind=='Nrm' else (0,0,0)
            texture(new,Image.new('RGB',(16,16),value),'Armor_001_Hood_Alb.0.txtg',0x707 if rg else 0x606)


def replace_string(data,old,new):
    old,new = old.encode()+b'\0',new.encode()+b'\0'
    assert len(old)==len(new) and old in data
    data[:] = data.replace(old,new)


def transform_fit(meta, target_skeleton=None):
    sk = skeleton(meta)
    target_skeleton = target_skeleton or sk
    scale = 1.23
    offsets,palette = [],[]
    for i,j in enumerate(skin['joints']):
        k=j
        while gltf['nodes'][k]['name'] not in mapping:
            k=parents[k]
        name=mapping[gltf['nodes'][k]['name']]
        if name not in target_skeleton:
            name='Head'
        origin=origins[skin['joints'].index(k)]
        offsets.append(target_skeleton[name][0] - origin*scale)
        # The Archaic Tunic stops the right arm rig at the shoulder.
        # Resolve an unavailable forearm or wrist through its own ancestors.
        bone = sk.get(name, (None, None))[1]
        candidate = k
        while bone is None and candidate in parents:
            candidate = parents[candidate]
            target = mapping.get(gltf['nodes'][candidate]['name'])
            bone = sk.get(target, (None, None))[1]
        palette.append(bone if bone is not None else 0)
    return scale,np.asarray(offsets),np.asarray(palette,dtype=int),sk


def geometry(pieces, fit, rects, cut=None, head=False):
    scale,offsets,palette,sk = fit
    results, faces = [], []
    cursor=0
    for material,(p,n,uv,j,w),ind in pieces:
        if cut is not None:
            ind=ind[cut(p[ind].mean(axis=1))]
        if not len(ind):
            continue
        ids, rev = np.unique(ind,return_inverse=True)
        pos,normal,coords,joints,weights = p[ids],n[ids],uv[ids],j[ids],w[ids]
        weights=weights/weights.sum(axis=1,keepdims=True)
        if head:
            target, matrix = sk['Head']
            pos=(pos-origins[joint_names.index('Head')])*scale+target
            joints=np.full_like(joints,matrix if matrix is not None else 0)
            weights=np.tile([1,0,0,0],(len(pos),1))
        else:
            pos=pos*scale+(offsets[joints]*weights[:,:,None]).sum(axis=1)
            joints=palette[joints]
        offset,width=rects[material]
        coords=offset+np.clip(coords,0,1)*width
        results.append(np.hstack((pos,normal,coords,joints,weights)))
        faces.append(rev.reshape(-1,3)+cursor)
        cursor+=len(ids)
    vertices=np.vstack(results)
    indices=np.vstack(faces)
    # Collapse exact duplicate vertices before fitting into the retail buffer.
    _,first,remap=np.unique(np.round(vertices,5),axis=0,return_index=True,return_inverse=True)
    return vertices[first],remap[indices]


def shape_map(meta):
    return {s['Name']:s for s in meta['shapes']}


def set_geometry(data, shape, geom=None, original_uv=False):
    if geom is None and not original_uv:
        for mesh in shape['Meshes']:
            size=2 if '16' in mesh['Format'] else 4
            n=mesh['IndexCount']*size
            data[mesh['Offset']:mesh['Offset']+n]=bytes(n)
        return
    if original_uv:
        for attr in shape['Attributes']:
            if attr['Name']!='_u0':
                continue
            b=shape['Buffers'][attr['BufferIndex']]
            uv=np.ndarray((shape['VertexCount'],2),dtype='<u2',buffer=data,
                          offset=b['Offset']+attr['Offset'],strides=(b['Stride'],2))
            uv[:]=(uv*0.49).astype(np.uint16)+128
        return
    v,idx=geom
    capacity=shape['VertexCount']
    tri_cap=min(m['IndexCount']//3 for m in shape['Meshes'])
    if len(v)>capacity or len(idx)>tri_cap:
        # Weld near-identical corners to a common position while retaining all triangles.
        _,ids,remap=np.unique(np.round(v[:,:3],3),axis=0,return_index=True,return_inverse=True)
        if len(ids)<=capacity:
            v=v[ids]
            idx=remap[idx]
    # Some glasses and accessories exceed the smallest LOD's index budget.
    # Collapse short edges first, removing triangles only when their vertices coincide.
    if len(v)>capacity or len(idx)>tri_cap:
        faces = idx.reshape(-1,3)
        for _ in range(48):
            faces = faces[(faces[:,0]!=faces[:,1]) & (faces[:,1]!=faces[:,2]) & (faces[:,0]!=faces[:,2])]
            ids, rev = np.unique(faces, return_inverse=True)
            if not len(ids):
                break
            v, faces = v[ids], rev.reshape(-1,3)
            if len(v)<=capacity and len(faces)<=tri_cap:
                idx = faces
                break
            edges = np.unique(np.sort(faces[:,[[0,1],[1,2],[2,0]]].reshape(-1,2), axis=1), axis=0)
            lengths = np.linalg.norm(v[edges[:,0],:3]-v[edges[:,1],:3], axis=1)
            remap = np.arange(len(v))
            used = set()
            budget = max(1, min(len(v)//10, max(len(v)-capacity, (len(faces)-tri_cap+1)//2)))
            for i in np.argsort(lengths):
                a,b = edges[i]
                if a in used or b in used:
                    continue
                used.update((a,b))
                remap[b] = a
                v[a,:3] = (v[a,:3]+v[b,:3])*.5
                budget -= 1
                if not budget:
                    break
            faces = remap[faces]
        else:
            raise ValueError(f"Cannot fit {shape['Name']} into this game's model.")
    assert len(v)<=capacity and len(idx)<=tri_cap,(shape['Name'],len(v),capacity,len(idx),tri_cap)
    assert np.isfinite(v).all() and idx.max()<len(v)
    # Shape joints can collapse to the same Link bone. Merge them before
    # choosing the strongest weights, especially for the three-weight pants.
    raw_joints = v[:,8:12].astype(np.uint8)
    raw_weights = v[:,12:16]
    influences = np.zeros((len(v), int(raw_joints.max())+1), dtype=np.float32)
    np.add.at(influences, (np.arange(len(v))[:,None], raw_joints), raw_weights)
    count = min(4,shape['VertexSkinCount'])
    joints = np.argsort(-influences,axis=1)[:,:count].astype('u1')
    weights = np.take_along_axis(influences,joints,axis=1)
    weights = weights/weights.sum(axis=1,keepdims=True)
    w8=np.floor(weights*255).astype('u1')
    w8[:,0]+=255-w8.sum(axis=1).astype('u1')
    for a in shape['Attributes']:
        b=shape['Buffers'][a['BufferIndex']]
        key,fmt=a['Name'],a['Format']
        if key=='_p0':
            values = v[:, :3]
            if '16_16_16_16' in fmt:
                donor_positions = np.ndarray((capacity,4),dtype='<f2',buffer=data,
                    offset=b['Offset']+a['Offset'],strides=(b['Stride'],2))
                extra = float(np.median(donor_positions[:,3]))
                values = np.column_stack((values,np.full(len(v),extra)))
            values=values.astype('<f2' if '16' in fmt else '<f4')
        elif key=='_n0':
            nor=np.clip(v[:,3:6],-1,1)
            nor=(np.rint(nor*511).astype(np.int32)&1023).astype(np.uint32)
            values=(nor[:,0]|(nor[:,1]<<10)|(nor[:,2]<<20)).astype('<u4')[:,None]
        elif key=='_t0':
            nor=v[:,3:6]
            axis=np.tile([0.,1.,0.],(len(v),1))
            axis[np.abs(nor[:,1])>0.85]=[1,0,0]
            tangent=np.cross(axis,nor)
            tangent/=np.maximum(np.linalg.norm(tangent,axis=1,keepdims=True),1e-6)
            values=np.column_stack((np.rint(tangent*127),np.full(len(v),127))).astype('i1')
        elif key.startswith('_u'):
            uv=v[:,6:8]
            values=uv.astype('<f2') if 'Single' in fmt else np.rint(uv*65535).astype('<u2')
        elif key in ('_i0','_w0','_i1','_w1'):
            values=np.zeros((len(v),4 if '8_8_8_8' in fmt else 2 if '8_8' in fmt else 1),dtype='u1')
            src=joints if key=='_i0' else w8 if key=='_w0' else None
            if src is not None:
                values[:,:min(src.shape[1],values.shape[1])]=src[:,:values.shape[1]]
        elif key=='_c0':
            values=np.full((len(v),4),255,dtype='u1')
        else:
            continue
        dest=np.ndarray(values.shape,dtype=values.dtype,buffer=data,offset=b['Offset']+a['Offset'],
                        strides=(b['Stride'],values.dtype.itemsize))
        dest[:]=values
    for m in shape['Meshes']:
        dtype='<u2' if '16' in m['Format'] else '<u4'
        dest=np.ndarray((m['IndexCount'],),dtype=dtype,buffer=data,offset=m['Offset'])
        assert m['FirstVertex']==0
        dest[:]=0
        dest[:idx.size]=idx.ravel()
    print(shape['Name'],len(v),len(idx),flush=True)


def open_model(name):
    src=base/f'{name}.bfres.mc'
    data=bytearray(Path(str(src)+'.decoded').read_bytes())
    meta=json.loads(Path(str(src)+'.json').read_bytes())
    return src,data,meta


def save_model(src,data,output_name=None):
    p=out.parent/(src.name+'.edited')
    p.write_bytes(data)
    subprocess.run(['dotnet',str(kit/'converter/converter.dll'),'pack',str(src),str(p),str(out/'Model'/(output_name or src.name))],check=True)


def variant(model, label, selected, tiles, hero_skeleton=None, *, project=None, replacements=None,
            keep=(), stock_texture_prefixes=()):
    src,data,meta=open_model(model)
    original_project = model.split('.')[0]
    if project:
        assert len(project) == len(original_project)
        data[:] = data.replace(original_project.encode(), project.encode())
        for suffix in stock_texture_prefixes:
            data[:] = data.replace(f'{project}{suffix}'.encode(), f'{original_project}{suffix}'.encode())
    if tiles:
        picture,rects=atlas(tiles,replacements,headwear=label=='Hat')
    fit=transform_fit(meta,hero_skeleton)
    bindings = set()
    for s in meta['shapes']:
        if s['Name'].startswith(keep):
            continue
        match=next((key for key in selected if s['Name'].startswith(key)),None)
        if match is None:
            set_geometry(data,s)
            continue
        pieces,head,*texture_label=selected[match]
        if not pieces:
            set_geometry(data,s)
            continue
        set_geometry(data,s,geometry(pieces,fit,rects,head=head))
        names = [name.replace(original_project, project) for name in s['Textures']] if project else s['Textures']
        binding = (tuple(names), texture_label[0] if texture_label else label)
        if binding not in bindings:
            replace_textures(data,names,binding[1],picture)
            bindings.add(binding)
    save_model(src,data,src.name.replace(original_project,project) if project else None)


def adjust_shirt_clearance(shirt):
    vertices, _ = shirt
    x, y, z = vertices[:, :3].T
    # Give the shirt room over Link's chest while keeping the cuff and neck opening fitted.
    side = np.clip((.38 - np.abs(x)) / .17, 0, 1)
    neckline = np.clip((1.43 - y) / .055, 0, 1)
    amount = side * neckline
    x *= 1 + .15 * amount
    z *= 1 + .20 * amount


def fit_covered_skin(data, shape, sleeve_ends, bones):
    attribute = next(a for a in shape['Attributes'] if a['Name'] == '_p0')
    buffer = shape['Buffers'][attribute['BufferIndex']]
    assert attribute['Format'] == 'Format_16_16_16_16_Single'
    encoded = np.ndarray((shape['VertexCount'], 4), dtype='<f2', buffer=data,
                         offset=buffer['Offset'] + attribute['Offset'],
                         strides=(buffer['Stride'], 2))
    positions = encoded[:, :3].astype(np.float32)
    x, y, z = positions.T
    # Keep the neckline and hands on the donor fit.
    side = np.clip((.38 - np.abs(x)) / .12, 0, 1)
    neck = np.clip((1.448 - y) / .08, 0, 1)
    amount = side * neck
    x *= 1 - .21 * amount
    z *= 1 - .39 * amount
    assert (amount > 0).any()
    for side,cuff in sleeve_ends.items():
        arm = 'L' if side>0 else 'R'
        elbow,wrist = (bones[f'{name}_{arm}'][0] for name in ('Arm_2','Wrist'))
        distance = side*x
        covered = np.clip((distance-abs(elbow[0]))/.075,0,1)*np.clip((cuff-distance)/.023,0,1)
        along = np.clip((x-elbow[0])/(wrist[0]-elbow[0]),0,1)
        axis = elbow[1:]+along[:,None]*(wrist[1:]-elbow[1:])
        # Keep exposed donor forearms inside the long jacket sleeves, tapering
        # the clearance back to the original wrist just past each cuff.
        positions[:,1:] += .82*covered[:,None]*(axis-positions[:,1:])
    encoded[:, :3] = positions
    print('Archaic Tunic torso clearance:', int((amount > .1).sum()), 'skin vertices')



def repair_scalp(pieces, expression=None):
    """Use the face's own forehead color to repair the baked rear UV charts."""
    charts = []
    samples = []
    for material, (positions, _, uv, _, _), triangles in pieces:
        pixels = np.asarray(image_for(material))
        h,w = pixels.shape[:2]
        shade = np.zeros((h,w),dtype=np.float32)
        seen = np.zeros((h,w),dtype=bool)
        feature = np.zeros((h,w),dtype=bool)
        skin_surface = np.zeros((h,w),dtype=bool)
        for triangle in triangles:
            coords = uv[triangle] * [w,h] - .5
            p0,p1,p2 = coords
            edges = np.column_stack((p1-p0,p2-p0))
            if abs(np.linalg.det(edges)) < 1e-8:
                continue
            x0,y0 = np.maximum(np.floor(coords.min(axis=0)).astype(int),0)
            x1,y1 = np.minimum(np.ceil(coords.max(axis=0)).astype(int),[w-1,h-1])
            yy,xx = np.mgrid[y0:y1+1,x0:x1+1]
            st = np.stack((xx-p0[0],yy-p0[1]),axis=-1) @ np.linalg.inv(edges).T
            bary = np.stack((1-st.sum(axis=-1),st[...,0],st[...,1]),axis=-1)
            inside = bary.min(axis=-1) >= -.0001
            y,x = yy[inside],xx[inside]
            pos = bary[inside] @ positions[triangle]
            px,py,pz = pos.T
            face_colors = pixels[y,x].astype(np.int16)
            color_r,color_g,color_b = face_colors.T
            jaw = (py<1.305)&(pz>.025)
            # The beard is in the head diffuse texture. Protect the whole jaw
            # chart wherever a surface point could contribute beard pixels.
            beard_color = jaw & (color_r<156)
            is_detail = beard_color | ((py<1.392)&(pz>.077)&(np.max(face_colors,axis=1)<151))
            feature[y,x] |= is_detail
            surface_skin = ((color_r>=147)&(color_g>=100)&(color_b>=72)
                            &(color_r-color_g>9)&(color_g-color_b>6))
            # Preserve naturally bright features inside the eye region.
            eyes = (py>1.278)&(py<1.366)&(np.abs(px)<.10)&(pz>.088)
            uncovered_skin = ((py>1.366) | ((np.abs(px)>.091)&(py>1.295))) & (color_r>142)
            skin_surface[y,x] |= (surface_skin | uncovered_skin) & ~eyes & ~is_detail
            amount = np.clip((.075-pz)/.085,0,1)
            crown = np.clip((py-1.374)/.053,0,1)*np.clip((.17-pz)/.060,0,1)
            amount = np.maximum(amount,crown)
            amount *= ~is_detail
            amount = amount**2 * (3-2*amount)
            shade[y,x] = np.where(seen[y,x],np.minimum(shade[y,x],amount),amount)
            seen[y,x] = True
            forehead = (py>1.35) & (py<1.415) & (pz>.068) & (np.abs(px)<.085)
            if np.any(forehead):
                samples.append(pixels[y[forehead],x[forehead]])
        charts.append((material,pixels,shade,seen,feature,skin_surface))
    if not samples:
        raise ValueError('Could not sample the front of the avatar head')
    colors=np.concatenate(samples)
    r,g,b = colors.astype(np.int16).T
    valid=(r>130)&(r<250)&(g>85)&(r-g>10)&(g-b>6)
    if np.count_nonzero(valid) < .30*len(colors):
        # Very light or dark exports can fall outside the mid-tone range.
        # Sample the bright part of the forehead, clear of brows and shadows.
        luma = colors @ np.array([.23,.67,.10])
        low,high = np.quantile(luma,[.60,.90])
        valid = (luma >= low)&(luma <= high)
    forehead=np.median(colors[valid],axis=0)
    # Use the export's sampled color with a little less warmth in the
    # replacement scalp so it sits naturally with the in-game lighting.
    neutral = forehead.mean()
    tone = neutral + .76*(forehead-neutral)
    result={}
    for material,pixels,shade,seen,feature,skin_surface in charts:
        # Match the skin around the seam to the same sample used on the scalp.
        # Preserve the texture's softer shading and leave dark beard pixels.
        values = pixels.astype(np.float32)
        luminance = (values-forehead) @ np.array([.23,.67,.10])
        detail = np.clip(luminance,-20,13) * .32
        harmonized = np.clip(tone+detail[:,:,None],0,255)
        values[skin_surface] = harmonized[skin_surface]
        expanded = Image.fromarray(np.rint(shade*255).astype(np.uint8))
        expanded = np.asarray(expanded.filter(ImageFilter.MaxFilter(7))) / 255
        weight = np.where(seen,np.where(feature,0,shade),expanded)[:,:,None]
        repaired = values*(1-weight)+tone*weight
        if expression in ('overheated','shivering'):
            tint_temperature_face(repaired,tone,expression)
        result[material]=Image.fromarray(np.rint(np.clip(repaired,0,255)).astype(np.uint8))
    print('Sampled avatar skin RGB:',np.rint(tone).astype(int))
    return result,tone


def tint_temperature_face(face, skin_tone, expression):
    # 360sona bakes both halves against the same face template. Locate the tint
    # on that template and fade it out on the beard, eyes and other features.
    height,width = face.shape[:2]
    u,v = np.meshgrid((np.arange(width)+.5)/width,(np.arange(height)+.5)/height)
    skin_distance = np.linalg.norm(face-skin_tone,axis=2)
    skin = np.clip((55-skin_distance)/33,0,1)
    cheeks = np.exp(-((np.abs(u-.5)-.225)/.092)**2-((v-.678)/.053)**2)
    if expression == 'overheated':
        flush = np.exp(-((u-.5)/.34)**2-((v-.62)/.195)**2)
        amount = .55*flush + .45*cheeks
        tint = np.array([24,-49,-39])
    else:
        amount = cheeks
        tint = np.array([24,-49,-32])
    face += (skin*amount)[:,:,None]*tint


def scalp_parts(head_pieces, head_origin, scalp_material):
    face,scalp = [],[]
    for material,attrs,faces in head_pieces:
        corners = attrs[0][faces]-head_origin
        center = corners.mean(axis=1)
        beard = np.any((corners[:,:,1]<.114)&(corners[:,:,2]>.041),axis=1)
        rear = ((center[:,2]<.072) | (center[:,1]>.234)) & ~beard
        face.append((material,attrs,faces[~rear]))
        scalp_attrs = list(attrs)
        coords = (attrs[0]-head_origin)[:,[2,1]]
        scalp_attrs[2] = (coords-SCALP_UV_ORIGIN)/SCALP_UV_SIZE
        scalp.append((scalp_material,scalp_attrs,faces[rear]))
    return face,scalp


def scalp_geometry(head_pieces, fit, rects):
    """Give rear scalp triangles their own unshared texel region."""
    head_origin = origins[joint_names.index('Head')]
    face,scalp = scalp_parts(head_pieces,head_origin,-1)
    verts,faces=geometry(face+scalp,fit,rects,head=True)
    # Smooth coincident vertices across the new UV seam while keeping the
    # original corner normals where the GLB intentionally separates a fold.
    _,groups=np.unique(np.round(verts[:,:3],5),axis=0,return_inverse=True)
    sums=np.zeros((groups.max()+1,3))
    np.add.at(sums,groups,verts[:,3:6])
    average=sums[groups]
    length=np.linalg.norm(average,axis=1,keepdims=True)
    normalized=average/np.maximum(length,1e-6)
    compatible=np.einsum('ij,ij->i',normalized,verts[:,3:6])>.65
    verts[compatible,3:6]=normalized[compatible]
    print(f'Isolated {sum(len(tris) for _,_,tris in scalp)} rear scalp triangles.')
    return verts,faces


def scalp_triangles(face, uv):
    vertices,faces = face
    offset,size = uv[-1]
    corners = vertices[faces,6:8]
    return np.all((corners >= offset-1e-6)&(corners <= offset+size+1e-6),axis=(1,2))


def scalp_join_vertices(face, uv):
    # Hat models rebuild the scalp from the GLB. Keep the corresponding edge
    # of the player head in the same rest position and on the same rigid bone.
    vertices,faces = face
    rear = scalp_triangles(face,uv)
    _,groups = np.unique(np.round(vertices[:,:3],5),axis=0,return_inverse=True)
    shared = np.intersect1d(groups[faces[rear]],groups[faces[~rear]])
    return np.isin(groups,shared)


def separate_scalp_mesh(face, uv):
    vertices,faces = face
    rear = scalp_triangles(face,uv)

    def select(triangles):
        used,remap = np.unique(triangles,return_inverse=True)
        return vertices[used],remap.reshape(-1,3)

    return select(faces[~rear]),select(faces[rear])


def fit_face_motion(face, fit):
    vertices,_ = face
    bones = fit[3]
    origin = bones['Head'][0]
    x,y,z = (vertices[:,:3]-origin).T
    width = np.max(np.abs(x))
    horizontal = np.abs(x) / width
    vertical = (y-y.min()) / np.ptp(y)
    front = np.clip((z / z.max() - .30) / .45,0,1)
    side = x >= 0

    def patch(cx, cy, sx, sy):
        return front*np.exp(-((horizontal-cx)/sx)**2-((vertical-cy)/sy)**2)

    def paired(name):
        return np.where(side,bones[name.format(side='L')][1],bones[name.format(side='R')][1])

    # The 360sona face paints these features onto one surface. Limit each bone
    # to its painted region so blinking does not drag the brows or glasses.
    chin = .78 * front * np.clip((.22-vertical)/.18,0,1)
    candidates = [
        (np.full(len(x),bones['Chin'][1]), chin),
        (np.full(len(x),bones['Lip_D'][1]), .56*patch(0,.155,.21,.044)),
        (np.full(len(x),bones['Lip_U'][1]), .50*patch(0,.188,.21,.044)),
        (paired('Lip_D_{side}_1'), .50*patch(.23,.157,.17,.047)),
        (paired('Lip_U_{side}_2'), .56*patch(.25,.191,.16,.044)),
        (paired('Cheek_D_{side}'), .29*patch(.50,.25,.26,.10)),
        (paired('Cheek_U_{side}'), .35*patch(.46,.345,.25,.077)),
        (paired('Eyelid_D_{side}'), .76*patch(.40,.386,.20,.045)),
        (paired('Eyelid_U_{side}'), .87*patch(.40,.453,.20,.056)),
        (paired('Eye_In_{side}'), .35*patch(.24,.421,.105,.061)),
        (paired('Eye_Out_{side}'), .42*patch(.55,.423,.115,.061)),
        (paired('Eyebrow_In_{side}'), .75*patch(.23,.51,.13,.057)),
        (paired('Eyebrow_Mid_{side}'), .78*patch(.41,.536,.14,.058)),
        (paired('Eyebrow_Out_{side}'), .69*patch(.57,.534,.15,.055)),
    ]
    palettes,scores = (np.column_stack(group) for group in zip(*candidates))
    strongest = np.argsort(-scores,axis=1)[:,:3]
    motion = np.take_along_axis(scores,strongest,axis=1)
    motion[motion < .015] = 0
    motion *= .94 / np.maximum(motion.sum(axis=1,keepdims=True),.94)
    vertices[:,8:12] = np.column_stack((np.full(len(x),bones['Head'][1]),
                                        np.take_along_axis(palettes,strongest,axis=1)))
    vertices[:,12:16] = np.column_stack((1-motion.sum(axis=1),motion))
    print('Face: weighted eyelids, brows, cheeks, lips and jaw to Link’s facial rig.')


def add_neck(face, fit, rects):
    vertices,faces = face
    bones=fit[3]
    x,y,z=bones['Neck'][0]
    # The avatar head ends above the naked/armored Link neck opening.
    # Span that join and taper into the head rather than stretching the face.
    rings=[(-.045,.066,.059,0),(.015,.067,.060,0),(.078,.070,.069,.28),
           (.122,.078,.081,.75)]
    segments=16
    angles=np.arange(segments)*2*np.pi/segments
    uv_offset,uv_size=rects[-1]
    rows=[]
    neck_faces=[]
    for r,(height,wide,deep,head_weight) in enumerate(rings):
        px=np.cos(angles)
        pz=np.sin(angles)
        for i in range(segments):
            rows.append([x+wide*px[i],y+height,z+deep*pz[i],px[i],0,pz[i],
                         *(uv_offset+.02*uv_size),bones['Neck'][1],bones['Head'][1],0,0,
                         1-head_weight,head_weight,0,0])
            if r:
                a=(r-1)*segments+i
                b=(r-1)*segments+(i+1)%segments
                c=a+segments
                d=b+segments
                neck_faces.extend(((a,c,b),(b,c,d)))
    return np.vstack((vertices,rows)),np.vstack((faces,np.array(neck_faces)+len(vertices)))



def fit_wind_cuffs(shirt):
    """Transfer Wind Tunic cuff placement to long-sleeved Steamboy exports."""
    name='Armor_205.Armor_205_RaulSkin_Upper.bfres.mc'
    metadata=json.loads((base/(name+'.json')).read_bytes())
    template=shape_map(metadata)['Belt_A_Metal_205__Mt_Upper_205']
    blob=(base/(name+'.decoded')).read_bytes()
    attr=next(a for a in template['Attributes'] if a['Name']=='_p0')
    buf=template['Buffers'][attr['BufferIndex']]
    donor=np.ndarray((template['VertexCount'],4),dtype='<f2',buffer=blob,
                    offset=buf['Offset']+attr['Offset'],strides=(buf['Stride'],2)).astype(np.float32)
    verts=shirt[0]
    sleeve_ends={}
    for side in (-1,1):
        x=side*verts[:,0]
        cuff_end=x.max()
        # Keep the original length of short sleeves on later exports.
        if cuff_end<.55:
            continue
        reach=(x>.46)
        t=np.clip((x[reach]-.46)/(cuff_end-.46),0,1)
        reference_end=(side*donor[:,0]).max()
        ref_cuff=donor[side*donor[:,0]>reference_end-.018,1:3]
        old_cuff=verts[x>cuff_end-.018,1:3]
        old_mid=(old_cuff.min(axis=0)+old_cuff.max(axis=0))*.5
        ref_mid=(ref_cuff.min(axis=0)+ref_cuff.max(axis=0))*.5
        target_span=np.ptp(ref_cuff,axis=0)
        scale=np.clip(target_span/np.maximum(np.ptp(old_cuff,axis=0),.025),.75,1.30)
        blend=t[:,None]**2
        verts[reach,1:3]+=blend*((verts[reach,1:3]-old_mid)*(scale-1)+ref_mid-old_mid)
        verts[reach,0]+=side*t*(reference_end-cuff_end)
        sleeve_ends[side] = reference_end
        print(f'Wind Tunic cuff {side:+d}: {cuff_end:.3f} -> {reference_end:.3f}')
    return sleeve_ends



def match_body_skin(target):
    import texture2ddecoder

    original_name = 'Link_RaulSkin_Alb'
    original_file = original_name + '.txtg'
    original = txtg.Txtg(base/original_file)
    original.bpb = 16
    layout = original.geom(original.w,original.h)
    astc = bytes(txtg.deswizzle(original.frame(0),layout))
    assert len(astc) == 16*((original.w+3)//4)*((original.h+3)//4)
    rgba = texture2ddecoder.decode_astc(astc,original.w,original.h,4,4)
    pixels = np.asarray(Image.frombytes('RGBA',(original.w,original.h),rgba,'raw','BGRA').convert('RGB')).astype(float)
    red,green,blue = np.moveaxis(pixels,-1,0)
    is_skin = (red > 105) & (red > green+12) & (green > blue+8)
    # Preserve the coverage and shading of the original body texture while
    # using the same albedo conversion as the face. Preserve the underwear.
    original_pixels = pixels
    source_tone = np.median(original_pixels[is_skin],axis=0)
    center = np.asarray(game_albedo(Image.new('RGB',(1,1),tuple(np.rint(target).astype(int)))))[0,0]
    delta = (original_pixels - source_tone) * .52
    tinted = np.clip(center + delta,0,255)
    mask = Image.fromarray(is_skin.astype(np.uint8)*255).filter(ImageFilter.GaussianBlur(.65))
    blend = np.asarray(mask,dtype=np.float32)[:,:,None]/255
    native = np.rint(original_pixels*(1-blend)+tinted*blend).astype(np.uint8)
    texture(original_name,Image.fromarray(native),original_file)

    # The separate Zonai arm shares the body albedo. Give it a private,
    # byte-identical copy of the vanilla texture before overriding the shared path.
    source,data,model = open_model('Link.Link_RaulSkin_RightHand')
    unchanged_name = 'SB_ZonaiSkin0_Alb'
    assert len(unchanged_name) == len(original_name)
    replace_string(data,original_name,unchanged_name)
    (out/'TexToGo'/f'{unchanged_name}.txtg').write_bytes(original.raw)
    save_model(source,data)
    print('Skin median',source_tone.astype(int),'->',target,';',int(is_skin.sum()),'texels tinted')



def required_part(name):
    pieces = part(name)
    if not pieces:
        raise ValueError(f'The current export has no {name} mesh')
    return pieces


def materials_of(pieces):
    return list(dict.fromkeys(material for material,_,_ in pieces))


def visible_part(name):
    return [piece for piece in part(name)
            if gltf['materials'][piece[0]]['pbrMetallicRoughness']
            .get('baseColorFactor',[1,1,1,1])[3] >= .25]


def uncovered_hair():
    name = 'hair_uncovered' if gltf.get('extras',{}).get('steamboyUncoveredHair') else 'hair'
    return hair_part(name)


def uncovered_glasses():
    name = 'glasses_uncovered' if gltf.get('extras',{}).get('steamboyUncoveredGlasses') else 'glasses'
    return visible_part(name)


def hair_part(name='hair'):
    return [piece for piece in part(name) if material_opacity(piece[0]) > 0]


def fitted_scalp(hair, hair_maps, skin_tone, head_origin):
    opaque = [piece for piece in hair if material_opacity(piece[0]) >= .95]
    color = median_hair_color(hair_maps[material] for material in materials_of(opaque)) if opaque else skin_tone
    return scalp_texture(skin_tone,opaque,color,head_origin,hatted=True)


def clear_hatted_hair(hair, scalp, head_origin):
    if not hair or not scalp:
        return hair
    shell = np.vstack([attrs[0][faces] for _,attrs,faces in scalp]) - head_origin
    fitted = []
    for material,attrs,faces in hair:
        points = attrs[0] - head_origin
        x,y,z = points.T
        # Link's face moves independently of the helmet. Give the hair a small
        # clearance where it already covers skin, away from the visible ear.
        behind_ear = np.clip((ear_back_edge(y)+.010-z)/.019,0,1)
        above_neck = np.clip((y-.022)/.020,0,1)
        coverage = behind_ear*above_neck
        for side in (-1,1):
            select = (side*x > .060)&(coverage > 0)
            depth = lateral_surface(points[select],shell,side)
            extra = np.clip(depth-side*x[select]+.005,0,.023)
            x[select] += side*extra*coverage[select]
        if material_opacity(material) >= .95:
            # The front edge of the scalp patch runs beneath the sideburn.
            # Give the visible hair its own depth without moving the ear,
            # the face seam, or the hair above the brim.
            temple = np.clip((z-ear_back_edge(y)+.016)/.032,0,1)
            temple *= np.clip((y-.014)/.027,0,1) * np.clip((.173-y)/.024,0,1)
            temple *= np.clip((np.abs(x)-.080)/.025,0,1)
            x += np.sign(x)*.007*temple
        fitted.append((material,[points+head_origin,*attrs[1:]],faces))
    return fitted


def fit_headwear(headwear, hair, hair_maps, head_origin, scalp=(), skin_tone=None, hair_color=None):
    hats = wardrobe_ids(headwear)
    style = []
    if hats & FITTED_HAIR_HATS.keys() and FITTED_HAIR_REFERENCE.is_file():
        # Reuse the fitted short style for these three hats. Armor_999 still
        # gets the hairstyle from the avatar export.
        with np.load(FITTED_HAIR_REFERENCE) as reference:
            points = reference['positions'] + head_origin
            joints = np.zeros((len(points),4),dtype=np.uint16)
            weights = np.tile([1,0,0,0],(len(points),1))
            style = [(-1,[points,reference['normals'],reference['uv'],joints,weights],reference['faces'])]
            hair = style
            image = Image.fromarray(reference['albedo'])
            if hair_color is not None:
                channels = np.asarray(image,dtype=np.float32)
                channels += hair_color-median_hair_color([image])
                image = Image.fromarray(np.rint(np.clip(channels,0,255)).astype(np.uint8))
            hair_maps = {-1:image}
    clearance = max((FITTED_HAIR_HATS.get(hat,0) for hat in hats),default=0)
    fitted_hair = fit_hair_under_hat(hair,headwear,head_origin,clearance)
    if fitted_hair and hats & FITTED_HAIR_HATS.keys():
        headwear = fit_hat_brim(headwear,head_origin)
    if scalp and style:
        color = median_hair_color([hair_maps[-1]])
        hair_maps[-2] = scalp_texture(skin_tone,style,color,head_origin,hatted=True)
        fitted_hair.extend(scalp)
    return headwear, fitted_hair, hair_maps


def fit_hat_brim(headwear, head_origin):
    fitted = []
    for material,attrs,faces in headwear:
        hats = wardrobe_ids([(material,attrs,faces)])
        if not hats & FITTED_HAIR_HATS.keys():
            fitted.append((material,attrs,faces))
            continue
        points = attrs[0] - head_origin
        x,y,z = points.T
        # Overlap the hair above each ear. Fade the adjustment into the crown
        # before the crown and into the original brim at the front and back.
        hem = np.clip((.178-y)/.045,0,1)
        side = np.clip((np.abs(x)-.089)/.030,0,1)
        above_ear = np.clip((.101-np.abs(z+.024))/.053,0,1)
        y -= .012*hem*side*above_ear
        fitted.append((material,[points+head_origin,*attrs[1:]],faces))
    return fitted


def fit_hair_under_hat(hair, headwear, head_origin, front_clearance=0):
    if not hair or not headwear:
        return hair
    triangles = np.vstack([attrs[0][faces] for _,attrs,faces in headwear]) - head_origin
    start = triangles.reshape(-1,3)
    end = triangles[:,[1,2,0],:].reshape(-1,3)
    angles,heights = [],[]
    for angle in np.linspace(-np.pi,np.pi,96,endpoint=False):
        sine,cosine = np.sin(angle),np.cos(angle)
        plane = np.array([cosine,0,-sine])
        along = np.array([sine,0,cosine])
        left,right = start@plane,end@plane
        crosses = (left <= 0) != (right <= 0)
        amount = left[crosses]/(left[crosses]-right[crosses])
        section = start[crosses]+amount[:,None]*(end[crosses]-start[crosses])
        outer = section[section@along > 0]
        if len(outer):
            angles.append(angle)
            heights.append(np.min(outer[:,1]))
    if not angles:
        return hair
    wool_beanie = WOOL_BEANIE in wardrobe_ids(headwear)
    fitted=[]
    for material,attrs,faces in hair:
        points = attrs[0]-head_origin
        hair_angles = np.arctan2(points[:,0],points[:,2])
        rim = np.interp(hair_angles,angles,heights,period=2*np.pi)
        # Carry the hair just under the brim so the two surfaces meet. Clip
        # through the triangles without moving the surviving hair into the scalp.
        front = np.clip((np.cos(hair_angles)+.1)/.45,0,1)
        tuck = .010 if wool_beanie else .002
        distance = points[:,1]-rim-tuck+front_clearance*front
        clipped = clip_hair_shell(attrs,faces,distance)
        if clipped:
            clipped_attrs, clipped_faces = clipped
            band = clipped_attrs[0] - head_origin
            radial = band[:,[0,2]]
            radius = np.linalg.norm(radial,axis=1)
            angle = np.arctan2(radial[:,0],radial[:,1])
            below_brim = np.interp(angle,angles,heights,period=2*np.pi)-band[:,1]
            # Skin and hat hair are drawn by separate models. Give the visible
            # band room for skinning and vertex quantization, fading off at the brim.
            forward = np.cos(angle)
            rear = 1-np.clip((forward+.1)/.45,0,1)
            clearance = .007*rear*np.clip((below_brim+.002)/.018,0,1)
            if wool_beanie:
                # Keep the hatless temple and ear contours. Tuck only the
                # part above the brim. Leave room around the ear so the animated
                # face cannot cover the sideburn or the hair behind the ear.
                nape = np.clip((-.25-forward)/.30,0,1)
                exposed = np.clip(below_brim/.013,0,1)
                clearance = .006*nape*exposed - .006*np.clip(-below_brim/.010,0,1)
                band[:,0] += np.sign(radial[:,0])*.005*np.sin(angle)**2*exposed
            band[:,[0,2]] += radial*(clearance/np.maximum(radius,1e-6))[:,None]
            clipped_attrs[0] = band+head_origin
            fitted.append((material,clipped_attrs,clipped_faces))
    return fitted


def lateral_surface(points, triangles, side):
    corners = triangles[:,:,[1,2]]
    basis = (corners[:,1:] - corners[:,:1]).transpose(0,2,1)
    valid = np.abs(np.linalg.det(basis)) > 1e-8
    if not valid.any():
        return np.zeros(len(points))
    transform = np.linalg.inv(basis[valid])
    bary = np.einsum('tij,ptj->pti',transform,points[:,None,1:] - corners[valid,0])
    bary = np.concatenate((1-bary.sum(axis=2,keepdims=True),bary),axis=2)
    depth = side*np.einsum('pti,ti->pt',bary,triangles[valid,:,0])
    return np.where(bary.min(axis=2) >= -1e-5,depth,0).max(axis=1)


def ear_back_edge(y):
    ear_height = np.clip((y-.083)/.046,-1,1)
    return .003-.029*np.sqrt(1-ear_height**2)


def fit_scalp_behind_hair(face, fit, hair):
    # The hair already has an ear opening. Keep the skin visible through that
    # opening and recess the scalp that intersects the covered region.
    shell = [attrs[0][faces] for material,attrs,faces in hair if material_opacity(material) >= .95]
    if not shell:
        return
    origin = origins[joint_names.index('Head')]
    shell = np.vstack(shell) - origin
    scale,_,_,bones = fit
    head = bones['Head'][0]
    vertices = face[0]
    points = (vertices[:,:3]-head)/scale
    x,y,z = points.T
    behind_ear = np.clip((.020-z)/.025,0,1)
    above_neck = np.clip((y-.012)/.029,0,1)
    outer_head = np.clip((np.abs(x)-.078)/.026,0,1)
    coverage = behind_ear*above_neck*outer_head
    for side in (-1,1):
        select = (side*x > 0)&(coverage > 0)
        surface = lateral_surface(points[select],shell,side)
        recess = np.clip(side*x[select]-surface+.008,0,.04)*(surface > .07)
        vertices[select,0] -= side*scale*recess*coverage[select]


def clip_hair_shell(attrs, faces, distance):
    # A shared cut vertex keeps adjacent triangles and their UVs aligned.
    vertices = [list(values) for values in attrs]
    intersections = {}
    triangles = []

    def crossing(a, b):
        if abs(distance[a]) < 1e-7:
            return a
        if abs(distance[b]) < 1e-7:
            return b
        key = tuple(sorted((a,b)))
        if key not in intersections:
            amount = distance[a]/(distance[a]-distance[b])
            intersections[key] = len(vertices[0])
            for column,values in enumerate(vertices):
                if column == 3:  # Joint indices cannot be interpolated.
                    values.append(values[a if amount < .5 else b])
                else:
                    values.append(values[a]+(values[b]-values[a])*amount)
        return intersections[key]

    for a,b,c in faces:
        polygon = []
        for start,end in ((a,b),(b,c),(c,a)):
            if (distance[start] <= 0) != (distance[end] <= 0):
                polygon.append(crossing(start,end))
            if distance[end] <= 0:
                polygon.append(end)
        for index in range(1,len(polygon)-1):
            tri = (polygon[0],polygon[index],polygon[index+1])
            if len(set(tri)) == 3:
                triangles.append(tri)
    if triangles:
        used,indices = np.unique(triangles,return_inverse=True)
        values = [np.asarray(column)[used] for column in vertices]
        return values,indices.reshape(-1,3)
    return None


def wardrobe_ids(pieces):
    return {item for material in materials_of(pieces)
            if (item := gltf['materials'][material].get('extras',{}).get('item'))}


def material_opacity(material):
    return gltf['materials'][material]['pbrMetallicRoughness'].get('baseColorFactor',[1,1,1,1])[3]


def hair_albedo(material, skin_tone):
    image=image_for(material)
    opacity=material_opacity(material)
    if opacity >= 1:
        return image
    # The buzz-cut meshes are deliberately translucent over the avatar's scalp.
    # The game's hair donor is opaque, so preserve that effect in its color map.
    skin=Image.new('RGB',image.size,tuple(np.rint(skin_tone).astype(int)))
    return Image.blend(skin,image,opacity)


def median_hair_color(images):
    colors = [np.asarray(image.resize((32,32))).reshape(-1,3) for image in images]
    return np.median(np.vstack(colors),axis=0)


def exported_hair_color():
    materials = materials_of(uncovered_hair())
    return median_hair_color(image_for(material) for material in materials) if materials else None


def scalp_albedo(skin_tone, hair):
    opaque_hair = [piece for piece in hair if material_opacity(piece[0]) >= .95]
    if not opaque_hair:
        return Image.new('RGB',(256,256),tuple(np.rint(skin_tone).astype(int)))
    origin = origins[joint_names.index('Head')]
    color = median_hair_color(hair_albedo(material,skin_tone) for material in materials_of(opaque_hair))
    return scalp_texture(skin_tone,opaque_hair,color,origin)


def scalp_texture(skin_tone, hair, hair_color, origin, *, hatted=False):
    size = 256
    masks = []
    for side in (-1,1):
        mask = Image.new('L',(size,size))
        draw = ImageDraw.Draw(mask)
        for _,attrs,faces in hair:
            triangles = attrs[0][faces]-origin
            outer = triangles[(side*triangles[:,:,0]).mean(axis=1) > .075]
            projected = (outer[:,:,[2,1]]-SCALP_UV_ORIGIN)*size/SCALP_UV_SIZE
            for triangle in projected:
                draw.polygon([tuple(point) for point in triangle],fill=255)
        masks.append(np.asarray(mask.filter(ImageFilter.MaxFilter(9)),dtype=np.float32)/255)
    y,z = (np.indices((size,size))+.5)*SCALP_UV_SIZE/size
    y += SCALP_UV_ORIGIN[1]
    z += SCALP_UV_ORIGIN[0]
    # Keep the rounded visible ear. Carry the hair color a few millimeters
    # onto covered scalp so an oblique view does not expose a skin-colored point.
    edge = ear_back_edge(y)
    high = .151
    if hatted:
        # Cover the scalp right up to the hat while retaining the rounded ear.
        above_ear = np.clip((y-.105)/.040,0,1)
        edge += .024*above_ear
        high = .211
    rear = np.clip((edge-z)/.006,0,1)
    feather = np.clip((y-.041)/.014,0,1)*np.clip((high-y)/.018,0,1)
    trim = np.clip((z+.071)/.017,0,1)
    amount = (np.minimum(*masks)*rear*feather*trim)[:,:,None]
    return Image.fromarray(np.rint(skin_tone*(1-amount)+hair_color*amount).astype(np.uint8))


def divided_costume(upper):
    pieces = []
    waist = origins[joint_names.index('Hips'),1]
    for material,attrs,triangles in part('costume'):
        above = attrs[0][triangles,1].mean(axis=1) >= waist
        selected = triangles[above if upper else ~above]
        if len(selected):
            pieces.append((material,attrs,selected))
    return pieces


def build_face_textures(head_pieces, tiles, skin_tile):
    expressions = gltf.get('extras',{}).get('steamboyFaceExpressions',{})
    for key,name in TEXTURES.items():
        mapping = expressions.get(key)
        if not mapping or any(str(material) not in mapping for material in materials_of(head_pieces)):
            continue
        pieces = [(mapping[str(material)],attrs,triangles) for material,attrs,triangles in head_pieces]
        repaired,_ = repair_scalp(pieces,key)
        albedo = {material:repaired[mapping[str(material)]] for material in materials_of(head_pieces)}
        albedo[-1] = skin_tile
        picture,_ = atlas(tiles,albedo)
        texture(name,picture,'Armor_001_Hood_Alb.0.txtg')
        print(f'Exported {key} face texture.')


def build_head(separate_glasses=False):
    src,data,meta=open_model('Link.Link_RaulSkin')
    fit=transform_fit(meta)
    sk=fit[3]
    print('bind positions',{k:np.round(sk[k][0],3) for k in ['Waist','Head','Arm_1_L','Wrist_L','Ankle_L']})
    head_pieces = required_part('head')
    hair = uncovered_hair()
    visible_frames = visible_part('glasses')
    face_frames = [] if separate_glasses else visible_frames
    repaired_head,skin_tone=repair_scalp(head_pieces)
    repaired_head[-1] = scalp_albedo(skin_tone,hair)
    # All three Link models share the same atlas so a face preset can replace
    # a single texture, including when Link Total puts glasses on its headgear.
    tiles = materials_of(head_pieces+visible_frames)+[-1]
    head,head_uv=atlas(tiles,repaired_head)
    face = scalp_geometry(head_pieces,fit,head_uv)
    join = scalp_join_vertices(face,head_uv) if separate_glasses else None
    join_positions = face[0][join,:3].copy() if join is not None else None
    fit_face_motion(face,fit)
    fit_scalp_behind_hair(face,fit,hair)
    scalp = None
    if separate_glasses:
        # Link Total can hide this stock head material when it equips an
        # assembled hat. Keep the animated features on the stock face material.
        face[0][join,:3] = join_positions
        face[0][join,8:12] = sk['Head'][1]
        face[0][join,12:16] = [1,0,0,0]
        face,scalp = separate_scalp_mesh(face,head_uv)
    for s in meta['shapes']:
        name=s['Name']
        if name.startswith('Skin__'):
            continue
        elif name=='Face__Mt_Face':
            set_geometry(data,s,add_neck(face,fit,head_uv))
            replace_textures(data,s['Textures'],'Face',head)
            if not separate_glasses:
                build_face_textures(head_pieces,tiles,repaired_head[-1])
        elif name=='Face__Mt_Head':
            if scalp is not None:
                set_geometry(data,s,scalp)
            else:
                set_geometry(data,s,geometry(face_frames,fit,head_uv,head=True) if face_frames else None)
        else:
            set_geometry(data,s)
    save_model(src,data)
    hair_with_frames = hair+uncovered_glasses() if separate_glasses else hair
    hair_maps={material:hair_albedo(material,skin_tone) for material in materials_of(hair)}
    variant('Armor_999.Armor_999_Head','Hair',{'Hair_1':(hair_with_frames,True)},materials_of(hair_with_frames),sk,
            replacements=hair_maps)
    return sk, skin_tone, hair, hair_maps


def build_primary_headwear(sk, skin_tone, hair, hair_maps, assemble_scalp=False, *, project=None,
                           hair_label='HatHair'):
    headwear = part('headwear')
    origin = origins[joint_names.index('Head')]
    accessories,scalp = [],[]
    if headwear:
        hair = hair_part()
        hair_maps = {material:hair_albedo(material,skin_tone) for material in materials_of(hair)}
        if assemble_scalp:
            _,scalp = scalp_parts(required_part('head'),origin,-2)
            accessories = visible_part('glasses')+visible_part('earrings')
            hair = clear_hatted_hair(hair,scalp,origin)
            hair_maps[-2] = fitted_scalp(hair,hair_maps,skin_tone,origin)
    build_headgear(sk,headwear,accessories,hair,scalp,hair_maps,project=project,hair_label=hair_label)


def fits_shape(pieces, vertex_limit, triangle_limit):
    return (sum(len(np.unique(faces)) for _,_,faces in pieces) <= vertex_limit
            and sum(len(faces) for _,_,faces in pieces) <= triangle_limit)


def combined_headwear(items):
    # 360sona can emit one multi-slot item under its first slot (hair),
    # even when that same item also supplies a hat, lenses or frames.
    headwear_bit = 0x40
    wardrobe_headwear = {item for item in items if int(item.split('-', 1)[0], 16) & headwear_bit}
    return [piece for piece in visible_part('hair') if wardrobe_ids([piece]) & wardrobe_headwear]


def compact_headwear(piece, vertex_limit, triangle_limit):
    if fits_shape([piece], vertex_limit, triangle_limit):
        return piece
    material, attrs, faces = piece
    used, corners = np.unique(faces, return_inverse=True)
    for step in (.001, .002, .003, .004, .005, .006):
        cells = np.rint(attrs[0][used] / step).astype(np.int32)
        _, representatives, indices = np.unique(cells, axis=0, return_index=True, return_inverse=True)
        triangles = indices[corners].reshape(-1, 3)
        a, b, c = triangles.T
        triangles = triangles[(a != b) & (a != c) & (b != c)]
        compact = (material, [attr[used[representatives]] for attr in attrs], triangles)
        if len(triangles) and fits_shape([compact], vertex_limit, triangle_limit):
            return compact
    return None


def repeat_headwear_textures(groups):
    textures = {}
    for material in materials_of([piece for group in groups for piece in group]):
        texture_id = gltf['materials'][material]['pbrMetallicRoughness']['baseColorTexture']['index']
        texture = gltf['textures'][texture_id]
        sampler = gltf.get('samplers', [])
        sampler = sampler[texture['sampler']] if 'sampler' in texture else {}
        repeat = np.array([sampler.get(axis, 10497) == 10497 for axis in ('wrapS', 'wrapT')])
        used = [attrs[2][np.unique(faces)] for group in groups for mat, attrs, faces in group if mat == material]
        coords = np.concatenate(used)
        start = np.where(repeat, np.floor(coords.min(axis=0)), 0)
        stop = np.where(repeat, np.ceil(coords.max(axis=0)), 1)
        periods = np.maximum(stop - start, 1).astype(int)
        if np.all(start == 0) and np.all(periods == 1):
            continue
        # An atlas tile cannot wrap into itself. Bake the repeat periods into
        # the tile and remap UVs together so triangles keep their interpolation.
        if np.any(periods > 1):
            textures[material] = Image.fromarray(np.tile(np.asarray(image_for(material)), (*periods[::-1], 1)))
        for group in groups:
            for index, (mat, attrs, faces) in enumerate(group):
                if mat == material:
                    pos, normal, uv, joints, weights = attrs
                    group[index] = mat, [pos, normal, (uv - start) / periods, joints, weights], faces
    return textures


def build_combined_headgear(sk, pieces, project, hair_label):
    # These are the capacities shared by both Hylian Hood variants.
    limits = [(951, 1464), (1000, 1017), (310, 432)]
    parts = [[], [], []]
    for piece in sorted(pieces, key=lambda piece: len(piece[2]), reverse=True):
        for group, (vertices, triangles) in zip(parts, limits, strict=True):
            available_vertices = vertices - sum(len(np.unique(faces)) for _,_,faces in group)
            available_triangles = triangles - sum(len(faces) for _,_,faces in group)
            compact = compact_headwear(piece, available_vertices, available_triangles)
            if compact is not None:
                group.append(compact)
                break
        else:
            raise ValueError('Combined headwear exceeds the available armor mesh buffers.')
    textures = repeat_headwear_textures(parts)
    hood, hair, metal = parts
    for suffix in ('A', 'B'):
        variant(f'Armor_001.Armor_001_Head_{suffix}', 'Hat',
                {f'Hood_{suffix}_001__': (hood, True), f'Hair_{suffix}_': (hair, True, hair_label),
                 f'Hood_{suffix}_001_Metal__': (metal, True)}, materials_of(hood+hair+metal), sk,
                project=project, replacements=textures)


def build_headgear(sk, headwear, accessories, hair, scalp, replacements, *, project=None, hair_label='HatHair'):
    # Sharing the hair shader keeps the exposed ear evenly lit. The extra hood
    # shape provides room for the scalp when a hairstyle fills the hair buffer.
    combined = hair+scalp
    if fits_shape(combined,1000,1017):
        hair,scalp = combined,[]
    hood,extra = headwear+accessories,scalp
    if not fits_shape(hood,951,1464) and fits_shape(extra+accessories,310,432):
        hood,extra = headwear,extra+accessories
    for suffix in ['A','B']:
        variant(f'Armor_001.Armor_001_Head_{suffix}','Hat',
                {f'Hood_{suffix}_001__':(hood,True),f'Hair_{suffix}_':(hair,True,hair_label),
                 f'Hood_{suffix}_001_Metal__':(extra,True)},
                materials_of(hood+hair+extra),sk,project=project,replacements=replacements)


def build_transmog_head():
    # A transmog build uses the same replacement headwear on every head slot.
    if not visible_part('headwear'):
        return False
    build_primary_headwear(*build_head(separate_glasses=True),assemble_scalp=True)
    return True


def main():
    sk,skin_tone,hair,hair_maps = build_head()
    build_primary_headwear(sk,skin_tone,hair,hair_maps)
    pants = part('trousers')+part('shoes')+divided_costume(False)
    variant('Armor_1043.Armor_1043_Lower','Pants',{'Pants_':(pants,False)},materials_of(pants),sk,
            keep=() if part('trousers') or part('costume') else ('Leg_',))
    long_right_sleeve = build_upper(sk,part('shirt'),part('wristwear')+part('gloves')+part('ring'),
                                    divided_costume(True),'Armor_SBoy')
    match_body_skin(skin_tone)
    return long_right_sleeve


def build_upper(sk, shirt_pieces, accessories, costume, project):
    clothing = shirt_pieces + costume
    pieces=shirt_pieces+accessories+costume
    donor = 'Armor_1071'
    src,data,meta=open_model(f'{donor}.{donor}_RaulSkin_Upper')
    fit = transform_fit(meta,sk)
    if pieces:
        picture,rects=atlas(materials_of(pieces))
    shirt = geometry(clothing,fit,rects) if clothing else None
    if shirt is None or float(np.abs(shirt[0][:,0]).max()) < .55:
        # The 1071 donor omits the left bicep and elbow under its stock
        # sleeves. The Archaic Tunic donor has the complete left arm.
        donor = 'Armor_1043'
        src,data,meta=open_model(f'{donor}.{donor}_RaulSkin_Upper')
        fit = transform_fit(meta,sk)
        if clothing:
            shirt = geometry(clothing,fit,rects)
    shapes=shape_map(meta)
    tunic,skin_shape = (
        (shapes['Dress_B_1071__Mt_Upper_1071'],'Upper_Skin_1071__Mt_Upper_Skin')
        if donor == 'Armor_1071' else (shapes['Belt_A_1043__Mt_Upper_1043'],'Skin_1043__Mt_Upper_Skin')
    )
    if donor == 'Armor_1071':
        for source_bone,target_bone in [('RightUpperArm','Arm_1_R'),
                                       ('RightLowerArm','Arm_2_R'),('RightHand','Wrist_R')]:
            if fit[2][joint_names.index(source_bone)] != fit[3][target_bone][1]:
                raise ValueError(f'Shirt donor cannot animate {target_bone}')
    # Keep the stock donor armor selectable with its original textures.
    data[:] = data.replace(donor.encode(),project.encode())
    sleeve_ends={}
    if pieces:
        groups=[]
        if shirt is not None:
            adjust_shirt_clearance(shirt)
            sleeve_ends=fit_wind_cuffs(shirt)
            right=shirt[0][shirt[0][:,0] < -.54]
            if len(right):
                bones={fit[3][name][1] for name in ('Arm_2_R','Wrist_R')}
                if not np.all(np.any(np.isin(right[:,8:12],list(bones)) & (right[:,12:16] > .04),axis=1)):
                    raise ValueError('The right cuff has vertices without elbow or wrist weights')
            groups.append(shirt)
        if accessories:
            groups.append(geometry(accessories,fit,rects))
        cursor=0
        vertices=[]
        indices=[]
        for verts,triangles in groups:
            vertices.append(verts)
            indices.append(triangles+cursor)
            cursor+=len(verts)
        set_geometry(data,tunic,(np.vstack(vertices),np.vstack(indices)))
        if shirt_pieces or costume:
            fit_covered_skin(data,shapes[skin_shape],sleeve_ends,fit[3])
        textures = [name.replace(donor,project) for name in tunic['Textures']]
        textures = sorted(set(textures).union(
            name.replace(donor,project) for shape in shapes.values()
            for name in shape['Textures'] if name.endswith('_Emc') and name.startswith(donor)),
            key=lambda name: (not name.endswith('_Alb.0'),name))
        replace_textures(data,textures,'Shirt',picture)
        for name in textures:
            if name.startswith(project) and not (out/'TexToGo'/f'{name}.txtg').is_file():
                raise ValueError(f'Shirt binding is missing its texture: {name}')
    else:
        set_geometry(data,tunic)
    for name,shape in shapes.items():
        if name not in (tunic['Name'],skin_shape):
            set_geometry(data,shape)
    save_model(src,data,f'{project}.{project}_RaulSkin_Upper.bfres.mc')
    return -1 in sleeve_ends




if __name__=='__main__':
    if '--total-head' in sys.argv[3:]:
        build_head(separate_glasses=True)
    elif '--transmog-head' in sys.argv[3:]:
        result = 'assembled' if build_transmog_head() else 'separate'
        Path(sys.argv[4]).write_text(result,encoding='utf-8')
    else:
        long_right_sleeve = main()
        if len(sys.argv) > 3:
            Path(sys.argv[3]).write_text('long' if long_right_sleeve else 'short',encoding='utf-8')


