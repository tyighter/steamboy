"""Refresh the installed OpenSmash avatar mod from a SteamBoy profile snapshot."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from uuid import uuid4

from build import MOD_NAME, SUPPORTED_EXECUTABLE, build

OLD_MOD = "SteamBoy Mii Heads"
REGISTRIES = ("config/steamboy-mii-models.txt", "config/steamboy-headgear.txt", "config/steamboy-mii-portraits")
NO_HEADGEAR = bytes.fromhex("ea a5 ef a9 0f 00")


class GameRunning(Exception):
    pass


def ensure_closed():
    process = subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                              "if (Get-Process -Name ssbu -ErrorAction SilentlyContinue) { 'running' }"],
                             capture_output=True, text=True, check=True)
    if process.stdout.strip() == "running":
        raise GameRunning


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def bytes_digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


def digest_inputs(runtime):
    digest = hashlib.sha256()
    builders = Path(__file__).resolve().parent
    files = [*builders.glob("*.py"), *builders.glob("*.cpp"), *builders.glob("*.h"),
             builders.parents[1] / "export_mii_head.py"]
    files.extend(item for item in runtime.rglob("*") if item.is_file())
    for path in sorted(files):
        digest.update(path.name.encode("utf-8"))
        digest.update(bytes_digest(path))
    return digest.hexdigest()


def current_installation(game, install):
    if bytes_digest(game / "build/ssbu.exe").hex() != SUPPORTED_EXECUTABLE:
        raise ValueError("The installed OpenSmash executable is outside the supported build.")
    plugins = game / "dump/skyline/plugins.txt"
    if plugins.is_file() and any(line.split("#", 1)[0].strip() == "arcropolis"
                                 for line in plugins.read_text(encoding="utf-8").splitlines()):
        raise ValueError("This OpenSmash installation uses live ARCropolis instead of the tested archive overlay.")
    state_path = game / "mods/mods.json"
    state_bytes = state_path.read_bytes() if state_path.is_file() else None
    state = json.loads(state_bytes) if state_bytes is not None else {"mods": {}, "order": []}
    mods = state["mods"]
    if not install and not mods.get(MOD_NAME, {}).get("enabled"):
        raise ValueError("SteamBoy Mii Baseline is disabled or has not been installed.")
    if OLD_MOD in mods:
        mods[OLD_MOD]["enabled"] = False
    mods.setdefault(MOD_NAME, {})["enabled"] = True
    if MOD_NAME not in state["order"]:
        state["order"].append(MOD_NAME)
    return state_bytes, state


def apply_staged(game, staged, state, require_avatar=True):
    (staged / "mods").mkdir(exist_ok=True)
    (staged / "mods/mods.json").write_text(json.dumps(state, indent=2), encoding="utf-8")
    for name in state["order"]:
        if name == MOD_NAME or not state["mods"].get(name, {}).get("enabled"):
            continue
        source = game / "mods" / name
        if source.parent != game / "mods" or not source.is_dir():
            raise ValueError(f"Missing OpenSmash mod folder for {name}.")
        shutil.copytree(source, staged / "mods" / name)

    modules = staged / "dump/modules"
    modules.mkdir(parents=True)
    vanilla = game / "dump/modules/romfs_vanilla.cfg"
    for name in ("romfs_vanilla.cfg", "romfs.cfg"):
        shutil.copyfile(vanilla, modules / name)
    subprocess.run([str(game / "deps/venv/Scripts/python.exe"), str(game / "tools/mods.py"),
                    "--tree", str(staged), "apply"], check=True)
    report = read_json(staged / "dump/mods/applied.json")
    skipped_assets = [path for path in report.get("skipped", {}).get(MOD_NAME, [])
                      if not path.startswith("native/")]
    if require_avatar and (MOD_NAME not in report["mods"] or
                           not report.get("added", {}).get(MOD_NAME) or skipped_assets):
        raise ValueError("OpenSmash did not verify the generated avatar assets.")
    if require_avatar:
        verify_routes(game, staged)


def verify_routes(game, staged):
    sys.path.insert(0, str(game / "tools"))
    from arc import Arc

    archive = Arc(str(staged / "dump/modules/romfs.cfg"))
    for line in (staged / REGISTRIES[0]).read_text(encoding="ascii").splitlines():
        _, _, model = line.split()
        parent = model.rsplit("/", 1)[0]
        for filename in ("model.numdlb", "model.numatb", "model.numshb", "model.numshexb", "model.nusktb"):
            path = f"{parent}/{filename}"
            if not archive.locate(path):
                raise ValueError(f"The staged avatar archive is missing {path}.")


def install_staged(game, staged, previous_state, removal_saves=None):
    state_path = game / "mods/mods.json"
    current_state = state_path.read_bytes() if state_path.is_file() else None
    if current_state != previous_state:
        raise ValueError("OpenSmash's mod list changed during the update. Save again to rebuild from that list.")
    ensure_closed()
    generation = uuid4().hex
    backup = game / "recovery" / f"steamboy-mii-{generation}"
    backup.mkdir(parents=True)
    modules = staged / "dump/modules"
    romfs = modules / "romfs.cfg"
    if (staged / "dump/mods/overlay.bin").is_file():
        romfs = copy_overlay(game, staged, generation)

    remove = removal_saves is not None
    targets = {
        **(removal_saves or {}),
        f"mods/{MOD_NAME}": None if remove else staged / "mods" / MOD_NAME,
        **{path: None if remove else staged / path for path in REGISTRIES},
        "dump/mods/applied.json": staged / "dump/mods/applied.json",
        "dump/modules/romfs.cfg": romfs,
        "mods/mods.json": staged / "mods/mods.json",
    }
    replace_targets(game, targets, backup, generation)
    print(f"OpenSmash avatar mod {'removed' if remove else 'verified'}. Recovery copy: {backup}")


def copy_overlay(game, staged, generation):
    modules = staged / "dump/modules"
    overlay = game / "dump/steamboy-mii" / generation
    overlay.mkdir(parents=True)
    map_path = overlay / "romfs_mods.layers"
    overlay_path = overlay / "overlay.bin"
    shutil.copyfile(modules / "romfs_mods.layers", map_path)
    shutil.copyfile(staged / "dump/mods/overlay.bin", overlay_path)
    config = (modules / "romfs.cfg").read_text(encoding="utf-8").splitlines()
    if len(config) < 5 or config[0] != "layered":
        raise ValueError("The generated OpenSmash overlay has an unexpected layout.")
    config[1] = str(map_path)
    config = [str(overlay_path) if line == str(staged / "dump/mods/overlay.bin") else line for line in config]
    if str(overlay_path) not in config:
        raise ValueError("The new OpenSmash overlay was missing from the archive configuration.")
    romfs = overlay / "romfs.cfg"
    romfs.write_text("\n".join(config) + "\n", encoding="utf-8")
    return romfs


def replace_targets(game, targets, backup, generation):
    prepared = {}
    changed = []
    try:
        for relative, source in targets.items():
            destination = game / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            if source is None:
                prepared[destination] = None
                continue
            pending = destination.with_name(f".{destination.name}.{generation}.pending")
            prepared[destination] = pending
            if source.is_dir():
                shutil.copytree(source, pending)
            else:
                shutil.copyfile(source, pending)
                if bytes_digest(source) != bytes_digest(pending):
                    raise OSError(f"Staging verification failed for {relative}.")
        ensure_closed()
        for destination, pending in prepared.items():
            saved = backup / destination.relative_to(game)
            saved.parent.mkdir(parents=True, exist_ok=True)
            if destination.exists():
                destination.replace(saved)
            changed.append((destination, saved))
            if pending is not None:
                pending.replace(destination)
        for relative in targets:
            destination = game / relative
            source = targets[relative]
            if source is None:
                if destination.exists():
                    raise OSError(f"The removed mod still contains {relative}.")
                continue
            files = (f for f in source.rglob("*") if f.is_file()) if source.is_dir() else (source,)
            for file in files:
                installed = destination / file.relative_to(source) if source.is_dir() else destination
                if bytes_digest(file) != bytes_digest(installed):
                    raise OSError(f"Installed OpenSmash mod failed verification for {file.name}.")
    except BaseException:
        for destination, saved in reversed(changed):
            if destination.is_dir():
                shutil.rmtree(destination)
            elif destination.exists():
                destination.unlink()
            if saved.exists():
                saved.replace(destination)
        raise
    finally:
        for pending in prepared.values():
            if pending is None:
                continue
            if pending.is_dir():
                shutil.rmtree(pending)
            else:
                pending.unlink(missing_ok=True)


def restore_stock_headgear(game, staged):
    """Clear saved references to SteamBoy hats while retaining complete recovery copies."""
    registry = REGISTRIES[1]
    manifests = [game / registry, *(game / "recovery").glob(f"steamboy-mii-*/{registry}")]
    hats = set()
    for manifest in manifests:
        if manifest.is_file():
            hats.update(int(value, 16).to_bytes(5, "little") for value in manifest.read_text().split()
                        if re.fullmatch(r"[0-9a-fA-F]{1,10}", value))
    if not hats:
        return {}
    targets = {}
    for file in (game / "save").glob("*/save_data/mii/mii_*.bin"):
        if not file.resolve().is_relative_to(game / "save") or not re.fullmatch(r"mii_\d+\.bin", file.name):
            continue
        data = file.read_bytes()
        hat = data[0x138:0x13d]
        if hat not in hats:
            continue
        if len(data) != 0x64340 or data[4:8] != b"\x05\x00\x00\x00":
            raise ValueError(f"Cannot safely remove a SteamBoy hat from this fighter format: {file.name}.")
        relative = file.relative_to(game)
        path = staged / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data[:0x138] + NO_HEADGEAR + data[0x13e:])
        targets[relative] = path
    if targets:
        print(f"Resetting SteamBoy headgear to None in {len(targets)} saved fighter(s).")
    return targets


def remove_mod(game, install_state, check):
    path = game / "mods/mods.json"
    previous = path.read_bytes() if path.is_file() else None
    if previous is None:
        print("SteamBoy Mii Baseline is absent.")
        return
    state = json.loads(previous)
    if MOD_NAME not in state["mods"]:
        print("SteamBoy Mii Baseline is absent.")
        return
    if check:
        print("Found SteamBoy Mii Baseline.")
        return
    ensure_closed()
    del state["mods"][MOD_NAME]
    state["order"] = [name for name in state["order"] if name != MOD_NAME]
    config = game / "dump/modules/romfs.cfg"
    current_config = config.read_text(encoding="utf-8")
    # If OpenSmash already replaced our overlay, keep its new archive and mod state.
    owned = "/dump/steamboy-mii/" in current_config.replace("\\", "/").casefold()
    with TemporaryDirectory(prefix="steamboy-smash-remove-") as folder:
        stage = Path(folder)
        saves = restore_stock_headgear(game, stage)
        if owned:
            apply_staged(game, stage, state, require_avatar=False)
            install_staged(game, stage, previous, removal_saves=saves)
        else:
            staged_state = stage / "mods.json"
            staged_state.write_text(json.dumps(state, indent=2), encoding="utf-8")
            if path.read_bytes() != previous:
                raise ValueError("OpenSmash's mod list changed during removal.")
            generation = uuid4().hex
            backup = game / "recovery" / f"steamboy-mii-{generation}"
            targets = {**saves, f"mods/{MOD_NAME}": None, **dict.fromkeys(REGISTRIES), "mods/mods.json": staged_state}
            replace_targets(game, targets, backup, generation)
            print(f"OpenSmash avatar mod removed. Recovery copy: {backup}")
    install_state.unlink(missing_ok=True)


def update(game, state, runtime, check, force, install, remove):
    game = game.resolve(strict=True)
    if remove:
        remove_mod(game, state, check)
        return
    previous, mod_state = current_installation(game, install)
    if check:
        print("Found the supported OpenSmash installation.")
        return
    ensure_closed()
    avatar_digest = digest_inputs(runtime)
    applied = game / "dump/mods/applied.json"
    if (not force and not install and state.is_file() and state.read_text().strip() == avatar_digest
            and applied.is_file() and MOD_NAME in read_json(applied)["mods"]):
        print("Super Smash Bros. Ultimate already uses these avatar exports.")
        return
    with TemporaryDirectory(prefix="steamboy-smash-build-") as folder:
        staged = Path(folder)
        build(game, runtime, staged, [], [])
        apply_staged(game, staged, mod_state)
        install_staged(game, staged, previous)
    state.write_text(avatar_digest + "\n", encoding="ascii")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("--runtime", type=Path)
    parser.add_argument("--state", type=Path, required=True)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--force", action="store_true")
    parser.add_argument("--install", action="store_true")
    parser.add_argument("--remove", action="store_true")
    options = parser.parse_args()
    if options.runtime is None and not options.check and not options.remove:
        parser.error("--runtime is required for an update")
    try:
        update(**vars(options))
    except GameRunning:
        raise SystemExit(3)
