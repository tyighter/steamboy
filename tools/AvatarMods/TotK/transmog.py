"""Build the armor appearance overrides from the installed 1.4.3 RomFS."""
import json
from pathlib import Path
import re

import oead
import zstandard as zstd

ARMOR = re.compile(r'Armor_\d+_(Head|Upper|Lower)(?:_[A-Z])?')
DONORS = {'Head':'Armor_001_Head','Upper':'Armor_1043_Upper','Lower':'Armor_1043_Lower'}
ACTOR_EXT = '.engine__actor__ActorParam.bgyml'
ARMOR_EXT = '.game__component__ArmorParam.bgyml'
VISUAL_KEYS = ('CalcSkinColorAS','CalcSkinZonauAS','HiddenMaterialGroupList',
               'HideMaterialGroupNameList','HeadEarBoneOffset','HeadMantleType',
               'RequestMantlePattern','UpperUseMantleType','WindEffectMesh','WindEffectScale')
COMPONENTS = ('ASInfoRef','ASRef','AnimationRef','ActorPositionCalculatorRef','PhysicsRef',
              'SameBoneModelBindRef','ColorVariationRef')
DEPENDENCY_DIRS = ('AS/', 'Component/ASInfo/', 'Component/AnimationParam/',
                   'Component/ActorPositionCalculatorParam/', 'Component/Physics/',
                   'Component/SameBoneModelBindParam/', 'Component/ColorVariationParam/', 'Phive/')
TOTAL_MOD = 'Steamboy Link Total'


def read_byml(raw):
    # These armor members use the node layout already supported by oead's v4 reader.
    assert raw[:4] == b'YB\x07\0'
    return oead.byml.from_binary(raw[:2] + b'\x04' + raw[3:])


def write_byml(value):
    data = bytes(oead.byml.to_binary(value, False, 4))
    return data[:2] + b'\x07' + data[3:]


def actor_name(name):
    return f'Actor/{name}{ACTOR_EXT}'


def armor_name(name):
    return f'Component/ArmorParam/{name}{ARMOR_EXT}'


def actor_table_owner(game, path):
    config = (game/'totk.ini').read_text(encoding='utf-8') if (game/'totk.ini').is_file() else ''
    def names(key):
        match = re.search(rf'(?m)^{key}[ \t]*=[ \t]*([^\r\n]*)', config)
        return [part.strip() for part in match[1].split('|') if part.strip()] if match else []

    mods = game/'mods'
    ordered = names('mods_order')
    if mods.is_dir():
        ordered += sorted(entry.name for entry in mods.iterdir() if entry.is_dir() and entry.name not in ordered)
    disabled = set(names('mods_disabled'))
    return next((name for name in ordered if name != TOTAL_MOD and name not in disabled and
                 (mods/name/'RomFS'/path).is_file()), None)


def update_preview_table(game, output, path, stock, dictionary, replacements):
    owner = actor_table_owner(game, path)
    raw = (game/'mods'/owner/'RomFS'/path).read_bytes() if owner else stock
    no_dict = zstd.ZstdDecompressor()
    try:
        decoded = no_dict.decompress(raw)
    except zstd.ZstdError:
        decoded = zstd.ZstdDecompressor(dict_data=dictionary).decompress(raw)
    table = read_byml(decoded)
    changed = set()
    for actor in table:
        name = actor['__RowId']
        if name not in replacements:
            continue
        actor['ModelProjectName'], actor['FmdbName'] = replacements[name]
        for field in ('ModelVariationFmabName', 'ModelVariationFmabFrame'):
            if field in actor:
                del actor[field]
        changed.add(name)
    if changed != replacements.keys():
        raise ValueError(f'Outfit actors missing from ActorInfo: {sorted(replacements.keys() - changed)}')
    dest = output/path
    dest.parent.mkdir(parents=True, exist_ok=True)
    payload = zstd.ZstdCompressor(dict_data=dictionary, level=8).compress(write_byml(table))
    dest.write_bytes(payload)
    print(f'Inventory and gameplay model references agree for {len(changed)} armor actors.')


