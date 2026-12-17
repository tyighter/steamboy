"""Stage globally selectable avatar headwear without taking an existing hat slot."""

from copy import deepcopy
import json
from pathlib import Path
import shutil
import struct
import xml.etree.ElementTree as ET

from brawl import prc
from models import pack, read_glb

HAT_DB = Path("ui/param/database/ui_mii_hat_db.prc")
TEMPLATE = 6  # Floral Hat, a stock hat available to both Mii genders.
STOCK_TOP = 0


def hat_sources(runtime):
    profile_index = json.loads((runtime / "horizon-avatar-profiles.json").read_text(encoding="utf-8-sig"))
    for slot in sorted(profile_index["Slots"], key=lambda item: item["Position"]):
        identity = slot["Id"].replace("-", "")
        root = runtime if slot["Legacy"] else runtime / "horizon-avatars" / identity
        model = root / "horizon-avatar.glb"
        if not model.is_file():
            continue
        document, _ = read_glb(model)
        if any(mesh["name"] == "headwear" for mesh in document["meshes"]):
            name = json.loads((root / "horizon-avatar.json").read_text(encoding="utf-8-sig")).get("Name")
            yield "sbhat_" + identity[:12], name or "SteamBoy Avatar", model


def update_hat_db(db, gear, label):
    rows = db.root[1][0][1][1]
    row = deepcopy(rows[TEMPLATE])
    changes = {
        0x7698D3548: ("str", gear),
        0x771179CD6: ("str", gear),
        0x7B8BD8804: ("i16", len(rows) - 1),
        0x8D0EEB819: ("hash", prc.hash40(gear)),
        0xA10C20AA4: ("str", gear),
        0xACB22637C: ("i32", STOCK_TOP),
        0xD055A94BC: ("hash", prc.hash40("ui_mii_hat_" + gear)),
    }
    for index, (key, value) in enumerate(row[1]):
        if key in changes:
            row[1][index] = key, changes[key]
    rows.append(row)
    print(f"Registered {label} at index {len(rows) - 1}")


def stage_hats(runtime, destination, donor, label, extra):
    db = prc.load(str(donor / HAT_DB.name))
    config_file = destination / "config.json"
    config = json.loads(config_file.read_text()) if config_file.exists() else {}
    directories = config.setdefault("new-dir-infos", [])
    directory_files = config.setdefault("new-dir-files", {})
    shares = config.setdefault("share-to-added", {})
    text = ET.Element("xmsbt")
    custom_ids = []

    names = dict(item.split("=", 1) for item in label)
    sources = [(key, names.get(key, f"{name}'s Hat"), source) for key, name, source in hat_sources(runtime)]
    sources.extend((key, name, Path(path)) for key, name, path in extra)
    for key, name, source in sources:
        update_hat_db(db, key, name)
        custom_ids.append(prc.hash40("ui_mii_hat_" + key))
        group = "miihat/lady/c00"
        assets = list()
        model_prefix = f"miihat/{key}/model/body/c00"
        output = destination / model_prefix
        pack(source, donor, output, key, part_filter={"headwear"}, hats=True)
        shutil.copyfile(donor / "model.nusktb", output / "model.nusktb")
        shutil.copyfile(donor / "model.nuhlpb", output / "model.nuhlpb")
        assets.extend(f"{model_prefix}/{item.name}" for item in output.iterdir())
        motion = f"miihat/{key}/motion/body/c00/motion_list.bin"
        (destination / motion).parent.mkdir(parents=True, exist_ok=True)
        motion_list = bytearray((donor / "motion_list.bin").read_bytes())
        assert struct.unpack_from("<Q", motion_list, 8)[0] == prc.hash40("miihat/lady/motion/body/c00")
        struct.pack_into("<Q", motion_list, 8, prc.hash40(motion.rsplit("/", 1)[0]))
        (destination / motion).write_bytes(motion_list)
        assets.append(motion)
        old_group = f"miihat/{key}/c00"
        if old_group in directories:
            directories.remove(old_group)
        directory_files.pop(old_group, None)
        old_assets = directory_files.get(group, [])
        directory_files[group] = sorted(set(old_assets + assets))
        for color in range(1, 12):
            color_group = f"miihat/lady/c{color:02}"
            for asset in assets:
                if not asset.startswith(model_prefix):
                    continue
                alias = asset.replace("/model/body/c00/", f"/model/body/c{color:02}/")
                shares.setdefault(asset, []).append(alias)
                directory_files.setdefault(color_group, []).append(alias)

        for suffix in ("", "_f", "_m"):
            entry = ET.SubElement(text, "entry", label=f"nam_mii_hat_{key}{suffix}")
            ET.SubElement(entry, "text").text = name

    (destination / HAT_DB).parent.mkdir(parents=True, exist_ok=True)
    (destination / HAT_DB).write_bytes(db.to_bytes())
    messages = destination / "ui/message/msg_name.xmsbt"
    messages.parent.mkdir(parents=True, exist_ok=True)
    ET.ElementTree(text).write(messages, encoding="utf-16")
    config_file.write_text(json.dumps(config, indent=2), encoding="utf-8")
    registry = destination.parents[1] / "config/steamboy-headgear.txt"
    registry.parent.mkdir(parents=True, exist_ok=True)
    registry.write_text("".join(f"{item:x}\n" for item in custom_ids), encoding="ascii")


