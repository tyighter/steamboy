"""Build the texture animation used by the game's existing face states."""

import hashlib
import json
from pathlib import Path
import subprocess

TEXTURES = {
    'happy': 'SBFace_Happy',
    'focused': 'SBFace_Focused',
    'surprised': 'SBFace_Surprised',
    'overheated': 'SBFace_Overheated',
    'shivering': 'SBFace_Shivering',
}
MANUAL_PRESETS = ('Steamboy Face - Happy', 'Steamboy Face - Focused', 'Steamboy Face - Surprised')
RESOURCE = 'Model/Player_Animation.anim.bfres.zs'


def build_face_animation(kit, romfs, stage, output, cache):
    textures = {key:name for key,name in TEXTURES.items() if (output/'TexToGo'/f'{name}.txtg').is_file()}
    if not textures:
        return
    neutral, = (output/'TexToGo').glob('SteamBoy_Face*.txtg')
    textures['neutral'] = neutral.stem

    import oead
    import zstandard as zstd

    rows = {row['path']:row for row in json.loads((romfs/'index.json').read_bytes())['files']}
    with (romfs/'romfs.bin').open('rb') as stream:
        def read(path):
            row = rows[path]
            stream.seek(row['offset'])
            return stream.read(row['size'])

        packed = read(RESOURCE)
        dictionary_id = zstd.get_frame_parameters(packed).dict_id
        dictionaries = oead.Sarc(zstd.ZstdDecompressor().decompress(read('Pack/ZsDic.pack.zs')))
    dictionary = None
    if dictionary_id:
        for member in dictionaries.get_files():
            candidate = zstd.ZstdCompressionDict(bytes(member.data))
            if candidate.dict_id() == dictionary_id:
                dictionary = candidate
                break
        if dictionary is None:
            raise ValueError('The player animation compression dictionary is missing.')

    compiled = kit/'converter'
    if not (compiled/'FaceAnimation.dll').is_file():
        compiled = kit/'face-animation-cache/bin'
    signature = hashlib.sha256(packed)
    bindings = json.dumps(textures,sort_keys=True).encode()
    for data in (bindings, (compiled/'FaceAnimation.dll').read_bytes(),
                 (kit/'converter/BfresLibrary.dll').read_bytes()):
        signature.update(data)
    cache.mkdir(exist_ok=True)
    cached = cache/f'{signature.hexdigest()}.zs'
    destination = output/RESOURCE
    if cached.is_file():
        destination.write_bytes(cached.read_bytes())
        return
    work = stage/'face-animation'
    work.mkdir()
    source, target, routes = work/'stock.bfres',work/'patched.bfres',work/'textures.json'
    source.write_bytes(zstd.ZstdDecompressor(dict_data=dictionary).decompress(packed))
    routes.write_bytes(bindings)
    subprocess.run(['dotnet',str(compiled/'FaceAnimation.dll'),str(source),str(target),str(routes)],check=True)
    destination.write_bytes(zstd.ZstdCompressor(dict_data=dictionary,level=10).compress(target.read_bytes()))
    temporary = cached.with_suffix('.pending')
    temporary.write_bytes(destination.read_bytes())
    temporary.replace(cached)
