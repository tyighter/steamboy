"""Build catalog inventory icons and garment-only shop mannequin overrides."""
from argparse import ArgumentParser
import hashlib
import json
from pathlib import Path
import re
import struct
import subprocess
import tempfile

import numpy as np
from PIL import Image
import oead
import zstandard as zstd

from transmog import actor_name, read_byml
from fetch_thumbs import fetch_catalog


class RomFS:
    def __init__(self, root, stream):
        self.files = {f['path']: f for f in json.loads((root/'index.json').read_bytes())['files']}
        self.stream = stream
        dictionaries = oead.Sarc(zstd.ZstdDecompressor().decompress(self.read('Pack/ZsDic.pack.zs')))
        self.pack_dict, self.texture_dict = (
            zstd.ZstdCompressionDict(bytes(dictionaries.get_file(name).data))
            for name in ('pack.zsdic', 'zs.zsdic')
        )
        table = next(path for path in self.files if path.startswith('RSDB/PouchActorInfo.Product.'))
        decoder = zstd.ZstdDecompressor(dict_data=self.texture_dict)
        self.next_rank = {row['__RowId']: Path(row['ArmorNextRankActor']).name.split('.')[0]
                          for row in read_byml(decoder.decompress(self.read(table)))
                          if 'ArmorNextRankActor' in row}

    def read(self, path):
        record = self.files[path]
        self.stream.seek(record['offset'])
        return self.stream.read(record['size'])

    def mannequins(self, actors):
        decoder = zstd.ZstdDecompressor(dict_data=self.pack_dict)
        for path in self.files:
            if not path.startswith('Pack/Actor/Mannequin_') or not path.endswith('.pack.zs'):
                continue
            name = Path(path).name.removesuffix('.pack.zs')
            pack = oead.Sarc(decoder.decompress(self.read(path)))
            actor = read_byml(bytes(pack.get_file(actor_name(name)).data))
            refs = actor['Components']
            armor = Path(refs.get('ActorNameRef', '')).name.split('.')[0]
            if armor in actors:
                entry = pack.get_file(refs['ModelInfoRef'].removeprefix('?'))
                model = read_byml(bytes(entry.data))
                yield armor, f"{model['ModelProjectName']}.{model['FmdbName']}.bfres.mc"

    def ranks(self, actor):
        seen = set()
        while actor and actor not in seen:
            seen.add(actor)
            yield actor
            actor = self.next_rank.get(actor)


def garments(avatar, slot):
    if slot == 'Head':
        return avatar.visible_part('headwear') + avatar.combined_headwear(
            avatar.gltf.get('extras', {}).get('steamboyOutfitItems', []))
    if slot == 'Upper':
        return avatar.part('shirt') + avatar.divided_costume(True)
    return avatar.part('trousers') + avatar.part('shoes') + avatar.divided_costume(False)


