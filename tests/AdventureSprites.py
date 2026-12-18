"""Run with Python 3.11, Pillow and NumPy: AdventureSprites.py A.glb B.glb [...]"""
from pathlib import Path
import sys
import tempfile
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools/AvatarMods/GBA"))
import export


def validate(sheet):
    assert sheet.mode == "RGBA" and sheet.size == (64, 256)
    assert set(sheet.getchannel("A").tobytes()) == {0, 255}
    directions = set()
    for row in range(8):
        cells = [sheet.crop((x, row*32, x+16, row*32+32)) for x in range(0,64,16)]
        assert all(c.getbbox() and c.getbbox()[3] == 32 for c in cells), row
        frames = [c.tobytes() for c in cells]
        assert frames[0] == frames[2] and len(set(frames)) == 3, row
        directions.add(frames[0])
    assert len(directions) == 8


def check(paths):
    results = set()
    with tempfile.TemporaryDirectory() as temp:
        model = Path(temp) / "horizon-avatar.glb"
        for path in paths:
            model.write_bytes(path.read_bytes())
            output, receipt = export.export(model)
            file = output / "adventure.png"
            assert receipt["source"]["model"] == export.digest(model.read_bytes())
            assert receipt["adventure"] == export.digest(file.read_bytes())
            results.add(receipt["adventure"])
            with Image.open(file) as sheet:
                validate(sheet)
            for name, size in export.SIZES.items():
                with Image.open(output / (name+".png")) as image:
                    assert image.mode == "P" and image.size == size and image.getextrema()[1] < 16
            stamp = file.stat().st_mtime_ns
            assert export.export(model)[1] == receipt and file.stat().st_mtime_ns == stamp
        for damage in ("missing", "corrupt"):
            if damage == "missing":
                file.unlink()
            else:
                file.write_bytes(b"broken")
            assert export.export(model)[1] == receipt
            assert export.digest(file.read_bytes()) == receipt["adventure"]
    print(f"PASS {len(paths)} model exports, {len(results)} unique Adventure sheets, cache and repair")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Supply at least one local 360sona GLB")
    check([Path(arg) for arg in sys.argv[1:]])
