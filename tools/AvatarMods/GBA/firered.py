"""FireRed US 1.0 graphics adapter. Offsets follow pret/pokefirered's BPRE symbols."""
import hashlib
import zlib
import struct

SOURCE_SHA256 = "3d0c79f1627022e18765766f6cb5ea067f6b5bf7dca115552189ad65a5c3a8ac"
SIZE = 0x1000000
ROM_BASE = 0x08000000
OUTPUT = "steamboyfr.gba"


def source(game):
    if not (game / "Pokemon Fulldex.exe").is_file():
        raise ValueError("Select the FullDex installation folder.")
    for directory in (game / "roms", game / "roms/GBA", game):
        for path in directory.glob("*.gba"):
            if path.name.lower() == OUTPUT or path.stat().st_size != SIZE:
                continue
            with path.open("rb") as f:
                f.seek(0xac)
                if f.read(4) != b"BPRE":
                    continue
                f.seek(0)
                data = f.read()
            if hashlib.sha256(data).hexdigest() == SOURCE_SHA256:
                return path, data
    raise ValueError("FullDex needs an unmodified English FireRed 1.0 (BPRE) in roms or roms/GBA.")


def tiles(image, order=bytes(range(256))):
    # OBJ tiles are 8x8 in 1D order, left pixel in the low nibble.
    data = bytearray()
    for y in range(0, image.height, 8):
        for x in range(0, image.width, 8):
            pixels = image.crop((x, y, x+8, y+8)).tobytes().translate(order)
            data.extend(lo | (hi << 4) for lo, hi in zip(pixels[::2], pixels[1::2]))
    return data


def literal_lz(raw):
    # GBA type 0x10 with eight literals per flag. Space is reserved in unused
    # ROM padding, so we never need to fit a variable-length stream in place.
    data = bytearray(struct.pack("<I", 0x10 | len(raw) << 8))
    for pos in range(0, len(raw), 8):
        data.append(0)
        data.extend(raw[pos:pos+8])
    return data


def field_palette(rom, colours):
    # Bikes and field actions share the walking palette. Preserve its general
    # light/dark ordering without changing the colours of any avatar pixels.
    original = struct.unpack_from("<16H", rom, 0x35b968)
    def distance(i, j):
        return sum((((original[i] >> s) & 31) - ((colours[j] >> s) & 31))**2 for s in (0, 5, 10))
    choices = sorted((distance(i, j), i, j) for i in range(1, 16) for j in range(1, 16))
    used = set()
    order = bytearray(256)
    for _, dest, src in choices:
        if not order[src] and dest not in used:
            order[src] = dest
            used.add(dest)
            struct.pack_into("<H", rom, 0x35b968 + dest*2, colours[src])
            struct.pack_into("<H", rom, 0x35e968 + dest*2, colours[src])
    return order


def match_crc(data):
    # FullDex uses the GBA CRC for its zoom and field features. Keep it
    # stable across sprite changes using four unused padding bytes. FullDex
    # still identifies this as a distinct hack by SHA-1 with a separate save.
    tail = bytearray(4)
    start = zlib.crc32(memoryview(data)[:-4])
    base = zlib.crc32(tail, start)
    columns = {}
    for bit in range(32):
        mask = 1 << bit
        value = zlib.crc32(mask.to_bytes(4, 'little'), start) ^ base
        while value:
            key = value.bit_length()
            if key not in columns:
                columns[key] = value, mask
                break
            old, bits = columns[key]
            value ^= old
            mask ^= bits
    delta, result = base ^ 0xdd88761c, 0
    while delta:
        value, mask = columns[delta.bit_length()]
        delta ^= value
        result ^= mask
    data[-4:] = result.to_bytes(4, 'little')


def patch(base, images):
    if hashlib.sha256(base).hexdigest() != SOURCE_SHA256:
        raise ValueError("Unsupported FireRed revision.")
    rom = bytearray(base)
    rgb = images["front"].getpalette()
    colours = [sum((rgb[i+c] >> 3) << (5*c) for c in range(3)) for i in range(0, 48, 3)]
    order = field_palette(rom, colours)
    # South, north, west. FireRed mirrors west for east, and has no diagonal slots.
    walk = [(c, 0) for c in (0, 4, 6)] + [(c, r) for c in (0, 4, 6) for r in (1, 2)]
    run = [(c, r) for c in (0, 4, 6) for r in (0, 1, 2)]
    for table in (0x3a00a0, 0x3a0188):
        for i, (col, row) in enumerate(walk + run):
            sheet = images["walk" if i < 9 else "run"]
            x, y = 16*col, 32*row
            offset = struct.unpack_from("<I", base, table + i*8)[0] - ROM_BASE
            rom[offset:offset+256] = tiles(sheet.crop((x, y, x+16, y+32)), order)

    # Trainer front and palette tables. Use the same main avatar for either
    # player choice. Back frames are raw tiles referenced by two sets of pointers.
    front = literal_lz(tiles(images["front"]))
    palette = literal_lz(struct.pack("<16H", *colours))
    for offset, blob in ((0xf50000, front), (0xf50a00, palette)):
        if base[offset:offset+len(blob)] != b"\xff"*len(blob):
            raise ValueError("Expected unused graphics space.")
        rom[offset:offset+len(blob)] = blob
    for index, back in enumerate((0xe69ebc, 0xe6c6bc)):
        trainer = 135 + index
        struct.pack_into("<I", rom, 0x23957c + trainer*8, ROM_BASE + 0xf50000)
        struct.pack_into("<I", rom, 0x239a1c + trainer*8, ROM_BASE + 0xf50a00)
        struct.pack_into("<I", rom, 0x239fd4 + index*8, ROM_BASE + 0xf50a00)
        # Native playback is 1,2,3,4,0 (20,6,6,24,1 ticks). Hold the windup.
        for slot, frame in enumerate((3, 0, 0, 1, 2)):
            x = frame*64
            offset = back + slot*2048
            rom[offset:offset+2048] = tiles(images["back"].crop((x, 0, x+64, 64)))
    if len(rom) != SIZE:
        raise ValueError("Invalid sprite dimensions.")
    match_crc(rom)
    if zlib.crc32(rom) != zlib.crc32(base):
        raise ValueError("FireRed compatibility checksum mismatch.")
    return rom