def generate(romfs, output, *, starter_shirt_only=False, replacements=None, long_right_sleeves=(),
             fitted_scalp_actors=(), uncovered_actors=()):
    # None applies to every upper piece when they all share the same exported shirt.
    paths = {row['path']:row for row in json.loads((romfs/'index.json').read_bytes())['files']}
    with (romfs/'romfs.bin').open('rb') as stream:
        def read(path):
            row=paths[path]
            stream.seek(row['offset'])
            return stream.read(row['size'])

        dictionary_archive=oead.Sarc(zstd.ZstdDecompressor().decompress(read('Pack/ZsDic.pack.zs')))
        dictionary=zstd.ZstdCompressionDict(bytes(dictionary_archive.get_file('pack.zsdic').data))
        decompress=zstd.ZstdDecompressor(dict_data=dictionary)
        compress=zstd.ZstdCompressor(dict_data=dictionary,level=8)

        def archive(name):
            return oead.Sarc(decompress.decompress(read(f'Pack/Actor/{name}.pack.zs')))

        if replacements is not None:
            replacements = dict(replacements)
            covered_sleeves = set(long_right_sleeves)
            fitted_scalp_actors = set(fitted_scalp_actors)
            uncovered_actors = set(uncovered_actors)
            for base_name, model in list(replacements.items()):
                name = base_name
                seen = set()
                while name not in seen:
                    seen.add(name)
                    stock = archive(name)
                    params = stock.get_file(armor_name(name))
                    if params is None:
                        break
                    next_rank = read_byml(bytes(params.data)).get('NextRankActor', '')
                    next_name = Path(next_rank).name.split('.', 1)[0]
                    if not ARMOR.fullmatch(next_name) or next_name in replacements:
                        break
                    replacements[next_name] = model
                    for group in (covered_sleeves, fitted_scalp_actors, uncovered_actors):
                        if base_name in group:
                            group.add(next_name)
                    name = next_name
            long_right_sleeves = covered_sleeves

        donors={}
        for slot,name in DONORS.items():
            pack=archive(name)
            members={f.name:bytes(f.data) for f in pack.get_files()}
            components=read_byml(members[actor_name(name)])['Components']
            model_info=read_byml(members[components['ModelInfoRef'][1:]])
            if '$parent' in model_info:
                del model_info['$parent']
            # Lower is a child in retail. Its parent supplies the dye animations.
            if slot == 'Upper':
                model_info['FmdbName'] = 'Armor_SBoy_RaulSkin_Upper'
                model_info['ModelProjectName'] = 'Armor_SBoy'
                if 'ModelVariationAnims' in model_info:
                    del model_info['ModelVariationAnims']
            if 'ModelVariationAnims' not in model_info and slot=='Lower':
                upper_components=donors['Upper'][0]
                upper_members=donors['Upper'][1]
                upper_model=read_byml(upper_members[upper_components['ModelInfoRef'][1:]])
                model_info['ModelVariationAnims']=upper_model['ModelVariationAnims']
            core=read_byml(members[armor_name(name)])
            donors[slot]=(components,members,model_info,core)

        built=set()
        for path in paths:
            if not path.startswith('Pack/Actor/') or not path.endswith('.pack.zs'):
                continue
            name=Path(path).name.removesuffix('.pack.zs')
            match=ARMOR.fullmatch(name)
            if match is None:
                continue
            slot=match[1]
            if replacements is not None and name not in replacements:
                continue
            if starter_shirt_only and name != DONORS['Upper']:
                continue
            components,members,model_info,appearance=donors[slot]
            # Link Total trousers are skinned to the leg bones. Only Archaic
            # Legwear owns the skirt cloth rig and its runtime dependencies.
            keep_lower_components = replacements is not None and slot == 'Lower'
            if replacements is not None:
                project,model=replacements[name]
                # Read a fresh copy so another armor piece cannot inherit this redirect.
                model_info=read_byml(write_byml(model_info))
                model_info['ModelProjectName']=project
                model_info['FmdbName']=model
                if 'ModelVariationAnims' in model_info:
                    del model_info['ModelVariationAnims']
            pack=archive(name)
            writer=oead.SarcWriter.from_sarc(pack)
            actor_entry=actor_name(name)
            if actor_entry not in writer.files:
                raise ValueError(f'{name} has no root actor parameters')
            # RomFS registers pack members by path. Sharing the slot name across
            # outfits lets the first loaded set supply ModelInfo for the others.
            model_key=f'SteamboyTotal_{name}' if replacements is not None else f'SteamboyTransmog_{slot}'
            model_entry=f'Component/ModelInfo/{model_key}.engine__component__ModelInfo.bgyml'
            model_data=write_byml(model_info)
            if replacements is None:
                writer.files[model_entry]=model_data
            if not keep_lower_components and name not in uncovered_actors:
                for member,data in members.items():
                    if member.startswith(DEPENDENCY_DIRS):
                        writer.files[member]=data
            if replacements is not None and name == 'Armor_1151_Head':
                # The Hair Band shares the game's default head parameters.
                # Give its appearance overrides a private copy.
                actor=read_byml(bytes(writer.files[actor_entry]))
                params=actor['Components']
                original=params['ArmorRef'].removeprefix('?')
                private=armor_name(name)
                writer.files[private]=writer.files[original]
                params['ArmorRef']='?'+private
                writer.files[actor_entry]=write_byml(actor)

            expected_models = {}
            for entry in list(writer.files.keys()):
                leaf=Path(entry).name
                if entry.startswith('Actor/') and leaf.endswith(ACTOR_EXT):
                    member_name=leaf.removesuffix(ACTOR_EXT)
                    actor_match=ARMOR.fullmatch(member_name)
                    if actor_match and actor_match[1]==slot:
                        if replacements is not None and member_name not in replacements:
                            continue
                        actor=read_byml(bytes(writer.files[entry]))
                        if 'Components' not in actor:
                            actor['Components']=oead.byml.Hash()
                        params=actor['Components']
                        redirect = model_entry
                        if replacements is not None:
                            # Keep the runtime's stock path for models owned by this
                            # actor. Upgrade packs also embed their unupgraded actor.
                            # Each embedded actor must receive its own redirect.
                            stock_model=params.get('ModelInfoRef','').removeprefix('?')
                            if Path(stock_model).name.startswith(member_name+'.'):
                                redirect=stock_model
                            else:
                                redirect=f'Component/ModelInfo/SteamboyTotal_{member_name}.engine__component__ModelInfo.bgyml'
                            project,model=replacements[member_name]
                            member_info=read_byml(model_data)
                            member_info['ModelProjectName']=project
                            member_info['FmdbName']=model
                            expected_models[redirect]=write_byml(member_info)
                        params['ModelInfoRef']='?'+redirect
                        if not keep_lower_components and member_name not in uncovered_actors:
                            for key in COMPONENTS:
                                if key in components:
                                    params[key]=components[key]
                        writer.files[entry]=write_byml(actor)
                if entry.startswith('Component/ArmorParam/') and leaf.endswith(ARMOR_EXT):
                    member_name=leaf.removesuffix(ARMOR_EXT)
                    armor_match=ARMOR.fullmatch(member_name)
                    if armor_match and armor_match[1]==slot:
                        if replacements is not None and member_name not in replacements:
                            continue
                        params=read_byml(bytes(writer.files[entry]))
                        for key in VISUAL_KEYS:
                            if key in appearance:
                                params[key]=appearance[key]
                            elif key in params:
                                del params[key]
                        if member_name in uncovered_actors:
                            for key in ('HeadMantleType','WindEffectMesh','WindEffectScale','HeadEarBoneOffset'):
                                if key in params:
                                    del params[key]
                            params['HideMaterialGroupNameList'] = oead.byml.Array(['G_Head'])
                        if slot == 'Head' and (fitted_scalp_actors is None or member_name in fitted_scalp_actors):
                            key = 'HideMaterialGroupNameList'
                            groups = list(params.get(key,()))
                            params[key] = oead.byml.Array([*groups,'G_Face_Only'])
                        if slot == 'Upper' and (long_right_sleeves is None or member_name in long_right_sleeves):
                            # The Wind Tunic hides the stock forearm and ornaments
                            # beneath its right sleeve and keeps the hand visible.
                            key = 'HideMaterialGroupNameList'
                            params[key] = oead.byml.Array([
                                'G_Upper_RaulHand_A' if group == 'G_Upper_RaulHand_Full' else group
                                for group in params[key]
                            ])
                        elif slot == 'Upper' and replacements is not None:
                            # The 1071 skin mesh has no right arm. For a short
                            # sleeve the standalone arm must supply all segments.
                            key = 'HideMaterialGroupNameList'
                            params[key] = oead.byml.Array([
                                group for group in params.get(key,()) if not group.startswith('G_Upper_RaulHand_')
                            ])
                        writer.files[entry]=write_byml(params)

            actor=read_byml(bytes(writer.files[actor_entry]))
            model_entry=actor['Components']['ModelInfoRef'].removeprefix('?')
            if replacements is not None:
                for entry,data in expected_models.items():
                    writer.files[entry]=data
                model_data=expected_models[model_entry]
            _,raw=writer.write()
            payload=compress.compress(bytes(raw))
            check=oead.Sarc(decompress.decompress(payload))
            assert bytes(check.get_file(model_entry).data)==model_data
            dest=output/path
            dest.parent.mkdir(parents=True,exist_ok=True)
            dest.write_bytes(payload)
            built.add(name)
        if replacements is not None:
            if built != replacements.keys():
                raise ValueError(f'Outfit actors missing from this game build: {sorted(replacements.keys() - built)}')
            table_path = next(path for path in paths if path.startswith('RSDB/ActorInfo.Product.') and path.endswith('.rstbl.byml.zs'))
            table_dictionary = zstd.ZstdCompressionDict(bytes(dictionary_archive.get_file('zs.zsdic').data))
            update_preview_table(romfs.parent, output, table_path, read(table_path), table_dictionary, replacements)
            print(f'Link Total redirects {len(built)} armor actor packs.')
        elif starter_shirt_only:
            if len(built) != 1:
                raise ValueError('The starter tunic actor is missing')
            print('Archaic Tunic uses the full sleeve rig.')
        else:
            if len(built)<500:
                raise ValueError(f'Only {len(built)} armor actor packs matched this game build')
            print(f'Transmog redirects {len(built)} armor actor packs.')

