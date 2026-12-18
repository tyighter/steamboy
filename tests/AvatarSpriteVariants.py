"""Run with Python 3.11, NumPy and Pillow: AvatarSpriteVariants.py A.glb B.glb [...]

Use local 360sona exports. No reference images, account data or ROM needed.
The original models and any saved sprite sheets are always read-only here.
"""
from copy import copy
import json
from pathlib import Path
import struct
import sys
import tempfile

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools/AvatarMods/GBA"))
from appearance import Model
from export import ANGLES, render
from trainer import Artist


def check_identity(path, other):
    # Change both the path and file digest without changing any visible data.
    data = path.read_bytes()
    size = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20+size])
    doc["asset"]["generator"] = "Anonymous sprite test"
    doc["asset"]["extras"] = {"profile": other.stem}
    header = json.dumps(doc, separators=(",", ":")).encode()
    header += b" " * (-len(header) % 4)
    body = data[20+size:]
    other.write_bytes(struct.pack("<4sIII4s", b"glTF", 2, 20+len(header)+len(body),
                                  len(header), b"JSON") + header + body)
    first, second = render(path), render(other)
    for kind, im in first.items():
        assert im.tobytes() == second[kind].tobytes(), (path, kind, "indices")
        assert im.getpalette() == second[kind].getpalette(), (path, kind, "palette")


def swap(base, donor, keys):
    # Clone before projecting. The model caches each view by object identity.
    model = copy(base)
    model.parts = base.parts.copy()
    for key in keys:
        model.parts.pop(key, None)
        if key in donor.parts:
            model.parts[key] = donor.parts[key]
    return Artist(model)


def head_views(artist):
    face = artist.image(64, 64)
    artist.face(face)
    yield "portrait", face
    yield "profile", artist.profile()
    for angle in ANGLES:
        yield angle, artist.field_head(abs(angle), angle < 0)


def check_dyes(base):
    if "headwear" in base.parts or not base.parts.get("hair"):
        return False
    masks = []
    for dye in ((40, 170, 210), (215, 55, 96)):
        model = copy(base)
        model.parts = base.parts.copy()
        model.parts["hair"] = [(xyz, uv, tris, np.full_like(tex, dye))
                               for xyz, uv, tris, tex in base.parts["hair"]]
        artist = Artist(model)
        assert np.max(np.abs(np.array(artist.palette[13])-dye)) <= 8, "Dye lost"
        masks.append([image.tobytes() for _, image in head_views(artist)])
    assert masks[0] == masks[1], "Changing hair colour moved pixels"
    return True


def test(paths):
    if len(paths) < 2:
        raise ValueError("Supply at least two different avatar GLBs")
    models = [Model(path) for path in paths]
    originals = [Artist(model) for model in models]
    count = dyes = 0
    with tempfile.TemporaryDirectory() as tmp:
        for i, base in enumerate(models):
            check_identity(paths[i], Path(tmp) / f"anonymous-{i}.glb")
            dyes += check_dyes(base)
            original = originals[i]
            # Compare rendered colours, not just indices. A shared palette
            # entry can leak a clothing colour into otherwise identical eyes.
            heads = {key: im.convert("RGBA").tobytes() for key, im in head_views(original)}
            body = original.front().convert("RGBA").crop((0, 24, 64, 64)).tobytes()
            for j, donor in enumerate(models):
                if i == j:
                    continue
                dressed = swap(base, donor, ("shirt", "trousers", "shoes", "costume"))
                for key, im in head_views(dressed):
                    assert im.convert("RGBA").tobytes() == heads[key], (i, j, key, "outfit changed head")
                glasses = swap(base, donor, ("glasses", "lenses"))
                assert glasses.front().convert("RGBA").crop((0, 24, 64, 64)).tobytes() == body, (
                    i, j, "eyewear changed body")
                assert glasses.shades == originals[j].shades, (
                    i, j, "lens classification changed")
                count += 1
    print(f"PASS {len(paths)} identity checks, {count} outfit swaps, "
          f"{count} eyewear swaps, {dyes} paired hair dyes")


if __name__ == "__main__":
    test([Path(name) for name in sys.argv[1:]])
