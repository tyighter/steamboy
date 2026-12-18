"""Install isolated builder dependencies and prepare local game inputs on first use."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

COMMON = ["numpy==2.4.6", "pillow==13.0.0"]
PACKAGES = {
    "sprites": [],
    "sm64": [],
    "diamond": ["UnityPy==1.25.2"],
    "smash": ["ssbh-data-py==0.9.1", "zstandard==0.25.0"],
    "totk": ["texture2ddecoder==1.0.6", "oead==1.3.0", "zstandard==0.25.0", "astc-encoder-py==0.1.12"],
}
MODELS = (
    "Armor_205.Armor_205_RaulSkin_Upper", "Link.Link_RaulSkin", "Link.Link_RaulSkin_RightHand", "Armor_001.Armor_001_Head_A",
    "Armor_001.Armor_001_Head_B", "Armor_1043.Armor_1043_Lower", "Armor_1043.Armor_1043_RaulSkin_Upper",
    "Armor_1071.Armor_1071_RaulSkin_Upper", "Armor_999.Armor_999_Head",
)
TEXTURES = ("Armor_001_Hood_Alb.0", "Armor_1071_Upper_Emc", "Link_Head_AO", "Link_Head_Red_Alb", "Link_RaulSkin_Alb")


def prepare_totk(romfs, kit, runtime):
    kit.mkdir(parents=True, exist_ok=True)
    converter = kit / "converter"
    converter.mkdir(exist_ok=True)
    for item in runtime.iterdir():
        if item.suffix in (".dll", ".json") and item.is_file():
            shutil.copyfile(item, converter / item.name)
    donor = kit / "donor"
    if (donor / "complete").exists():
        return
    rows = {row["path"]: row for row in json.loads((romfs / "index.json").read_bytes())["files"]}
    with tempfile.TemporaryDirectory(dir=kit) as tmp, (romfs / "romfs.bin").open("rb") as stream:
        work = Path(tmp)
        def extract(name, header=False):
            row = rows[name]
            stream.seek(row["offset"])
            size = 80 if header else row["size"]
            data = stream.read(size)
            if len(data) != size:
                raise ValueError(f"Incomplete RomFS entry {name}")
            path = work / ("NativeRGBA8-header.bin" if header else Path(name).name)
            path.write_bytes(data)
            return path
        models = [extract(f"Model/{name}.bfres.mc") for name in MODELS]
        for name in TEXTURES:
            extract(f"TexToGo/{name}.txtg")
        extract("TexToGo/ChuchuLiquid.txtg", True)
        subprocess.run(["dotnet", converter / "converter.dll", *models], check=True, stdout=subprocess.DEVNULL)
        donor.mkdir(exist_ok=True)
        for item in work.iterdir():
            item.replace(donor / item.name)
        (donor / "complete").touch()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("key", choices=PACKAGES)
    parser.add_argument("game", type=Path)
    parser.add_argument("deps", type=Path)
    parser.add_argument("--install", action="store_true")
    parser.add_argument("--bundled", action="store_true")
    args = parser.parse_args()
    if sys.version_info[:2] != (3, 11) or sys.maxsize < 2**32:
        parser.error("Avatar tools require the x64 Python 3.11 runtime. Extract a fresh SteamBoy ZIP.")
    if not (args.deps / "complete").is_file() and (args.bundled or not os.environ.get("STEAMBOY_EXISTING_PACKAGES")):
        if not args.install:
            parser.error("Select Install mod in SteamBoy to set up the Python tools.")
        args.deps.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=args.deps.parent) as tmp:
            target = Path(tmp) / "packages"
            command = [sys.executable, "-I", "-m", "pip", "--isolated", "install",
                       "--disable-pip-version-check", "--only-binary=:all:", "--target", target]
            if args.bundled:
                tools = Path(__file__).resolve().parent
                command += ["--no-index", "--no-cache-dir", "--no-compile",
                            "--find-links", tools / "wheels", "--require-hashes",
                            "-r", tools / "requirements-win311.lock"]
            else:
                command += [*COMMON, *PACKAGES[args.key]]
            subprocess.run(command, check=True)
            (target / "complete").touch()
            try:
                target.rename(args.deps)
            except OSError:
                # Another setup can finish first. Never overwrite that cache.
                if not (args.deps / "complete").is_file():
                    raise
    if args.key == "totk":
        prepare_totk(args.game / "game/romfs", args.game / "tools/steamboy-avatar-v1",
                     Path(__file__).parent / "TotK/runtime")


if __name__ == "__main__":
    main()
