"""Local 360sona GLB -> indexed sheets, optionally staged for FullDex."""
import argparse
import hashlib
import json
from pathlib import Path
import tempfile

import firered

ANGLES = (0, 45, 90, 135, 180, -135, -90, -45)
SIZES = {"walk": (128, 96), "run": (128, 96), "front": (64, 64), "back": (256, 64)}


# Only the four indexed sheets in SIZES are inputs to the FireRed patcher.
SHEETS = (*SIZES, "adventure")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def save_json(path, value):
    path.write_text(json.dumps(value, indent=2), encoding="utf-8")


def read_json(path):
    try:
        value = json.loads(path.read_bytes())
        if isinstance(value, dict):
            return value
    except (FileNotFoundError, ValueError):
        pass
    return {}


def render(path):
    from appearance import Model
    from trainer import Artist
    import adventure
    artist = Artist(Model(path))
    images = {}
    for name in ("walk", "run"):
        sheet = artist.image(*SIZES[name])
        for col, angle in enumerate(ANGLES):
            for row, step in enumerate((0, 1, -1)):
                sheet.paste(artist.walk(angle, step, name == "run"), (col*16, row*32))
        images[name] = sheet
    images["front"] = artist.front()
    images["back"] = artist.image(*SIZES["back"])
    for i in range(4):
        images["back"].paste(artist.rear(i), (64*i, 0))
    images["adventure"] = adventure.render(artist)
    return images


def export(glb, force=False):
    output = glb.parent / "horizon-avatar-sprites"
    output.mkdir(exist_ok=True)
    identity = {"model": digest(glb.read_bytes()), "renderer": digest(b"".join(
        file.read_bytes() for file in sorted(Path(__file__).parent.glob("*.py"))))}
    receipt = read_json(output / "index.json")
    if not force and receipt.get("source") == identity and all(
            (output / (k+".png")).is_file() and
            digest((output / (k+".png")).read_bytes()) == receipt.get(k) for k in SHEETS):
        print("Verified existing avatar sprite sheets.")
        return output, receipt
    images = render(glb)
    receipt = {"source": identity}
    with tempfile.TemporaryDirectory(dir=output) as tmp:
        stage = Path(tmp)
        for name, image in images.items():
            file = stage / (name+".png")
            if name == "adventure":
                if image.mode != "RGBA" or image.size != (64,256):
                    raise ValueError("Invalid Adventure sheet")
                image.save(file)
            elif (image.mode != "P" or image.size != SIZES[name] or image.getextrema()[1] > 15
                    or image.getpalette() != images["front"].getpalette()):
                raise ValueError("Invalid GBA sheet: " + name)
            else:
                image.save(file, bits=4, transparency=0)
            receipt[name] = digest(file.read_bytes())
        save_json(stage / "index.json", receipt)
        if digest(glb.read_bytes()) != identity["model"]:
            raise ValueError("Avatar changed during rendering.")
        for name in [k+".png" for k in SHEETS] + ["index.json"]:
            (stage / name).replace(output / name)
    print("Exported walk, run, trainer, throw and Adventure sheets.")
    return output, receipt


def build(glb, runtime, game, force=False):
    sheets, receipt = export(glb, force)
    if game is None:
        return
    source, base = firered.source(game)
    folder = runtime / "avatar-mods/firered"
    folder.mkdir(parents=True, exist_ok=True)
    target = folder / firered.OUTPUT
    ready = folder / "ready.json"
    previous = read_json(ready)
    details = {"Game": str(game.resolve()), "Source": str(source.resolve()),
               "Model": receipt["source"]["model"], "Sheets": receipt}
    if (not force and all(previous.get(k) == v for k, v in details.items())
            and target.is_file() and digest(target.read_bytes()) == previous.get("Hash")):
        print("Verified FireRed build.")
        return
    from PIL import Image
    images = {}
    for name in SIZES:
        with Image.open(sheets / (name+".png")) as image:
            images[name] = image.copy()
    data = firered.patch(base, images)
    details["Hash"] = digest(data)
    with tempfile.TemporaryDirectory(dir=folder) as tmp:
        stage = Path(tmp)
        (stage / target.name).write_bytes(data)
        save_json(stage / ready.name, details)
        if digest(glb.read_bytes()) != details["Model"]:
            raise ValueError("Avatar changed during FireRed build.")
        (stage / target.name).replace(target)
        (stage / ready.name).replace(ready)
    print("Staged FireRed for the next FullDex launch.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("glb", type=Path)
    parser.add_argument("runtime", type=Path)
    parser.add_argument("--fulldex", type=Path)
    parser.add_argument("--force", action="store_true")
    args = parser.parse_args()
    build(args.glb, args.runtime, args.fulldex, args.force)
