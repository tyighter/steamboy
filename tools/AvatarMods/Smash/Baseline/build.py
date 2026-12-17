"""Stage the SteamBoy Mii head and shared headgear mod for Windows OpenSmash."""

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

SUPPORTED_EXECUTABLE = "cb80443f48ded42631fa036ae4da572661121eb2f2c345858e842b0510e5cdbb"
MOD_NAME = "SteamBoy Mii Baseline"


def copy_asset(archive, path, destination):
    data = archive.get(path)
    if not data:
        raise ValueError(f"The installed game archive does not include {path}.")
    destination.mkdir(parents=True, exist_ok=True)
    (destination / path.rsplit("/", 1)[-1]).write_bytes(data)


def add_outfit_labels(mod):
    for region, color in (("us_en", "Color"), ("eu_en", "Colour")):
        messages = ET.Element("xmsbt")
        entry = ET.SubElement(messages, "entry", label="mnu_mmiif_setup_color_title")
        ET.SubElement(entry, "text").text = f"Select {color} · SteamBoy Avatar Outfit on Black"
        ET.ElementTree(messages).write(mod / f"ui/message/msg_menu+{region}.xmsbt", encoding="utf-16")


def build(game, runtime, output, label, extra, all_outfits=True):
    game, output = game.resolve(), output.resolve()
    if game == output or game in output.parents:
        raise ValueError("Choose a staging folder outside the live OpenSmash installation.")
    if (output / "mods" / MOD_NAME).exists():
        raise ValueError("Choose a new output folder so previous avatar assets stay separate.")
    with (game / "build/ssbu.exe").open("rb") as exe:
        if hashlib.file_digest(exe, "sha256").hexdigest() != SUPPORTED_EXECUTABLE:
            raise ValueError("This mod requires the tested OpenSmash 13.0.5 Windows executable.")

    tools = game / "tools"
    sdk = game / "ssbu-recomp/fighter_sdk/tools"
    sys.path[:0] = [str(tools), str(sdk)]
    import arc
    from headgear import stage_hats
    from heads import stage
    from portraits import stage_portraits

    vanilla = game / "dump/modules/romfs_vanilla.cfg"
    archive = arc.Arc(str(vanilla))
    donors = output / ".donors"
    for name in ("model.numatb", "model.numdlb", "model.nusktb", "model.nuhlpb"):
        copy_asset(archive, f"miihat/lady/model/body/c00/{name}", donors / "headgear")
    copy_asset(archive, "miihat/lady/motion/body/c00/motion_list.bin", donors / "headgear")
    copy_asset(archive, "ui/param/database/ui_mii_hat_db.prc", donors / "headgear")
    copy_asset(archive, "fighter/bayonetta/model/body/c00/model.numatb", donors / "lens")

    mod = output / "mods" / MOD_NAME
    stage(runtime, mod, donors, archive, all_outfits)
    stage_hats(runtime, mod, donors / "headgear", label, extra)
    add_outfit_labels(mod)
    stage_portraits(runtime, output / "config/steamboy-mii-portraits")
    python = game / "deps/venv/Scripts/python.exe"
    sources = Path(__file__).resolve().parent
    for module in ("AvatarBaseline.cpp", "AvatarHeadgear.cpp"):
        subprocess.run([str(python), str(sdk / "build_mod.py"), str(sources / module),
                        str(mod / "native")], check=True)
    (output / "mods/mods.json").write_text(
        json.dumps({"order": [MOD_NAME], "mods": {MOD_NAME: {"enabled": True}}}, indent=2),
        encoding="utf-8")
    print(f"Staged the mod in {output}.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("runtime", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--label", action="append", default=[], help="Override a hat label as KEY=NAME.")
    parser.add_argument("--extra", nargs=3, action="append", default=[], metavar=("KEY", "NAME", "GLB"),
                        help="Include headwear from an additional avatar export.")
    parser.add_argument("--standard-only", dest="all_outfits", action="store_false",
                        help="Stage only the standard outfits for development.")
    build(**vars(parser.parse_args()))
