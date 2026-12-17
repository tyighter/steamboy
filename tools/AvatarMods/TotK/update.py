"""Build the three SteamBoy avatar mods from the main GLB and any saved outfit exports."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import json
import msvcrt
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
SCRIPTS = Path(__file__).resolve().parent
DEFAULT_SOURCE = SCRIPTS.parents[2] / 'library-data/runtime/horizon-avatar.glb'
MODS = ('Steamboy Link', 'Steamboy Transmog', 'Steamboy Link Total')
from outfits import SETS, outfit_actors
from face_presets import MANUAL_PRESETS, build_face_animation


def file_hash(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()


def game_running():
    command = ["powershell.exe","-NoProfile","-NonInteractive","-Command",
               "if (Get-Process -Name totk -ErrorAction SilentlyContinue) { exit 1 }"]
    return subprocess.run(command,check=False,creationflags=subprocess.CREATE_NO_WINDOW).returncode != 0


def prepare_mod_config(game, backups, total, *, link_total_only=False):
    path = game/'totk.ini'
    if not path.is_file():
        return None
    original = path.read_bytes()
    text = original.decode('utf-8')
    from transmog import TOTAL_MOD, actor_table_owner
    table = next((total/'RSDB').glob('ActorInfo.Product.*.rstbl.byml.zs'),None)
    owner = actor_table_owner(game, f'RSDB/{table.name}') if table else None
    installed = {name for name in MODS if (game/'mods'/name/'RomFS').is_dir()}
    for key in ('mods_order','mods_disabled'):
        line = re.compile(rf'(?m)^({key}[^\S\r\n]*=[^\S\r\n]*)([^\r\n]*)')
        match = line.search(text)
        if match:
            previous = match[2].split('|')
            values = previous if link_total_only else [name for name in previous if name.strip() not in MANUAL_PRESETS]
            if key == 'mods_disabled' and not link_total_only:
                # A fresh installation defaults to Link Total. Leave a player's
                # existing choices in place when adding a missing variant.
                disabled = {value.strip() for value in values}
                for name in MODS:
                    if name not in installed and name not in disabled and (installed or name != MODS[-1]):
                        values.append(name)
            if key == 'mods_order' and owner:
                names = [value.strip() for value in values]
                if owner in names and (TOTAL_MOD not in names or names.index(TOTAL_MOD) > names.index(owner)):
                    values = [value for value in values if value.strip() != TOTAL_MOD]
                    values.insert(next(i for i,value in enumerate(values) if value.strip() == owner), TOTAL_MOD)
                elif TOTAL_MOD not in names:
                    values.append(TOTAL_MOD)
            text = text[:match.start(2)]+'|'.join(values)+text[match.end(2):]
    changed = text.encode('utf-8')
    if changed == original:
        return None
    backups.mkdir(parents=True,exist_ok=True)
    (backups/'totk.ini').write_bytes(original)
    return path,changed,original


def write_config(path, data):
    temporary = path.with_suffix('.steamboy.pending')
    try:
        temporary.write_bytes(data)
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def publish(kit, game, stage, inputs, *, link_total_only=False, link_variants_only=False):
    backups=kit/'backups'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
    moved=[]
    installed=[]
    names = (MODS[0], MODS[2]) if link_variants_only else MODS[-1:] if link_total_only else MODS
    scoped = link_total_only or link_variants_only
    face_menu=prepare_mod_config(game,backups,stage/MODS[-1],link_total_only=scoped)
    if face_menu:
        path,changed,_ = face_menu
        write_config(path,changed)
    try:
        for name in names:
            root=game/'mods'/name
            root.mkdir(parents=True,exist_ok=True)
            old=root/'RomFS'
            if old.exists():
                backup=backups/name/'RomFS'
                backup.parent.mkdir(parents=True,exist_ok=True)
                old.rename(backup)
                moved.append((backup,old))
            (stage/name).rename(old)
            installed.append((old,stage/name))
        for name in (() if scoped else MANUAL_PRESETS):
            old=game/'mods'/name
            if old.is_dir():
                backup=backups/name
                backup.parent.mkdir(parents=True,exist_ok=True)
                old.rename(backup)
                moved.append((backup,old))
    except OSError:
        for old,generated in reversed(installed):
            old.rename(generated)
        for backup,old in reversed(moved):
            backup.rename(old)
        if face_menu:
            path,_,original = face_menu
            write_config(path,original)
        raise
    report=('last-link-variants-build.json' if link_variants_only else
            'last-link-total-build.json' if link_total_only else 'last-build.json')
    (kit/report).write_text(json.dumps(inputs,indent=2)+'\n',encoding='utf-8')
    print(f'Updated {", ".join(names)}. Start TotK to load the new export.')


def snapshot(source, destination):
    digest=file_hash(source)
    shutil.copy2(source,destination)
    if file_hash(destination)!=digest or file_hash(source)!=digest:
        raise ValueError(f'{source.name} changed while being copied. Run the update again.')
    return digest


def build(kit, game, stage, source, outfits, transmog, animation_cache, *, include_transmog=True):
    main=stage/'avatar.glb'
    inputs={'source_sha256':snapshot(source,main), 'outfits':{}}
    assigned={}
    for slot, (actor, code) in SETS.items():
        path=outfits/f'{slot}.glb'
        if path.is_file():
            copy=stage/path.name
            inputs['outfits'][slot]=snapshot(path,copy)
            assigned[slot]=(copy,actor,code)

    def run(script, *args):
        env = os.environ.copy()
        inherited = env.get('PYTHONPATH')
        env['PYTHONPATH'] = os.pathsep.join([str(kit/'deps'), inherited] if inherited else [str(kit/'deps')])
        subprocess.run([sys.executable,str(SCRIPTS/script),*map(str,args)],check=True,env=env)

    sleeve_report = stage/'right-sleeve.txt'

    def has_long_right_sleeve(script, *args):
        run(script,*args,sleeve_report)
        return sleeve_report.read_text(encoding='utf-8') == 'long'

    link, transmog_root, total=(stage/name for name in MODS)
    long_right_sleeve = has_long_right_sleeve('build_avatar.py',main,link)
    starter = transmog.DONORS['Upper']
    if len(list((link/'Model').glob('*.bfres.mc')))!=7:
        raise ValueError('The avatar build did not produce all seven required models.')
    build_face_animation(kit,game/'romfs',stage,link,animation_cache)
    if include_transmog:
        shutil.copytree(link,transmog_root)
        scalp_report=stage/'head-scalp.txt'
        run('build_avatar.py',main,transmog_root,'--transmog-head',scalp_report)
        transmog_scalp = scalp_report.read_text(encoding='utf-8') == 'assembled'
        transmog.generate(game/'romfs',transmog_root,
                          long_right_sleeves=None if long_right_sleeve else (),
                          fitted_scalp_actors=None if transmog_scalp else ())
    scalp_report=stage/'head-scalp.txt'
    transmog.generate(game/'romfs',link,starter_shirt_only=True,
                      long_right_sleeves=(starter,) if long_right_sleeve else ())
    shutil.copytree(link,total)
    # Link Total's Archaic gear and worn hair band come only from its Starter outfit.
    for folder, patterns in {
        'Model': ('Armor_001.Armor_001_Head_*.bfres.mc', 'Armor_1043.*.bfres.mc', 'Armor_SBoy.*.bfres.mc'),
        'TexToGo': ('Armor_001_Hood_*.txtg', 'Armor_1043_*.txtg', 'Armor_SBoy_*.txtg'),
        'Pack/Actor': ('Armor_1043_Upper.pack.zs',),
    }.items():
        for pattern in patterns:
            for path in (total/folder).glob(pattern):
                path.unlink()
    run('build_avatar.py',main,total,'--total-head')
    variants={}
    long_sleeved_actors=set()
    fitted_scalp_actors=set()
    uncovered_actors=set()
    for slot,(copy, actor, code) in assigned.items():
        targets = outfit_actors(actor)
        run('outfits.py',copy,total,main,code,sleeve_report,scalp_report)
        if sleeve_report.read_text(encoding='utf-8') == 'long':
            long_sleeved_actors.add(targets['Upper'])
        head_mode = scalp_report.read_text(encoding='utf-8')
        head=f'Armor_SB{code}' if head_mode != 'uncovered' else 'Armor_999'
        head_model=f'{head}_Head_A' if head_mode != 'uncovered' else 'Armor_999_Head'
        lower=f'Armor_SBl{code}'
        upper=f'Armor_SBu{code}'
        head_actor = targets['Head']
        variants.update({
            head_actor: (head, head_model),
            targets['Lower']: (lower, f'{lower}_Lower'),
            targets['Upper']: (upper, f'{upper}_RaulSkin_Upper'),
        })
        if slot=='totk_mid':
            variants[f'{head_actor}_B']=(head, f'{head}_Head_B' if head_mode != 'uncovered' else head_model)
        if head_mode == 'assembled':
            fitted_scalp_actors.add(head_actor)
            if slot=='totk_mid':
                fitted_scalp_actors.add(f'{head_actor}_B')
        if head_mode == 'uncovered':
            uncovered_actors.add(head_actor)
            if slot=='totk_mid':
                uncovered_actors.add(f'{head_actor}_B')
    if variants:
        transmog.generate(game/'romfs',total,replacements=variants,long_right_sleeves=long_sleeved_actors,
                          fitted_scalp_actors=fitted_scalp_actors, uncovered_actors=uncovered_actors)
        for project,name in variants.values():
            if not (total/'Model'/f'{project}.{name}.bfres.mc').is_file():
                raise ValueError(f'Outfit actor targets a missing model: {name}')
    link_clothing = {actor: str(main) for actor in transmog.DONORS.values()}
    total_clothing = {}
    for copy, actor, _ in assigned.values():
        for target in outfit_actors(actor).values():
            total_clothing[target] = str(copy)
    for root, assignments in ((link, link_clothing), (total, total_clothing)):
        catalog = stage/f'{root.name}-catalog.json'
        catalog.write_text(json.dumps(assignments), encoding='utf-8')
        run('clothing_display.py',main,root,game/'romfs',catalog)
    return inputs


@contextmanager
def update_lock(kit):
    with (kit/'update.lock').open('a+b') as lock:
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError as error:
            raise ValueError('A Steamboy mod update is already running.') from error
        try:
            yield
        finally:
            lock.seek(0)
            msvcrt.locking(lock.fileno(),msvcrt.LK_UNLCK,1)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('glb',type=Path,nargs='?',default=DEFAULT_SOURCE,
                        help=f'Steamboy export (default: {DEFAULT_SOURCE})')
    parser.add_argument('--kit',type=Path,required=True,help='Installed converter kit containing donor files')
    parser.add_argument('--outfit-dir',type=Path,help='Directory containing the optional outfit GLBs')
    parser.add_argument('--stage',type=Path,help='Build to an empty directory without installing mods')
    selection = parser.add_mutually_exclusive_group()
    selection.add_argument('--link-total-only',action='store_true',help='Install only Steamboy Link Total')
    selection.add_argument('--link-variants-only',action='store_true',help='Install Steamboy Link and Link Total')
    args=parser.parse_args()
    if sys.version_info[:2] != (3,11):
        parser.error('Run with Python 3.11, which matches the bundled image libraries.')
    if not args.glb.is_file():
        parser.error(f'GLB file missing: {args.glb}')
    if shutil.which('dotnet') is None:
        parser.error('The BFRES converter requires the installed .NET 10 runtime.')
    kit=args.kit.resolve()
    if args.stage and os.environ.get('STEAMBOY_TEST_GAME'):
        os.environ['STEAMBOY_GAME_ROOT'] = os.environ['STEAMBOY_TEST_GAME']
    else:
        os.environ['STEAMBOY_GAME_ROOT'] = str(kit.parents[1])
    game=Path(os.environ['STEAMBOY_GAME_ROOT'])/'game'
    if not (kit/'donor').is_dir() or not (game/'romfs'/'index.json').is_file():
        parser.error(f'The TotK mod kit or its game RomFS is missing: {kit}')
    sys.path.insert(0,str(kit/'deps'))
    os.environ['STEAMBOY_TOTK_KIT']=str(kit)
    os.environ['PYTHONDONTWRITEBYTECODE']='1'
    import transmog
    source=args.glb.resolve()
    outfits=args.outfit_dir.resolve() if args.outfit_dir else source.parent
    include_transmog = not (args.link_total_only or args.link_variants_only)
    if args.stage:
        stage=args.stage.resolve()
        stage.mkdir(parents=True,exist_ok=True)
        if any(stage.iterdir()):
            parser.error('The staging directory must be empty.')
        build(kit,game,stage,source,outfits,transmog,stage/'face-animation-cache',include_transmog=include_transmog)
        return
    if game_running():
        parser.error('Close TotK before updating its mod files.')
    with update_lock(kit), tempfile.TemporaryDirectory(prefix='build-',dir=kit) as tmp:
        stage=Path(tmp)
        inputs=build(kit,game,stage,source,outfits,transmog,kit/'face-animation-cache',include_transmog=include_transmog)
        if game_running():
            raise ValueError('TotK started during generation. Close it and rerun the update.')
        publish(kit,game,stage,inputs,link_total_only=args.link_total_only,
                link_variants_only=args.link_variants_only)


if __name__=='__main__':
    try:
        main()
    except (OSError,ValueError,subprocess.CalledProcessError) as error:
        sys.exit(f'Steamboy update failed: {error}')
