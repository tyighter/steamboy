"""Build private Mii Fighter models from the installed game's outfit catalog."""

from collections import defaultdict
import json
from uuid import UUID

import arc
import mods
import ssbh_data_py as ssbh
from brawl import prc

from body import attach_head
from models import pack
from outfit import OUTFIT_PARTS
from export_mii_head import export_head

STOCK_BODIES = {
    "miifighter": "b_normalfighter",
    "miiswordsman": "b_normalswordman",
    "miigunner": "b_normalgunner",
}
OUTFIT_COLOR = 11
FILES = ("model.numatb", "model.numdlb", "model.numshb", "model.nusktb")
BUILT_FILES = ("model.numatb", "model.numdlb", "model.numshb", "model.numshexb")


def source_exports(runtime):
    profiles = json.loads((runtime / "horizon-avatar-profiles.json").read_text(encoding="utf-8-sig"))
    for profile in sorted(profiles["Slots"], key=lambda p: p["Position"]):
        identity = UUID(profile["Id"]).hex
        folder = runtime if profile["Legacy"] else runtime / "horizon-avatars" / identity
        glb = folder / "horizon-avatar.glb"
        if glb.is_file():
            yield identity, glb


def catalog(archive, donors):
    database = donors / "ui_mii_body_db.prc"
    database.write_bytes(archive.get("ui/param/database/ui_mii_body_db.prc"))
    rows = (dict(row[1]) for row in prc.load(str(database)).root[1][0][1][1])
    names = {row[0xBA7FD5106][1] for row in rows} - {"none"}
    table = mods.Table(archive)
    for fighter, standard in STOCK_BODIES.items():
        for name in sorted(names):
            base = f"fighter/{fighter}/model/{name}/c00/"
            if not archive.locate(base + "model.numdlb"):
                continue
            colors = []
            for color in range(12):
                prefix = base.replace("/c00/", f"/c{color:02}/")
                if archive.locate(prefix + "model.numdlb"):
                    groups = table.directories_of(arc.hash40(prefix))
                    group = next(index for index, owned in groups.items() if owned)
                    key = hex(table.entry("dirs", group, "<Q")[0] & mods.LOW40)
                    colors.append((color, prefix, key))
            yield fighter, name, name.rsplit("_", 1)[0] == standard, colors


def body_donor(archive, stock, folder):
    folder.mkdir(parents=True, exist_ok=True)
    for filename in FILES:
        (folder / filename).write_bytes(archive.get(stock + filename))
    materials = ssbh.matl_data.read_matl(str(folder / "model.numatb")).entries
    dependencies = {"model.nusktb", "model.adjb", "model.nuhlpb"}
    dependencies.update(f"{texture.data}.nutexb" for material in materials for texture in material.textures
                        if texture.data and not texture.data.startswith("#"))
    return dependencies


def stage(runtime, destination, donors, archive, all_outfits=True):
    groups, shares, added_shares = defaultdict(list), defaultdict(list), defaultdict(list)
    stock = [outfit for outfit in catalog(archive, donors) if all_outfits or outfit[2]]
    root = destination.parents[1]
    head_build = root / ".head-build"
    template = donors / "headgear"
    lens = donors / "lens/model.numatb"
    routes = []
    profiles = list(source_exports(runtime))
    if not 0 < len(profiles) <= 8:
        raise ValueError("The Mii mod needs one to eight exported SteamBoy profiles.")

    profile_models = []
    for slot, (identity, avatar) in enumerate(profiles):
        prepared = head_build / identity
        head_glb = prepared / "head.glb"
        export_head(avatar, head_glb)
        pack(head_glb, template, prepared, f"head_{identity[:12]}", lens_donor=lens)
        profile_models.append((slot, identity, avatar, prepared))

    head_textures = {}
    # Standard bodies provide a storage location for each avatar's shared head textures.
    for fighter, name, standard, colors in sorted(stock, key=lambda outfit: not outfit[2]):
        print(f"Preparing {fighter}/{name} for {len(profiles)} avatars")
        base = colors[0][1]
        donor = donors / "bodies" / fighter / name
        dependencies = body_donor(archive, base, donor)
        base_assets = {filename: archive.get(base + filename) for filename in FILES}
        skeleton = ssbh.skel_data.read_skel(str(donor / "model.nusktb"))
        variant_donors = {}
        for color, source, _ in colors[1:]:
            for filename in FILES:
                if archive.locate(source + filename) == archive.locate(base + filename):
                    continue
                if archive.get(source + filename) != base_assets[filename]:
                    variant = donor / f"c{color:02}"
                    variant_donors[color] = variant, body_donor(archive, source, variant)
                    break

        for slot, identity, avatar, head in profile_models:
            private = f"s{slot}{name[2:]}"
            for color, source, group in colors:
                target = source.replace(f"/{name}/", f"/{private}/")
                first_color = source == base
                avatar_outfit = standard and color == OUTFIT_COLOR
                if first_color or avatar_outfit or color in variant_donors:
                    color_donor, color_dependencies = variant_donors.get(color, (donor, dependencies))
                    outfit_dir = None
                    if avatar_outfit:
                        outfit_dir = head_build / identity / fighter / name
                        pack(avatar, template, outfit_dir, f"outfit_{identity[:12]}", part_filter=OUTFIT_PARTS,
                             fit_skeleton=skeleton)
                    attach_head(color_donor, head, destination / target, outfit=outfit_dir)
                    for path in (destination / target).iterdir():
                        groups[group].append(target + path.name)
                else:
                    color_dependencies = dependencies
                    private_base = base.replace(f"/{name}/", f"/{private}/")
                    for filename in BUILT_FILES:
                        alias = target + filename
                        added_shares[private_base + filename].append(alias)
                        groups[group].append(alias)
                for filename in sorted(color_dependencies):
                    dependency = source + filename
                    if archive.locate(dependency):
                        alias = target + filename
                        shares[dependency].append(alias)
                        groups[group].append(alias)
                for texture in sorted(head.glob("*.nutexb")):
                    alias = target + texture.name
                    key = identity, texture.name
                    if key in head_textures:
                        added_shares[head_textures[key]].append(alias)
                    else:
                        (destination / alias).write_bytes(texture.read_bytes())
                        head_textures[key] = alias
                    groups[group].append(alias)
                routes.append(f"{identity} {source}model.numdlb {target}model.numdlb")

    registry = root / "config/steamboy-mii-models.txt"
    registry.parent.mkdir(parents=True, exist_ok=True)
    registry.write_text("\n".join(routes) + "\n", encoding="ascii")
    config = {"new-dir-files": groups, "share-to-vanilla": shares, "share-to-added": added_shares}
    (destination / "config.json").write_text(json.dumps(config, indent=2), encoding="utf-8")
    print(f"Created {len(routes)} routes for {len(stock)} stock body models.")
