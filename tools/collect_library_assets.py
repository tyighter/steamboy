"""Collect SteamBoy's local content into the project without moving source files."""
from pathlib import Path
from urllib.parse import urlparse, unquote
import hashlib
import json
import re
import shutil

project = Path(__file__).resolve().parents[1]
theme = Path.home() / 'homebrew/themes/3D Game Boxes'
legacy = Path.home() / 'AppData/Local/FakeSteam'
steam = Path('C:/Program Files (x86)/Steam')
data = project / 'library-data'
manifest = []
mappings = []

def copy_tree(source, destination, excluded=()):
    if not source.exists():
        return
    destination = destination.resolve()
    if not destination.is_relative_to(project):
        raise ValueError('Destination escaped the project')
    mappings.append((source.resolve(), destination))
    paths = [source] if source.is_file() else sorted(p for p in source.rglob('*') if p.is_file())
    count = size = 0
    for original in paths:
        relative = Path(original.name) if source.is_file() else original.relative_to(source)
        if any(part in excluded for part in relative.parts) or original.suffix.lower() in {'.tmp', '.pending', '.part'}:
            continue
        target = destination if source.is_file() else destination / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        copied = not target.exists() or original.stat().st_mtime_ns > target.stat().st_mtime_ns
        if copied:
            shutil.copy2(original, target)
        with target.open('rb') as stream:
            digest = hashlib.file_digest(stream, 'sha256').hexdigest()
        if copied and target.stat().st_size == original.stat().st_size:
            with original.open('rb') as stream:
                if hashlib.file_digest(stream, 'sha256').hexdigest() != digest:
                    raise IOError(f'Copy verification failed: {original}')
        manifest.append({'source': str(original), 'file': str(target.relative_to(project)),
                         'bytes': target.stat().st_size, 'sha256': digest})
        count += 1
        size += target.stat().st_size
    print(f'{source.name}: {count} files, {size / 1024**2:.1f} MiB', flush=True)

copy_tree(theme, project / 'assets/SteamTheme')
copy_tree(legacy, data / 'runtime', excluded=('video-browser',))
copy_tree(steam / 'appcache/librarycache', data / 'steam-artwork/stock')
for grid in sorted((steam / 'userdata').glob('*/config/grid')):
    copy_tree(grid, data / 'steam-artwork/custom' / grid.parent.parent.name)
copy_tree(steam / 'appcache/appinfo.vdf', data / 'steam-catalog/appinfo.vdf')
copy_tree(steam / 'config/uioverrides/movies', project / 'assets/Steam/startup-movies')
for shortcuts in sorted((steam / 'userdata').glob('*/config/shortcuts.vdf')):
    copy_tree(shortcuts, data / 'steam-catalog' / shortcuts.parent.parent.name / 'shortcuts.vdf')

def normalize(value):
    return re.sub(r'[\\/]+', '/', value).rstrip('/')

def local_path(value):
    if value.lower().startswith('file:'):
        decoded = unquote(urlparse(value).path).lstrip('/')
        return Path(decoded)
    normalized = normalize(value)
    return Path(normalized) if re.match(r'^[A-Za-z]:/', normalized) else None

# Include individually chosen artwork/media files outside the known cache folders.
asset_extensions = {'.png', '.jpg', '.jpeg', '.gif', '.webp', '.bmp', '.mp4', '.webm', '.wav', '.mp3', '.ogg', '.ttf', '.otf', '.svg'}
def find_extra(value):
    if isinstance(value, dict):
        for item in value.values(): find_extra(item)
    elif isinstance(value, list):
        for item in value: find_extra(item)
    elif isinstance(value, str):
        source = local_path(value)
        if source and source.is_file() and source.suffix.lower() in asset_extensions:
            if not any(source.resolve() == old or source.resolve().is_relative_to(old) for old, _ in mappings):
                key = hashlib.sha256(str(source).lower().encode()).hexdigest()[:16]
                copy_tree(source, data / 'extra-assets' / (key + '-' + source.name))
for file in (data / 'runtime').rglob('*.json'):
    try: find_extra(json.loads(file.read_text(encoding='utf-8-sig')))
    except (ValueError, OSError, UnicodeError): pass

mappings.sort(key=lambda pair: len(str(pair[0])), reverse=True)
def remap(value):
    if isinstance(value, dict): return {key: remap(item) for key, item in value.items()}
    if isinstance(value, list): return [remap(item) for item in value]
    if isinstance(value, str):
        source = local_path(value)
        if source:
            normalized = normalize(str(source))
            for old, new in mappings:
                prefix = normalize(str(old))
                if normalized.lower() == prefix.lower() or normalized.lower().startswith(prefix.lower() + '/'):
                    target = new / normalized[len(prefix):].lstrip('/')
                    return target.as_uri() if value.lower().startswith('file:') else str(target)
    return value

rewritten = 0
for file in (data / 'runtime').rglob('*.json'):
    try:
        original = json.loads(file.read_text(encoding='utf-8-sig'))
        updated = remap(original)
        if updated != original:
            file.write_text(json.dumps(updated, ensure_ascii=False, indent=2), encoding='utf-8')
            rewritten += 1
    except (ValueError, OSError, UnicodeError): pass
config_path = data / 'runtime/launcher.json'
config = json.loads(config_path.read_text(encoding='utf-8-sig')) if config_path.exists() else {}
config['ThemePath'] = '../../assets/SteamTheme'
config['SteamArtworkCache'] = '../steam-artwork'
config['SpineLibrary'] = '../../assets/Spines'
config_path.write_text(json.dumps(config, ensure_ascii=False, indent=2), encoding='utf-8')
# Refresh the manifest after normalizing local references.
for entry in manifest:
    file = project / entry['file']
    entry['bytes'] = file.stat().st_size
    with file.open('rb') as stream: entry['sha256'] = hashlib.file_digest(stream, 'sha256').hexdigest()
(data / 'asset-manifest.json').write_text(json.dumps({'files': manifest,
    'excluded': ['video-browser: browser profile and disposable web cache'],
    'rewritten_json_files': rewritten}, ensure_ascii=False, indent=2), encoding='utf-8')
print(f'Collected {len(manifest)} files; normalized {rewritten} JSON files. All originals retained.', flush=True)