def catalog_image(cache, ids):
    thumbs = []
    for item in ids:
        with Image.open(cache/f'{item}.png') as photo:
            rgba = photo.convert('RGBA')
            thumbs.append(rgba.crop(rgba.getbbox()))
    canvas = Image.new('RGBA', (256, 256))
    if len(thumbs) == 2:
        boxes = ((6, 8, 161, 240), (158, 62, 94, 171))
    elif len(thumbs) > 2:
        columns = int(np.ceil(np.sqrt(len(thumbs))))
        size = 240 // columns
        boxes = [(8+(i%columns)*size,8+(i//columns)*size,size-4,size-4)
                 for i in range(len(thumbs))]
    else:
        boxes = ((8, 8, 240, 240),)
    for rgba, (x, y, width, height) in zip(thumbs, boxes):
        scale = min(width/rgba.width, height/rgba.height)
        rgba = rgba.resize((round(rgba.width*scale), round(rgba.height*scale)), Image.Resampling.LANCZOS)
        canvas.alpha_composite(rgba, (x+(width-rgba.width)//2, y+(height-rgba.height)//2))
    return canvas


def astc_offsets(block_height):
    # Tegra block-linear addresses, expressed in 16-byte ASTC blocks.
    for y in range(64):
        for col in range(64):
            x = col * 16
            yield ((y//(8*block_height))*512*block_height*16
                   + (x//64)*512*block_height + ((y//8)%block_height)*512
                   + ((x%64)//32)*256 + ((y%8)//2)*64 + ((x%32)//16)*32 + (y%2)*16)


def install_icons(romfs, output, actor, linear):
    decoder = zstd.ZstdDecompressor(dict_data=romfs.texture_dict)
    encoder = zstd.ZstdCompressor(dict_data=romfs.texture_dict, level=10)
    pattern = re.compile(rf'UI/Tex/Icon/{re.escape(actor)}(?:_[A-Z][a-zA-Z]+)?\.bntx\.zs')
    paths = [path for path in romfs.files if pattern.fullmatch(path)]
    for path in paths:
        data = bytearray(decoder.decompress(romfs.read(path)))
        count, table = struct.unpack_from('<IQ', data, 0x24)
        info, = struct.unpack_from('<Q', data, table)
        fmt, = struct.unpack_from('<I', data, info+0x1c)
        w,h = struct.unpack_from('<II', data, info+0x24)
        mips, = struct.unpack_from('<H', data, info+0x16)
        layout, = struct.unpack_from('<I', data, info+0x34)
        size, = struct.unpack_from('<I', data, info+0x50)
        pointer, = struct.unpack_from('<Q', data, info+0x70)
        start, = struct.unpack_from('<Q', data, pointer)
        assert data[:4] == b'BNTX' and data[info:info+4] == b'BRTI'
        assert (count, fmt, w, h, mips, size) == (1, 0x2d06, 256, 256, 1, len(linear))
        offsets = list(astc_offsets(1 << (layout & 7)))
        assert len(set(offsets)) == 4096 and max(offsets)+16 <= size
        for i, offset in enumerate(offsets):
            data[start+offset:start+offset+16] = linear[i*16:(i+1)*16]
        target = output/path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(encoder.compress(data))
    return len(paths)


def encode_icon(kit, cache, ids, temp):
    if (kit/'astcenc-sse2.exe').is_file():
        png, astc = temp/'catalog.png', temp/'catalog.astc'
        catalog_image(cache,ids).save(png)
        subprocess.run([str(kit/'astcenc-sse2.exe'), '-cs', str(png), str(astc),
                        '4x4', '-medium', '-silent', '-j', '2'], check=True)
        data = astc.read_bytes()
        if len(data) != 65552:
            raise ValueError('Expected a 256px ASTC 4x4 catalog icon.')
        return data[16:]
    from astc_encoder import ASTCConfig, ASTCContext, ASTCImage, ASTCProfile, ASTCSwizzle, ASTCType
    pixels = catalog_image(cache, ids).convert('RGBA')
    config = ASTCConfig(ASTCProfile.LDR_SRGB, 4, 4, 1, quality=60)
    image = ASTCImage(ASTCType.U8, 256, 256, data=pixels.tobytes())
    data = ASTCContext(config).compress(image, ASTCSwizzle.from_str('rgba'))
    if len(data) != 65536:
        raise ValueError('Expected a 256px ASTC 4x4 catalog icon.')
    return data


def garment_fit(avatar, pieces, rects, slot):
    scale = 1.23
    n = len(avatar.origins)
    fit = scale, np.zeros((n,3)), np.zeros(n, dtype=int), {}
    verts, faces = avatar.geometry(pieces, fit, rects)
    pos = verts[:,:3]
    if slot == 'Head':
        pos[:,1] += 1.83 - scale*avatar.origins[avatar.joint_names.index('Head'),1]
    elif slot == 'Upper':
        for side, sign in (('Left', 1), ('Right', -1)):
            center = avatar.origins[avatar.joint_names.index(f'{side}UpperArm')]*scale
            excess = sign*(pos[:,0] - center[0])
            angle = np.deg2rad(68) * np.clip(excess/.10, 0, 1)
            c,s = np.cos(angle), np.sin(angle)
            x,y = excess.copy(), pos[:,1] - center[1]
            pos[:,0] = np.where(excess>0, center[0]+sign*(x*c+y*s), pos[:,0])
            pos[:,1] = np.where(excess>0, center[1]-x*s+y*c, pos[:,1])
            nx,ny = sign*verts[:,3].copy(), verts[:,4].copy()
            verts[:,3] = np.where(excess>0, sign*(nx*c+ny*s), verts[:,3])
            verts[:,4] = np.where(excess>0, -nx*s+ny*c, verts[:,4])
        pos[:,1] += 1.71 - scale*avatar.origins[avatar.joint_names.index('Neck'),1]
    else:
        floor = pos[:,1].min()
        pos[:,1] = (pos[:,1]-floor)*(1.12/max(.05,pos[:,1].max()-floor))
        pos[:,0] *= 1.28
    return verts, faces


def fit_lod(vertices, faces, max_vertices, max_triangles):
    if len(vertices) <= max_vertices and len(faces) <= max_triangles:
        return vertices, faces
    positions = vertices[:,:3] - vertices[:,:3].min(axis=0)
    extent = np.ptp(positions,axis=0).max()
    for resolution in (96, 64, 48, 32, 24, 16, 12, 8, 6, 5, 4, 3, 2):
        cells = np.floor(positions*(resolution/extent)).astype(int)
        _, first, index = np.unique(cells,axis=0,return_index=True,return_inverse=True)
        reduced = index[faces]
        reduced = reduced[(reduced[:,0]!=reduced[:,1]) & (reduced[:,0]!=reduced[:,2]) &
                          (reduced[:,1]!=reduced[:,2])]
        _, unique = np.unique(np.sort(reduced, axis=1), axis=0, return_index=True)
        if len(first) <= max_vertices and 0 < len(unique) <= max_triangles:
            return vertices[first], reduced[unique]
    raise ValueError('Shop mannequin has insufficient drawable geometry capacity.')


def install_mannequin(avatar, kit, romfs, output, model, slot, pieces, temp):
    src = temp/model
    converter = ['dotnet', str(kit/'converter/converter.dll')]
    src.write_bytes(romfs.read('Model/'+model))
    subprocess.run([*converter, str(src)], check=True, stdout=subprocess.DEVNULL)
    data = bytearray(Path(str(src)+'.decoded').read_bytes())
    meta = json.loads(Path(str(src)+'.json').read_bytes())
    picture, rects = avatar.atlas(avatar.materials_of(pieces),headwear=slot=='Head')
    verts, faces = garment_fit(avatar,pieces,rects,slot)
    shape = max((shape for shape in meta['shapes'] if shape['Textures'][0].startswith('Armor_')),
                key=lambda shape: (shape['Meshes'][0]['IndexCount'], shape['VertexCount']))
    main_texture = shape['Textures'][0]
    for s in meta['shapes']:
        if s is not shape and not s['Name'].startswith(('Torso', 'TorsoLeg')):
            avatar.set_geometry(data,s)
    near, *lower_lods = shape['Meshes']
    near_vertices, near_faces = fit_lod(verts,faces,shape['VertexCount'],near['IndexCount']//3)
    avatar.set_geometry(data,{**shape, 'Meshes':[near], 'VertexSkinCount':1},(near_vertices,near_faces))
    # Distant meshes index into the same vertex table as the close-up model.
    lookup = {tuple(v): i for i,v in enumerate(near_vertices)}
    for mesh in lower_lods:
        low_verts, low = fit_lod(near_vertices,near_faces,shape['VertexCount'],mesh['IndexCount']//3)
        remap = np.array([lookup[tuple(v)] for v in low_verts])
        dtype = '<u2' if '16' in mesh['Format'] else '<u4'
        target = np.ndarray(mesh['IndexCount'],dtype=dtype,buffer=data,offset=mesh['Offset'])
        target[:] = 0
        target[:low.size] = remap[low].ravel()
    for binding in shape['Textures'][:3]:
        if not binding.startswith('Armor_'):
            continue
        digest = hashlib.sha256(f'{model}/{binding}'.encode()).hexdigest()
        name = ('SBShop_'+digest)[:len(binding)]
        avatar.replace_string(data,binding,name)
        if binding == main_texture:
            avatar.texture(name,picture,'NativeRGBA8-header.bin',0xA0A)
        else:
            rgb = (128,128,255) if binding.endswith('_Nrm') else (0,0,0)
            avatar.texture(name,Image.new('RGB',(16,16),rgb),'Armor_001_Hood_Alb.0.txtg',0x707)
    edited = temp/'mannequin.edited'
    edited.write_bytes(data)
    dest = output/'Model'/model
    subprocess.run([*converter,'pack',str(src),str(edited),str(dest)],check=True,stdout=subprocess.DEVNULL)
    print(f'{model}: {len(near_vertices)} vertices, {len(near_faces)} triangles',flush=True)


def main():
    arg = ArgumentParser(description=__doc__)
    arg.add_argument('source', type=Path)  # build_avatar's normal CLI order
    arg.add_argument('output', type=Path)
    arg.add_argument('romfs', type=Path)
    arg.add_argument('assignments', type=Path)
    args = arg.parse_args()
    import build_avatar as avatar
    kit = avatar.kit
    cache = kit/'360sona-thumbnails'
    assigned = json.loads(args.assignments.read_text(encoding='utf-8'))
    with (args.romfs/'romfs.bin').open('rb') as stream, tempfile.TemporaryDirectory(dir=args.output.parent) as scratch:
        romfs = RomFS(args.romfs, stream)
        temp = Path(scratch)
        displays = {}
        for actor, model in romfs.mannequins(assigned):
            displays.setdefault(actor, []).append(model)
        icon_ids = {}
        for actor, source in assigned.items():
            avatar.load_source(source)
            icon_ids[actor] = tuple(sorted(avatar.wardrobe_ids(garments(avatar,actor.split('_')[2]))))
        fetch_catalog(cache, {item for ids in icon_ids.values() for item in ids})
        encoded = {}
        num_icons = 0
        for actor, source in assigned.items():
            slot = actor.split('_')[2]
            avatar.load_source(source)
            pieces = garments(avatar,slot)
            if not pieces:
                continue
            ids = icon_ids[actor]
            # Refuse to mislabel an item with a generic image if its catalog art is unavailable.
            missing = [item for item in ids if not (cache/f'{item}.png').is_file()]
            if ids and not missing:
                if ids not in encoded:
                    encoded[ids] = encode_icon(kit,cache,ids,temp)
                for rank in romfs.ranks(actor):
                    num_icons += install_icons(romfs,args.output,rank,encoded[ids])
            elif missing:
                print(f'{actor}: 360sona thumbnails unavailable for {", ".join(missing)}',flush=True)
            for model in displays.get(actor, ()):
                install_mannequin(avatar,kit,romfs,args.output,model,slot,pieces,temp)
        print(f'Installed {num_icons} catalog icons, including dye variants.',flush=True)


if __name__ == '__main__':
    main()
