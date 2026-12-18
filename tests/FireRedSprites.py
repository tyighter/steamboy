"""Run with Python 3.11, Pillow and NumPy: FireRedSprites.py FULLDEX MODEL.glb."""
import hashlib
import sys
from pathlib import Path
import struct
import tempfile
import zlib

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"tools/AvatarMods/GBA"))
import export
import firered
from poses import NECK


def pointer(data, at):
    return struct.unpack_from("<I", data, at)[0] - 0x08000000


def decompress(data, pos):
    assert data[pos] == 16
    size = int.from_bytes(data[pos+1:pos+4], "little")
    out = bytearray()
    pos += 4
    while len(out) < size:
        flags = data[pos]
        pos += 1
        for shift in reversed(range(8)):
            if flags & (1 << shift):
                word = int.from_bytes(data[pos:pos+2], "big")
                pos += 2
                for _ in range(3 + (word >> 12)):
                    out.append(out[-1-(word & 4095)])
            else:
                out.append(data[pos])
                pos += 1
            if len(out) >= size:
                break
    return out


def check_tiles(block, palette, expected):
    colours = struct.unpack("<16H", palette)
    rgb = expected.getpalette()
    for y in range(expected.height):
        for x in range(expected.width):
            tile = (y//8)*(expected.width//8) + x//8
            nibble = (block[tile*32 + (y%8)*4 + (x%8)//2] >> (4*(x%2))) & 15
            index = expected.getpixel((x,y))
            assert (nibble == 0) == (index == 0)
            if index:
                assert [((colours[nibble] >> n) & 31)*255//31 for n in (0,5,10)] == rgb[3*index:3*index+3]


def test(game, model, runtime):
    original, base = firered.source(game)
    glb = runtime/"horizon-avatar.glb"
    glb.write_bytes(model.read_bytes())
    export.build(glb, runtime, game)
    target = runtime/"avatar-mods/firered/steamboyfr.gba"
    rom = target.read_bytes()
    stamp = target.stat().st_mtime_ns
    export.build(glb, runtime, game)
    assert target.stat().st_mtime_ns == stamp
    assert len(rom) == len(base) and zlib.crc32(rom) == zlib.crc32(base)
    assert rom[:0xc0] == base[:0xc0] and original.read_bytes() == base
    sheets = runtime/"horizon-avatar-sprites"
    images = {}
    for name, size in export.SIZES.items():
        file = sheets/(name+".png")
        with Image.open(file) as image:
            assert image.mode == "P" and image.size == size and image.info["transparency"] == 0
            assert file.read_bytes()[24] == 4
            images[name] = image.copy()
    # A shared palette shades the cheek, jaw, neck and hands in every pose.
    palette = images["front"].getpalette()
    for channel in range(3):
        shadow, mid, lit = (palette[3*i+channel] for i in (4,5,6))
        assert shadow <= mid <= lit, "Skin shading inverted"
    for frame, (x, y) in enumerate(NECK):
        x += frame * 64
        for row in range(y-2, y+1):
            visible = sum(images["back"].getpixel((col,row)) in (4,5,6)
                          for col in range(x-6,x+5))
            assert visible >= 3, f"Neck obscured in throw frame {frame}, row {row}"
    for idx, table in enumerate((0x3a00a0, 0x3a0188)):
        for frame, code in enumerate(("S0 N0 W0 S1 S2 N1 N2 W1 W2 S0 S1 S2 N0 N1 N2 W0 W1 W2").split()):
            x, y = {"S":0, "N":64, "W":96}[code[0]], int(code[1])*32
            ref = images["run" if frame >= 9 else "walk"].crop((x,y,x+16,y+32))
            at = pointer(rom, table + frame*8)
            pal = pointer(rom, 0x3a5198 + idx*40)
            check_tiles(rom[at:at+256], rom[pal:pal+32], ref)
        trainer = 135 + idx
        front = decompress(rom, pointer(rom, 0x23957c + trainer*8))
        palette = decompress(rom, pointer(rom, 0x239a1c + trainer*8))
        check_tiles(front, palette, images["front"])
        addr = pointer(rom, 0x239fa4 + idx*8)
        palette = decompress(rom, pointer(rom, 0x239fd4 + idx*8))
        for i, col in enumerate((3,0,0,1,2)):
            x = col*64
            check_tiles(rom[addr+2048*i:addr+2048*(i+1)], palette, images["back"].crop((x,0,x+64,64)))
    (sheets/"walk.png").write_bytes(b"damaged")
    export.build(glb, runtime, game)
    assert target.read_bytes() == rom
    assert Image.open(sheets/"walk.png").tobytes() == images["walk"].tobytes()
    try:
        firered.patch(rom, images)
    except ValueError:
        pass
    else:
        raise AssertionError("Accepted an already modified game.")
    print("PASS both player choices, all mapped pixels, names, cache, repair, original and revision guard")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        test(Path(sys.argv[1]), Path(sys.argv[2]), Path(tmp))
