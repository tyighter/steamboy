"""Prepare Lucas's default outfit for the stock and Dechibified uDPRE players."""
import argparse
import io
import json
import shutil
from pathlib import Path
import struct
import tempfile

import numpy as np
from PIL import Image
import UnityPy
from UnityPy.enums import TextureFormat
from UnityPy.helpers.MeshHelper import MeshHandler

ASSETS = Path('StreamingAssets/AssetAssistant/Characters/persons')
PROFILES = (
    ('Steamboy - Stock Proportions', 'steamboy_stock', 'romfs', [],
     ('field/fc0001_00', 'battle/pc0001_00')),
    ('Steamboy - Dechibified', 'steamboy_dechib', 'files', ['luminescent','dechibified'],
     ('field/bdsp_lucas_00_everyday','battle/bdsp_lucas_00_everyday')),
)


class Avatar:
    def __init__(self, path):
        raw = path.read_bytes()
        assert raw[:8] == b'glTF\x02\x00\x00\x00'
        n = struct.unpack_from('<I',raw,12)[0]
        self.doc=json.loads(raw[20:20+n])
        self.data=memoryview(raw)[28+n:]
        skin=self.doc['skins'][0]
        self.origins=np.linalg.inv(self.access(skin['inverseBindMatrices']).reshape(-1,4,4))[:,3,:3]
        self.joints=skin['joints']
        self.names=[self.doc['nodes'][j]['name'] for j in self.joints]
        self.parent={c:i for i,n in enumerate(self.doc['nodes']) for c in n.get('children',[])}

    def access(self,index):
        a=self.doc['accessors'][index];v=self.doc['bufferViews'][a['bufferView']]
        dt=np.dtype({5121:'u1',5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']])
        count={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
        return np.ndarray((a['count'],count),dt,self.data,v.get('byteOffset',0)+a.get('byteOffset',0),
                          (v.get('byteStride',count*dt.itemsize),dt.itemsize))

    def pieces(self):
        visible = {node['mesh'] for node in self.doc['nodes'] if 'mesh' in node}
        for index, mesh in enumerate(self.doc['meshes']):
            if index not in visible or mesh.get('name') in {'hair_uncovered', 'glasses_uncovered', 'prop', 'carryable'}:
                continue
            for p in mesh['primitives']:
                mat=self.doc['materials'][p['material']]
                info=mat['pbrMetallicRoughness']
                if mat.get('alphaMode')=='BLEND' and info.get('baseColorFactor',[1,1,1,1])[3]<.4:
                    continue
                view=self.doc['bufferViews'][self.doc['images'][self.doc['textures'][info['baseColorTexture']['index']]['source']]['bufferView']]
                offset=view.get('byteOffset',0)
                texture=Image.open(io.BytesIO(self.data[offset:offset+view['byteLength']])).convert('RGBA')
                a=p['attributes']
                yield mesh['name'],texture,[self.access(a[k]) for k in
                    ('POSITION','NORMAL','TEXCOORD_0','JOINTS_0','WEIGHTS_0')],self.access(p['indices']).ravel()


def names_for(renderer):
    return {bone.deref_parse_as_object().m_GameObject.deref_parse_as_object().m_Name:i
            for i,bone in enumerate(renderer.m_Bones) if bone.path_id and not bone.file_id}


def bounds(p):
    lo,hi=p.min(0),p.max(0)
    return {'m_Center':dict(zip('xyz',map(float,(lo+hi)/2))),
            'm_Extent':dict(zip('xyz',map(float,(hi-lo)/2)))}


def fit_geometry(avatar, renderer, mesh):
    names=names_for(renderer)
    donor=np.array([[[x[f'e{i}{j}'] for j in range(4)] for i in range(4)] for x in mesh['m_BindPose']])
    origins=np.linalg.inv(donor)[:,:3,3]
    def point(n): return origins[names[n]]
    up=point('Head')-point('Hips'); up/=np.linalg.norm(up)
    side=point('LHand')-point('RHand');side-=np.dot(side,up)*up;side/=np.linalg.norm(side)
    forward=np.cross(side,up)
    # Stock and Dechibified use different mesh axes and reflection conventions.
    toe=point('LToe')-point('LFoot')
    if np.dot(toe,forward)<0: forward=-forward
    axes=np.stack([side,up,forward])
    mapping={'Hips':'Hips','Spine':'Spine1','Chest':'Spine2','Neck':'Neck','Head':'Head'}
    for label,prefix in [('Left','L'),('Right','R')]:
        for a,b in zip(('Shoulder','UpperArm','LowerArm','Hand','UpperLeg','LowerLeg','Foot','Toes'),
                       ('Shoulder','Arm','ForeArm','Hand','Thigh','Leg','Foot','Toe')):
            mapping[label+a]=prefix+b
        for digit,letter in zip(('Thumb','Index','Middle','Ring','Little'),'ABCDE'):
            bias=0 if f'{prefix}Finger{letter}0' in names else 1
            for n,segment in enumerate(('Proximal','Intermediate','Distal')):
                mapping[label+digit+segment]=f'{prefix}Finger{letter}{n+bias}'
    for label in ['Chest','Spine']:
        if mapping[label] not in names: mapping[label]='Hips'
    scale=np.linalg.norm(point('Head')-point('Hips'))/(avatar.origins[avatar.names.index('Head'),1]-avatar.origins[0,1])
    # The stock field head is larger relative to its neck than the battle head.
    # Fit its shape to the donor's actual bounds above the head joint.
    box=mesh['m_LocalAABB']
    c=np.array([box['m_Center'][a] for a in 'xyz'])
    ext=np.array([box['m_Extent'][a] for a in 'xyz'])
    crown=np.dot(c,up)+np.dot(ext,abs(up))
    src_head=avatar.origins[avatar.names.index('Head')]
    index,delta=[],[]
    for node in avatar.joints:
        ancestor=node
        while mapping.get(avatar.doc['nodes'][ancestor]['name']) not in names:
            ancestor=avatar.parent[ancestor]
        target=names[mapping[avatar.doc['nodes'][ancestor]['name']]]
        old=avatar.origins[avatar.joints.index(ancestor)]
        index.append(target)
        delta.append(origins[target]-(old*scale)@axes)
    palette=np.array(index);delta=np.array(delta)
    pieces=list(avatar.pieces())
    assert 1<=len(pieces)<=16
    cell=512; grid=4 if len(pieces)>4 else 2
    atlas=Image.new('RGBA',(grid*cell,grid*cell),(0,0,0,255))
    pos=[];normal=[];coords=[];weights=[];joints=[];faces=[];cursor=0
    head_labels={'head','hair','headwear','glasses'}
    head_top=max(float(a[0][np.unique(i),1].max()) for name,_,a,i in pieces if name in head_labels)
    head_scale=(crown-np.dot(point('Head'),up))/max(head_top-src_head[1],.1)
    head_scale=np.clip(head_scale,.60*scale,2.20*scale)
    for slot,(name,texture,attrs,indices) in enumerate(pieces):
        p,n,t,j,w=attrs
        ids,index_array=np.unique(indices,return_inverse=True)
        p,n,t,j,w=p[ids],n[ids],t[ids],j[ids],w[ids]
        w=w/w.sum(axis=1,keepdims=True)
        if name in head_labels:
            fitted=(p-src_head)*head_scale@axes+point('Head')
            j=np.full(j.shape,names['Head'],dtype=np.int32)
            w=np.zeros_like(w);w[:,0]=1
        else:
            fitted=(p*scale)@axes+(delta[j]*w[:,:,None]).sum(1)
            j=palette[j]
        tile=np.asarray(texture.resize((cell-8,cell-8),Image.Resampling.LANCZOS))
        tile=np.pad(tile,((4,4),(4,4),(0,0)),mode='edge')
        x,y=slot%grid*cell,slot//grid*cell
        atlas.paste(Image.fromarray(tile),(x,y))
        uvs=(np.clip(t,0,1)*(cell-8)+[x+4,y+4])/(cell*grid)
        uvs[:,1]=1-uvs[:,1]
        triangles = index_array.reshape(-1,3)
        # Preserve outward-facing triangles. Reversing is needed only when
        # the source-to-donor axes reflect the mesh.
        if np.linalg.det(axes)<0:
            triangles = triangles[:, [0,2,1]]
        faces.append(triangles+cursor)
        cursor+=len(p)
        pos.append(fitted); normal.append(n@axes);coords.append(uvs);weights.append(w);joints.append(j)
    return tuple(np.concatenate(x) for x in (pos,normal,coords,weights,joints,faces)),atlas


def channels_buffer(to_write, channels):
    formats={0:'<f4',1:'<f2',2:'u1',10:'<u4'}
    semantics={0:to_write[0],1:to_write[1],2:to_write[2],3:to_write[3],
               4:to_write[4],12:to_write[5],13:to_write[6]}
    n=len(to_write[0]); out=bytearray()
    for stream in sorted({c['stream'] for c in channels if c['dimension']}):
        selected=[(i,c) for i,c in enumerate(channels) if c['dimension'] and c['stream']==stream]
        stride=max(c['offset']+np.dtype(formats[c['format']]).itemsize*(c['dimension']&15)
                   for _,c in selected)
        raw=bytearray(n*stride)
        for i,c in selected:
            dt=np.dtype(formats[c['format']])
            dim=c['dimension']&15
            view=np.ndarray((n,dim),dt,raw,c['offset'],(stride,dt.itemsize))
            view[:]=semantics[i]
        out+=raw
        out.extend(bytes((-len(out))%16))
    return bytes(out)


def modify_bundle(source,dest,avatar):
    env=UnityPy.load(source.read_bytes())
    renderers=[o for o in env.objects if o.type.name=='SkinnedMeshRenderer']
    matches=[]
    for o in renderers:
        r=o.parse_as_object()
        if r.m_Mesh.path_id and not r.m_Mesh.file_id:
            m=r.m_Mesh.deref()
            d=m.parse_as_dict()
            if d['m_Name'].endswith('baseSkin') or d['m_Name'].startswith('Lucas_'):
                matches.append((o,r,m,d))
    assert matches and len({m.path_id for _,_,m,_ in matches})==1
    _,renderer,mesh,md=matches[0]
    (points,normals,uv,weights,bones,faces),atlas=fit_geometry(avatar,renderer,md)
    assert len(points)<65536 and np.isfinite(points).all()
    assert np.allclose(weights.sum(axis=1),1)
    edges=np.cross(points[faces[:,1]]-points[faces[:,0]],points[faces[:,2]]-points[faces[:,0]])
    facing=np.einsum('ij,ij->i',edges,normals[faces].mean(axis=1))
    visible=np.abs(facing)>1e-8
    if not visible.any() or np.mean(facing[visible]>0)<.90:
        raise ValueError(f'{source.name}: the avatar mesh has inward-facing triangles')
    mats=[(p,p.deref_parse_as_object()) for p in renderer.m_Materials if not p.file_id]
    candidates=[(p,m) for p,m in mats if any(
        key=='_MainTex' and v.m_Texture.path_id and not v.m_Texture.file_id
        for key,v in m.m_SavedProperties.m_TexEnvs)]
    if not candidates:
        raise ValueError(f'{source.name}: no local albedo material is available')
    wear,material=min(candidates,key=lambda pair: (
        0 if 'wear' in pair[1].m_Name.lower() else 1 if 'body' in pair[1].m_Name.lower() else 2))
    texture_slots=dict(material.m_SavedProperties.m_TexEnvs)
    cols=texture_slots['_MainTex'].m_Texture.deref_parse_as_object()
    cols.set_image(atlas,target_format=TextureFormat.RGBA32,mipmap_count=1)
    cols.save()
    for key,color in [('_BumpTex',(128,128,255,255)),('_MaskTex',(0,0,0,255)),
                      ('_ComplexTex',(0,0,255,255))]:
        if key not in texture_slots or texture_slots[key].m_Texture.file_id or not texture_slots[key].m_Texture.path_id:
            continue
        tex=texture_slots[key].m_Texture.deref_parse_as_object()
        tex.set_image(Image.new('RGBA',(16,16),color),target_format=TextureFormat.RGBA32,mipmap_count=1)
        tex.save()
    all_bounds=bounds(points)
    for o,r,_,_ in matches:
        d=o.parse_as_dict()
        d['m_Materials']=[{'m_FileID':wear.file_id,'m_PathID':wear.path_id}]
        d['m_AABB']=all_bounds
        o.save_typetree(d)
    for o in renderers:
        r=o.parse_as_object()
        if r.m_Mesh.path_id and not r.m_Mesh.file_id:
            name=r.m_Mesh.deref().parse_as_dict()['m_Name']
            if name.endswith(('hair1Skin','hair2Skin','shoes1Skin','shoes2Skin','watchSkin')):
                d=o.parse_as_dict()
                d['m_Enabled']=False
                o.save_typetree(d)
    # The donor shader samples its tangent-space normal even when the map
    # is flat. Keep a nondegenerate basis on sides facing the X axis.
    guide=np.tile([0.,1.,0.],(len(points),1))
    guide[np.abs(normals[:,1])>.85]=[1.,0.,0.]
    tangent=np.cross(guide,normals)
    tangent/=np.maximum(np.linalg.norm(tangent,axis=1,keepdims=True),1e-6)
    tangents=np.column_stack((tangent,np.ones(len(points))))
    verts=md['m_VertexData']
    verts['m_VertexCount']=len(points)
    verts['m_DataSize']=channels_buffer((points,normals,tangents,
                              np.full((len(points),4),255),uv,weights,bones),verts['m_Channels'])
    md['m_IndexFormat']=0
    md['m_IndexBuffer']=faces.astype('<u2').tobytes()
    md['m_SubMeshes']=[dict(firstByte=0,indexCount=faces.size,topology=0,baseVertex=0,
                           firstVertex=0,vertexCount=len(points),localAABB=all_bounds)]
    md['m_LocalAABB']=all_bounds
    for key in md['m_Shapes']: md['m_Shapes'][key]=[]
    md['m_VariableBoneCountWeights']['m_Data']=[]
    mesh.save_typetree(md)
    dest.parent.mkdir(parents=True,exist_ok=True)
    dest.write_bytes(env.file.save(packer='lz4'))
    checked=UnityPy.load(dest.read_bytes())
    check=next(o for o in checked.objects if o.type.name=='Mesh' and o.path_id==mesh.path_id)
    handler=MeshHandler(check.parse_as_object())
    handler.process()
    assert np.allclose(handler.m_Vertices,points,atol=1e-5)
    assert np.allclose(handler.m_BoneWeights,weights,atol=1e-5)
    assert np.array_equal(handler.m_BoneIndices,bones)
    assert len(check.parse_as_dict()['m_IndexBuffer'])==faces.size*2
    assert np.allclose(handler.m_UV0,uv,atol=0.0006)
    output_objects={(o.assets_file.name,o.path_id):o for o in checked.objects}
    tex_object=texture_slots['_MainTex'].m_Texture.deref()
    reread=output_objects[(tex_object.assets_file.name,tex_object.path_id)].parse_as_object()
    assert np.array_equal(np.asarray(reread.image.convert('RGBA')),np.asarray(atlas))
    print(dest.name,len(points),'vertices',len(faces),'triangles')


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('avatar', type=Path)
    parser.add_argument('--game', required=True, type=Path)
    opts=parser.parse_args()
    root = opts.game.resolve(strict=True)
    avatar=Avatar(opts.avatar)
    config=json.loads((root/'udpre/state/config.json').read_bytes())
    dump=root/Path(config['dump'])
    if not dump.is_dir():
        parser.error('The BDSP dump configured in uDPRE is unavailable.')
    mods=root/'mods'
    profiles = PROFILES if (mods/'Dechibified/files'/ASSETS).is_dir() else PROFILES[:1]
    mods.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='steamboy-',dir=root/'udpre') as work:
        for title,id,layer,requires,cases in profiles:
            source=dump if layer=='romfs' else mods/'Dechibified/files'
            targets = set()
            for lane, prefix in [('field','fc0001_'),('battle','pc0001_')]:
                folder=source/ASSETS/lane
                patterns = [prefix+'*']
                if layer=='files':
                    patterns.append('bdsp_lucas_*')
                for pattern in patterns:
                    targets.update(f.relative_to(source/ASSETS) for f in folder.glob(pattern)
                                   if f.is_file() and f.suffix=='')
            assert all(Path(case) in targets for case in cases)
            for case in sorted(targets):
                modify_bundle(source/ASSETS/case,Path(work)/title/layer/ASSETS/case,avatar)
            target=Path(work)/title/'udpre_mod.json'
            target.write_text(json.dumps(dict(format=1,id=id,name=title,version='1.0.3',
                order=95,requires=requires,conflicts=['steamboy_dechib','dechibified'] if layer=='romfs'
                else ['steamboy_stock'],description="Steamboy replaces Lucas's outfit models in the field and in battle.",
                layers=[{layer:layer}]),indent=2)+'\n',encoding='utf-8')
        for title,*_ in profiles:
            shutil.copytree(Path(work)/title,mods/title,dirs_exist_ok=True)


if __name__=='__main__':
    main()

