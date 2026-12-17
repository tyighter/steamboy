"""Package the SteamBoy profile images for the native Mii picker."""

import base64
import io
import json

from PIL import Image
from brawl import nutexb

from heads import source_exports

PORTRAIT_SIZE = 256


def stage_portraits(runtime, destination):
    destination.mkdir(parents=True, exist_ok=True)
    for identity, model in source_exports(runtime):
        manifest = model.with_suffix(".json")
        if not manifest.is_file():
            continue
        profile = json.loads(manifest.read_text(encoding="utf-8-sig"))
        portrait = profile.get("Portrait")
        source = portrait or profile.get("Png")
        if not source:
            continue
        with Image.open(io.BytesIO(base64.b64decode(source, validate=True))) as image:
            pixels = image.convert("RGBA")
        bounds = pixels.getbbox()
        if bounds is None:
            continue
        if not portrait:
            left, top, right, bottom = bounds
            bounds = left, top, right, top + min(bottom - top, right - left)
        pixels = pixels.crop(bounds)
        pixels.thumbnail((236, 236), Image.Resampling.LANCZOS)
        frame = Image.new("RGBA", (PORTRAIT_SIZE, PORTRAIT_SIZE))
        frame.paste(pixels, ((PORTRAIT_SIZE - pixels.width) // 2, (PORTRAIT_SIZE - pixels.height) // 2))
        data = nutexb.build("sbportrait_" + identity[:12], *frame.size, frame.tobytes(), srgb=True)
        (destination / f"{identity}.nutexb").write_bytes(data)
