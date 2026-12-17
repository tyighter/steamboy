"""Pack a SteamBoy GLB as player display lists for the Ghostship SM64 port."""
import argparse
from collections import defaultdict
import io
import json
from pathlib import Path
import re
import struct
import tempfile
import zipfile

import numpy as np
from PIL import Image


MARIO = 'actors/mario/'
CUSTOM = 'steamboy/avatar/'
SCALE = 375
SIZE = 32
MAX_TEXTURE_SIZE = 256
MASK = (1 << 64) - 1
RIG = {
    'butt': (None, 'Hips'),
    'torso': ('butt', None),
    'head': ('torso', 'Head'),
}
for side in ('left', 'right'):
    for region, parent, joint in (
        ('arm', 'torso', 'UpperArm'), ('forearm', 'arm', 'LowerArm'), ('hand', 'forearm', 'Hand'),
        ('thigh', 'butt', 'UpperLeg'), ('leg', 'thigh', 'LowerLeg'), ('foot', 'leg', 'Foot'),
    ):
        parent = parent if parent in ('torso', 'butt') else f'{side}_{parent}'
        RIG[f'{side}_{region}'] = parent, side.title() + joint
BONE_IDS = {name: index for index, name in enumerate(RIG)}


def path_hash(path):
    crc = MASK
    for byte in path.encode('utf-8'):
        crc ^= byte << 56
        for _ in range(8):
            crc = ((crc << 1) ^ (0x42f0e1eba9ea3693 if crc >> 63 else 0)) & MASK
    return crc


def header(kind, version=0):
    return struct.pack('<4x4sI8s44x',kind,version,b'\xef\xbe\xad\xde'*2)


class Avatar:
    def __init__(self,path):
        data = path.read_bytes()
        if data[:8] != b'glTF\x02\0\0\0':
            raise ValueError('Expected a SteamBoy GLB 2.0 export.')
        end = 20+struct.unpack_from('<I',data,12)[0]
        self.doc = json.loads(data[20:end])
        self.data = data[end+8:]
        skin = self.doc['skins'][0]
        matrices = self.accessor(skin['inverseBindMatrices']).reshape(-1,4,4)
        origins = np.linalg.inv(matrices)[:,3,:3]
        nodes = self.doc['nodes']
        self.origins = {nodes[i]['name']:origin for i,origin in zip(skin['joints'],origins)}
        parents = {child:i for i,node in enumerate(nodes) for child in node.get('children',[])}
        self.regions = []
        for index in skin['joints']:
            while nodes[index]['name'].startswith('shape_') and index in parents:
                index = parents[index]
            self.regions.append(region_for_joint(nodes[index]['name']))

    def accessor(self,index):
        info = self.doc['accessors'][index]
        view = self.doc['bufferViews'][info['bufferView']]
        dtype = np.dtype({5121:'u1',5123:'<u2',5125:'<u4',5126:'<f4'}[info['componentType']])
        columns = {'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[info['type']]
        return np.ndarray((info['count'],columns),dtype,self.data,
                          view.get('byteOffset',0)+info.get('byteOffset',0),
                          (view.get('byteStride',columns*dtype.itemsize),dtype.itemsize))

    def texture(self,material):
        pbr = self.doc['materials'][material]['pbrMetallicRoughness']
        factor = pbr.get('baseColorFactor',[1,1,1,1])
        slot = pbr.get('baseColorTexture')
        if slot is None:
            return Image.new('RGB',(SIZE,SIZE),tuple(round(255*x) for x in factor[:3]))
        texture = self.doc['textures'][slot['index']]
        image = self.doc['images'][texture['source']]
        view = self.doc['bufferViews'][image['bufferView']]
        start = view.get('byteOffset',0)
        picture = Image.open(io.BytesIO(self.data[start:start+view['byteLength']])).convert('RGB')
        picture.thumbnail((MAX_TEXTURE_SIZE, MAX_TEXTURE_SIZE), Image.Resampling.LANCZOS)
        return picture

    def sections(self):
        visible = {node['mesh'] for node in self.doc['nodes'] if 'mesh' in node}
        sections = defaultdict(list)
        for index,mesh in enumerate(self.doc['meshes']):
            name = mesh['name']
            uncovered = name in {'hair_uncovered','glasses_uncovered'}
            if (index not in visible and not uncovered) or name in {'prop','carryable'}:
                continue
            for primitive in mesh['primitives']:
                material = primitive['material']
                pbr = self.doc['materials'][material]['pbrMetallicRoughness']
                if pbr.get('baseColorFactor',[1,1,1,1])[3] < .25:
                    continue
                a = primitive['attributes']
                position,normal,uv = (self.accessor(a[key]) for key in ('POSITION','NORMAL','TEXCOORD_0'))
                faces = self.accessor(primitive['indices']).reshape(-1,3)
                if name in {'head','hair','headwear','glasses','earrings','hair_uncovered','glasses_uncovered'}:
                    region = name if uncovered else 'head'
                    sections[region].append((material,position,normal,uv,faces,name,None,None))
                    continue
                joint_ids = self.accessor(a['JOINTS_0'])
                weights = self.accessor(a['WEIGHTS_0'])
                lookup = self.regions
                names = sorted(set(lookup))
                scores = np.zeros((len(faces),len(names)),dtype=np.float32)
                regions = np.array([names.index(region) for region in lookup])
                for corner in faces.T:
                    for channel in range(4):
                        scores[np.arange(len(faces)),regions[joint_ids[corner,channel]]] += weights[corner,channel]
                selected = np.argmax(scores,axis=1)
                for region_index in np.unique(selected):
                    sections[names[region_index]].append(
                        (material,position,normal,uv,faces[selected==region_index],name,joint_ids,weights))
        return sections


def region_for_joint(joint):
    for side in ('Left','Right'):
        if not joint.startswith(side):
            continue
        suffix = joint[len(side):]
        part = {'Shoulder':'arm','UpperArm':'arm','LowerArm':'forearm',
                'UpperLeg':'thigh','LowerLeg':'leg','Foot':'foot','Toes':'foot'}.get(suffix,'hand')
        return side.lower()+'_'+part
    return 'butt' if joint=='Hips' else 'torso'


def to_rig(avatar,region,points):
    hips = avatar.origins['Hips']
    if region=='butt':
        return (points-hips)[:,[1,2,0]]*SCALE
    if region=='torso':
        return (points-hips)[:,[1,2,0]]*SCALE-[68,0,0]
    if region=='head':
        return (points-avatar.origins['Head'])[:,[1,2,0]]*SCALE+[10,1,0]

    side,part = region.split('_')
    joint = {'arm':'UpperArm','forearm':'LowerArm','hand':'Hand',
             'thigh':'UpperLeg','leg':'LowerLeg','foot':'Foot'}[part]
    origin = avatar.origins[side.title()+joint]
    transformed = (points-origin) @ bone_basis(region) * SCALE
    if part in {'arm','forearm','hand'}:
        next_joint,length = {'arm':('LowerArm',65),'forearm':('Hand',60),'hand':(None,None)}[part]
        if next_joint:
            reach = abs(avatar.origins[side.title()+next_joint][0]-origin[0])
            transformed[:,0] *= length/(reach*SCALE)
        return transformed

    next_joint,length = {'thigh':('LowerLeg',89),'leg':('Foot',67),'foot':(None,None)}[part]
    if next_joint:
        reach = abs(avatar.origins[side.title()+next_joint][1]-origin[1])
        transformed[:,0] *= length/(reach*SCALE)
    return transformed


def texture_resource(image):
    width, height = image.size
    data = image.convert('RGBA').tobytes()
    # Ghostship uploads RGBA8888 while the display list still describes its
    # original 32x32 RGBA5551 tile. The horizontal factor is measured in bytes.
    stride_scale = (width * 4) / (SIZE * 2)
    height_scale = height / SIZE
    metadata = struct.pack('<4I2fI', 1, width, height, 1, stride_scale, height_scale, len(data))
    return header(b'XETO', 1) + metadata + data


def combine(tex):
    # F3D RGB = texture * vertex shade; alpha follows Mario's render state.
    a,c,d = (1,4,7) if tex else (15,31,4)
    return (0xfc000000 | a<<20 | c<<15 | 7<<12 | 7<<9 | a<<5 | c,
            15<<28 | 15<<24 | 7<<21 | 7<<18 | d<<15 | 7<<12 | 5<<9 | d<<6 | 7<<3 | 5)


def words(*commands):
    return b''.join(struct.pack('<II',*command) for command in commands)


def link(command,offset,path):
    key = path_hash(path)
    return words((command,offset),(key>>32,key&0xffffffff))


def bone_basis(region):
    axes = np.eye(3, dtype=int)
    if region in ('butt', 'torso', 'head'):
        return axes[:, [1, 2, 0]]
    side, part = region.split('_')
    if part in ('arm', 'forearm', 'hand'):
        sign = 1 if side == 'left' else -1
        return axes[:, [0, 2, 1]] * [sign, 1, -sign]
    # Mario's leg extends along +X and faces along -Y in bone space.
    return axes[:, [1, 2, 0]] * [-1, -1, 1]


def c_array(values):
    return '{' + ','.join(map(str, values)) + '}'


GAIT_CLIPS = {'C3': False, 'C4': False, 'C5': False,
              '48': True, '72': True, '92': True, 'CA': True}
# Skid, skidding to a stop, and the starting pipe's jump, landing, and look-up.
SHOE_ONLY_CLIPS = {'0F': 'limit', '10': 'settle', '4D': 'limit',
                   '4E': 'settle', 'C2': 'level'}
# Rotation channels follow the geometry tree, including its non-drawing joints.
ANIM_PARENTS = (-1, 0, 1, 2, 2, 4, 5, 6, 2, 8, 9, 10, 1, 12, 13, 14, 1, 16, 17, 18)
ANGLE_UNIT = 2 * np.pi / 65536
DRAW_JOINTS = {
    2: 'torso', 3: 'head',
    5: 'left_arm', 6: 'left_forearm', 7: 'left_hand',
    9: 'right_arm', 10: 'right_forearm', 11: 'right_hand',
    13: 'left_thigh', 14: 'left_leg', 15: 'left_foot',
    17: 'right_thigh', 18: 'right_leg', 19: 'right_foot',
}


def rotation(angles):
    sx, sy, sz = np.sin(angles * ANGLE_UNIT)
    cx, cy, cz = np.cos(angles * ANGLE_UNIT)
    return np.array([[cy*cz, cy*sz, -sy],
                     [sx*sy*cz-cx*sz, sx*sy*sz+cx*cz, sx*cy],
                     [cx*sy*cz+sx*sz, cx*sy*sz-sx*cz, cx*cy]])


def rotation_channels(matrix):
    cy = np.hypot(matrix[0, 0], matrix[0, 1])
    pitch = np.arctan2(-matrix[0, 2], cy)
    if cy < 1e-8:
        roll = np.arctan2(-matrix[2, 1], matrix[1, 1])
        yaw = 0
    else:
        roll = np.arctan2(matrix[1, 2], matrix[2, 2])
        yaw = np.arctan2(matrix[0, 1], matrix[0, 0])
    return (np.rint(np.array([roll, pitch, yaw]) / ANGLE_UNIT).astype(int) + 32768) % 65536 - 32768


def aim_axis(matrix, row, direction):
    source = matrix[row]
    length = np.linalg.norm(direction)
    if length < 1e-8:
        return matrix
    halfway = source + direction / length
    size = halfway @ halfway
    if size < 1e-8:
        return matrix
    reflected = matrix - 2 * (matrix @ source)[:, None] * source
    return reflected - 2 * (reflected @ halfway)[:, None] * halfway / size


def grounded_shoe(matrix, hips_to_object, motion=1):
    # Object Y is up and Z is forward. Work outside the rotated pelvis so
    # leaning into a run can't turn a safe ankle angle into a vertical sole.
    toe = -matrix[1] @ hips_to_object
    raw_pitch = np.arcsin(np.clip(toe[1], -1, 1))
    pitch_limit = np.deg2rad(22 if raw_pitch > 0 else 28)
    pitch = motion * pitch_limit * np.tanh(raw_pitch / pitch_limit)
    yaw_limit = np.deg2rad(16)
    yaw = yaw_limit * np.tanh(np.arctan2(toe[0], max(.25, toe[2])) / yaw_limit)
    toe = np.array([np.cos(pitch)*np.sin(yaw), np.sin(pitch), np.cos(pitch)*np.cos(yaw)])
    right = np.array([np.cos(yaw), 0, -np.sin(yaw)])
    down = np.cross(-toe, right)
    return np.array([down, -toe, right]) @ hips_to_object.T


def quaternion_basis(quaternion):
    x, y, z, w = quaternion / np.linalg.norm(quaternion)
    return np.array([[1-2*(y*y+z*z), 2*(x*y+z*w), 2*(x*z-y*w)],
                     [2*(x*y-z*w), 1-2*(x*x+z*z), 2*(y*z+x*w)],
                     [2*(x*z+y*w), 2*(y*z-x*w), 1-2*(x*x+y*y)]])


def avatar_standing_pose(avatar):
    idle_names = {'just... standing around', 'idle', 'genericidle'}
    idle = next((clip for clip in avatar.doc.get('animations', [])
                 if clip.get('name', '').casefold() in idle_names), None)
    if idle is None:
        return {}
    rotations = {}
    for channel in idle['channels']:
        target = channel['target']
        if target['path'] != 'rotation':
            continue
        sampler = idle['samplers'][channel['sampler']]
        first_key = int(sampler.get('interpolation') == 'CUBICSPLINE')
        rotations[target['node']] = avatar.accessor(sampler['output'])[first_key].astype(float)
    nodes = avatar.doc['nodes']
    indices = {node['name']: i for i, node in enumerate(nodes)}
    parents = {child: i for i, node in enumerate(nodes) for child in node.get('children', [])}

    def global_basis(node):
        quaternion = rotations.get(node, np.asarray(nodes[node].get('rotation', [0, 0, 0, 1])))
        local = quaternion_basis(quaternion)
        return local @ global_basis(parents[node]) if node in parents else local

    hips_inverse = global_basis(indices['Hips']).T
    root_basis = bone_basis('butt')
    result = {}
    for bone, region in DRAW_JOINTS.items():
        joint = RIG[region][1] or 'Chest'
        if joint in indices:
            relative = global_basis(indices[joint]) @ hips_inverse
            result[bone] = bone_basis(region).T @ relative @ root_basis
    return result


def fit_gait(data, moving, standing_pose, shoe_mode=None):
    # Leave the preamble, root motion, playback limits and untouched tracks intact.
    if data[4:8] != b'MINA':
        raise ValueError('Expected a Ghostship animation resource.')
    _, _, _, _, frames, joints, _, index_size = struct.unpack_from('<6hQI', data, 64)
    if joints != len(ANIM_PARENTS) or index_size != 6 * (joints + 1) or frames <= 0:
        raise ValueError('Unexpected Mario animation structure.')
    indices_end = 88 + index_size * 2
    indices = np.frombuffer(data, '<u2', index_size, 88).reshape(-1, 2).copy()
    count, = struct.unpack_from('<I', data, indices_end)
    values = np.frombuffer(data, '<i2', count, indices_end + 4)
    idle = standing_pose if not moving and shoe_mode is None else {}
    if shoe_mode:
        edited = [15, 19]
    else:
        edited = sorted(idle) if idle else [5, 6, 9, 10, 13, 14, 15, 17, 18, 19]
    tracks = np.empty((len(edited), 3, frames), dtype='<i2')
    for frame in range(frames):
        channel = values[indices[:, 1] + np.minimum(frame, indices[:, 0] - 1)]
        angles = channel.reshape(-1, 3)[1:]
        relative = [rotation(angles[0]), np.eye(3)]
        for bone in range(2, joints):
            relative.append(rotation(angles[bone]) @ relative[ANIM_PARENTS[bone]])
        corrected = relative.copy()
        if shoe_mode:
            hips_to_object = rotation(angles[1]) @ rotation(angles[0])
            motion = 1
            if shoe_mode == 'level':
                motion = 0
            elif shoe_mode == 'settle':
                remaining = min(1, (frames - 1 - frame) / max(1, frames // 3))
                motion = remaining**2 * (3 - 2*remaining)
            for foot in edited:
                corrected[foot] = grounded_shoe(relative[foot], hips_to_object, motion)
        elif idle:
            # Convert the exported standing pose into Mario's joint frames.
            for bone in range(2, joints):
                parent = ANIM_PARENTS[bone]
                corrected[bone] = (idle[bone] if bone in idle else
                                   rotation(angles[bone]) @ corrected[parent])
        else:
            hips_to_object = rotation(angles[1]) @ rotation(angles[0])
            for arm, thigh, shin, foot in ((5, 13, 14, 15), (9, 17, 18, 19)):
                down, forward, outward = relative[arm][0]
                corrected[arm] = aim_axis(relative[arm], 0, np.array([down-.10, forward, outward*.72]))
                for bone in (thigh, shin):
                    down, forward, outward = relative[bone][0]
                    direction = np.array([down-.12*moving, forward*(1-.23*moving), outward*.20])
                    if moving and bone == thigh and direction[1] > 0:
                        # A forward swing should still point down from the hip.
                        direction[0] = min(direction[0], -direction[1] / np.tan(np.deg2rad(51)))
                    corrected[bone] = aim_axis(relative[bone], 0, direction)
                if moving:
                    corrected[foot] = grounded_shoe(relative[foot], hips_to_object)
                else:
                    toe_up, toe_forward, toe_out = relative[foot][1]
                    corrected[foot] = aim_axis(relative[foot], 1, np.array([toe_up, toe_forward, toe_out*.34]))
        for i, bone in enumerate(edited):
            parent = ANIM_PARENTS[bone]
            tracks[i, :, frame] = rotation_channels(corrected[bone] @ corrected[parent].T)

    if count + tracks.size > 65536:
        raise ValueError('The adjusted animation exceeds Ghostship’s track index range.')
    for i, bone in enumerate(edited):
        first = (bone + 1) * 3
        indices[first:first+3, 0] = frames
        indices[first:first+3, 1] = count + (3*i + np.arange(3)) * frames
    return (data[:88] + indices.tobytes() + struct.pack('<I', count + tracks.size)
            + values.tobytes() + tracks.tobytes())


def write_skin(avatar, resources, draws, bindings):
    source = []
    source.append('enum { BONE_COUNT = %d, LEFT_FOOT = %d, RIGHT_FOOT = %d };' %
                  (len(RIG), BONE_IDS['left_foot'], BONE_IDS['right_foot']))
    source.append('static const Bone bones[BONE_COUNT] = {')
    origins = {
        region: np.rint((avatar.origins[joint] - avatar.origins['Hips']) * SCALE).astype(int)
        if joint else np.array([0, 68, 0])
        for region, (_, joint) in RIG.items()
    }
    for region, (parent, _) in RIG.items():
        center = origins[region]
        offset = (center - origins[parent]) @ bone_basis(parent) if parent else center
        basis = c_array(c_array(row) for row in bone_basis(region))
        source.append(c_array((BONE_IDS.get(parent, -1), c_array(center), c_array(offset), basis)) + ',')
    source += ['};', 'static Draw draws[] = {']
    source.extend(f'{{"__OTR__{path}",{BONE_IDS[region]},0}},' for path, region in draws)
    source.append('};')
    for index, (_, vertices) in enumerate(bindings):
        source.append(f'static const BindVertex vertices_{index}[] = {{')
        source.extend(c_array(map(c_array, vertex)) + ',' for vertex in vertices)
        source.append('};')
    source.append('static Batch batches[] = {')
    source.extend(f'{{"__OTR__{path}",{len(vertices)},vertices_{index},0}},'
                  for index, (path, vertices) in enumerate(bindings))
    source.append('};')
    template = Path(__file__).with_name('skin.c').read_text(encoding='utf-8')
    resources['dist/skin.c'] = template.replace('/* GENERATED RIG DATA */', '\n'.join(source))
    resources['build.gen'] = 'dist/skin.c\n'
    resources['manifest.json'] = json.dumps({
        'name': 'SteamBoy Avatar', 'version': '2.3.1', 'main': 'build.gen',
        'description': 'Play as your SteamBoy avatar with a continuous, animated mesh.',
    })


def display_list(name,avatar,region,parts,resources,bindings):
    dl = b'\x01'+b'\xff'*7
    dl += link(0x33000000,0xbeefbeef,name)
    dl += words((0xe7000000,0),(0xb6000000,0x000e3000))
    lookup = np.array([BONE_IDS[region] for region in avatar.regions])
    for index,(material,position,normal,uv,faces,_,joints,weights) in enumerate(parts):
        texture = f'{CUSTOM}texture_{material}'
        if texture not in resources:
            resources[texture] = texture_resource(avatar.texture(material))
        dl += words((0xe7000000,0),combine(True),(0xbb000001,0xffffffff))
        dl += link(0x20100000,0,texture)
        dl += words((0xf5100000,0x07000000),(0xe6000000,0),(0xf3000000,0x073ff100),
                    (0xe7000000,0),(0xf5101000,0x00094250),(0xf2000000,0x0007c07c))
        verts = np.rint(to_rig(avatar,region,position)).astype(np.int16)
        bind = np.rint((position - avatar.origins['Hips']) * SCALE).astype(np.int16)
        if joints is None:
            bone_ids = np.full((len(position), 4), BONE_IDS['head'])
            influence = np.tile([255, 0, 0, 0], (len(position), 1))
        else:
            bone_ids = lookup[joints]
            influence = np.rint(np.clip(weights, 0, 1) * 255).astype(np.uint8)
        coords = np.rint(np.clip(uv,0,1)*(SIZE*32-1)).astype(np.int16)
        light = np.clip(.84+normal@np.array([.06,.08,.05]),.68,1)
        shade = np.rint(light*255).astype(np.uint8)
        # F3D's single-triangle command can address up to 16 cached vertices.
        for start in range(0,len(faces),5):
            batch = faces[start:start+5]
            used, remap = np.unique(batch,return_inverse=True)
            vertex_path = f'{name}/v{index}_{start}'
            payload = bytearray(header(b'XTVO')+struct.pack('<I',len(used)))
            for vertex in used:
                payload += struct.pack('<3hH2h4B',*verts[vertex],0,*coords[vertex],*[shade[vertex]]*3,255)
            resources[vertex_path] = payload
            bindings.append((vertex_path, [(bind[i], verts[i], bone_ids[i], influence[i]) for i in used]))
            dl += link(0x32000000|(len(used)<<12)|(len(used)<<1),0,vertex_path)
            for a,b,c in remap.reshape(-1,3):
                dl += words((0xbf000000,(int(a)*10<<16)|(int(b)*10<<8)|(int(c)*10)))
    dl += words((0xe7000000,0),(0xbb000000,0xffffffff),combine(False),
                (0xb7000000,0x00022000),(0xb8000000,0))
    return header(b'TLDO')+dl


def mario_region(path):
    name = re.sub(r'(^|_)(metal|medium_poly|low_poly)(?=_)','',path.removeprefix(MARIO)).removeprefix('_')
    name = name.removeprefix('mario_')
    if re.match(r'cap_(on|off)(?:_eyes_\w+|_shared_dl)?$',name):
        return 'head','cap_off' in name
    if re.fullmatch(r'(butt|torso)(?:_shared_dl)?',name):
        return name.removesuffix('_shared_dl'),False
    match = re.fullmatch(r'(left|right)_(arm|forearm|thigh|leg|foot|hand)(?:_closed|_open|_peace|_cap)?(?:_shared_dl)?',name)
    return ('_'.join(match.groups()),False) if match else None


def build(source,archive,destination):
    avatar = Avatar(source)
    sections = avatar.sections()
    covered = sections['head']
    extras = avatar.doc.get('extras',{})
    uncovered_hair = (sections['hair_uncovered'] if extras.get('steamboyUncoveredHair')
                      else [p for p in covered if p[5]=='hair'])
    uncovered_glasses = (sections['glasses_uncovered'] if extras.get('steamboyUncoveredGlasses')
                         else [p for p in covered if p[5]=='glasses'])
    uncovered = [p for p in covered if p[5] not in {'hair','headwear','glasses'}]+uncovered_hair+uncovered_glasses
    resources = {}
    built = {}
    draws, bindings = [], []
    standing_pose = avatar_standing_pose(avatar)
    with zipfile.ZipFile(archive) as base:
        for clip, moving in GAIT_CLIPS.items():
            path = f'assets/anims/anim_{clip}'
            resources[path] = fit_gait(base.read(path), moving, standing_pose)
        for clip, shoe_mode in SHOE_ONLY_CLIPS.items():
            path = f'assets/anims/anim_{clip}'
            resources[path] = fit_gait(base.read(path), False, {}, shoe_mode)
        marker = base.read(MARIO+'mario_butt')[80:88]
        if marker != struct.pack('<II',path_hash(MARIO+'mario_butt')>>32,path_hash(MARIO+'mario_butt')&0xffffffff):
            raise ValueError('The Ghostship asset archive uses an unsupported display-list format.')
        for path in base.namelist():
            if not path.startswith(MARIO) or not (target := mario_region(path)):
                continue
            reference = base.read(path)
            if reference[4:8]!=b'TLDO':
                continue
            region,cap_off = target
            if target not in built:
                variant = region+('_uncovered' if cap_off else '')
                parts = (uncovered if cap_off else covered) if region=='head' else sections[region]
                if not parts:
                    raise ValueError(f'The avatar has no geometry for {region}.')
                internal = CUSTOM+variant
                resources[internal] = display_list(internal,avatar,region,parts,resources,bindings)
                built[target] = internal
            dl = b'\x01'+b'\xff'*7+link(0x33000000,0xbeefbeef,path)
            dl += link(0x31000000,0,built[target])+words((0xb8000000,0))
            resources[path] = header(b'TLDO')+dl
            draws.append((path, region))
    if len(built) != 16:
        raise ValueError(f'Ghostship archive did not expose all player sections ({len(built)} found).')
    write_skin(avatar, resources, draws, bindings)
    destination.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=destination.parent,suffix='.pending',delete=False) as file:
        temporary = Path(file.name)
    try:
        with zipfile.ZipFile(temporary,'w',zipfile.ZIP_DEFLATED) as mod:
            for name,data in resources.items():
                mod.writestr(name,data)
        with zipfile.ZipFile(temporary) as mod:
            if mod.testzip() or len(mod.namelist())!=len(resources):
                raise OSError('The avatar archive failed its integrity check.')
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)
    print(f'Wrote {sum(path.startswith(MARIO) for path in resources)} player model overrides to {destination}')


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('avatar',type=Path)
    parser.add_argument('game_archive',type=Path)
    parser.add_argument('output',type=Path)
    args = parser.parse_args()
    build(args.avatar,args.game_archive,args.output)
