"""Extract a neutral, hatless Mii head and its rig from a SteamBoy avatar GLB."""

import argparse
import json
import struct
import tempfile
from pathlib import Path


JSON_CHUNK = 0x4E4F534A
BIN_CHUNK = 0x004E4942


def read_glb(path):
    data = path.read_bytes()
    magic, version, size = struct.unpack_from("<4sII", data)
    if magic != b"glTF" or version != 2 or size != len(data):
        raise ValueError("Expected a complete glTF 2 binary file.")
    json_size, json_type = struct.unpack_from("<II", data, 12)
    bin_start = 20 + json_size
    bin_size, bin_type = struct.unpack_from("<II", data, bin_start)
    if json_type != JSON_CHUNK or bin_type != BIN_CHUNK or bin_start + 8 + bin_size != size:
        raise ValueError("Expected an embedded GLB mesh and textures.")
    return json.loads(data[20:bin_start]), memoryview(data)[bin_start + 8:]


def select_parts(document):
    meshes = {mesh["name"]: mesh for mesh in document["meshes"]}
    if "head" not in meshes:
        raise ValueError("This export has no head mesh.")
    parts = {"head": "head"}
    has_hat = "headwear" in meshes
    for part in ("hair", "glasses"):
        uncovered = part + "_uncovered"
        if uncovered in meshes:
            parts[part] = uncovered
        elif not has_hat and part in meshes:
            parts[part] = part
        elif has_hat and not document.get("extras", {}).get("steamboyUncovered" + part.title()):
            raise ValueError("Re-export the avatar so it includes the appearance beneath the hat.")
    return parts, meshes


def extract_head(document, binary):
    parts, source_meshes = select_parts(document)
    source = {key: document.pop(key, []) for key in
              ("meshes", "accessors", "materials", "textures", "images", "samplers", "bufferViews")}
    document.pop("animations", None)
    source_extras = document.pop("extras", {})
    output = bytearray()
    remapped = {key: {} for key in source}

    def copy_index(table, index):
        indices = remapped[table]
        if index not in indices:
            entry = source[table][index]
            update_entry(table, entry)
            entries = document.setdefault(table, [])
            indices[index] = len(entries)
            entries.append(entry)
        return indices[index]

    def update_entry(table, entry):
        if table == "bufferViews":
            offset, size = entry.get("byteOffset", 0), entry["byteLength"]
            if entry["buffer"] != 0 or offset + size > len(binary):
                raise ValueError("The avatar references data outside its binary buffer.")
            output.extend(b"\0" * (-len(output) % 4))
            entry["byteOffset"] = len(output)
            output.extend(binary[offset:offset + size])
        elif table == "accessors":
            if "bufferView" in entry:
                entry["bufferView"] = copy_index("bufferViews", entry["bufferView"])
            for sparse in entry.get("sparse", {}).values():
                if isinstance(sparse, dict) and "bufferView" in sparse:
                    sparse["bufferView"] = copy_index("bufferViews", sparse["bufferView"])
        elif table == "images":
            entry["bufferView"] = copy_index("bufferViews", entry["bufferView"])
        elif table == "textures":
            entry["source"] = copy_index("images", entry["source"])
            if "sampler" in entry:
                entry["sampler"] = copy_index("samplers", entry["sampler"])
        elif table == "materials":
            for owner in (entry, entry.get("pbrMetallicRoughness", {})):
                for name, value in owner.items():
                    if name.endswith("Texture") and isinstance(value, dict) and "index" in value:
                        value["index"] = copy_index("textures", value["index"])

    document["meshes"] = []
    mesh_indices = {}
    for part, name in parts.items():
        mesh = source_meshes[name]
        mesh["name"] = part
        for surface in mesh["primitives"]:
            for attributes in (surface["attributes"], *surface.get("targets", [])):
                for name, index in attributes.items():
                    attributes[name] = copy_index("accessors", index)
            if "indices" in surface:
                surface["indices"] = copy_index("accessors", surface["indices"])
            if "material" in surface:
                surface["material"] = copy_index("materials", surface["material"])
        mesh_indices[part] = len(document["meshes"])
        document["meshes"].append(mesh)

    for skin in document.get("skins", []):
        if "inverseBindMatrices" in skin:
            skin["inverseBindMatrices"] = copy_index("accessors", skin["inverseBindMatrices"])

    fitted_nodes = {}
    for node in document["nodes"]:
        if "mesh" not in node:
            continue
        part = node["name"]
        if part in parts:
            fitted_nodes[part] = node
            node["mesh"] = mesh_indices[part]
        else:
            node.pop("mesh")
            node.pop("skin", None)
            node.pop("weights", None)

    if "head" not in fitted_nodes:
        raise ValueError("The head has no scene node.")
    # A hat may hide the original hair or glasses node entirely.
    head_node = fitted_nodes["head"]
    for part, mesh_index in mesh_indices.items():
        if part not in fitted_nodes:
            node = {key: value for key, value in head_node.items() if key not in ("children", "weights")}
            node.update(name=part, mesh=mesh_index)
            document["scenes"][document.get("scene", 0)]["nodes"].append(len(document["nodes"]))
            document["nodes"].append(node)

    neutral_materials = remapped["materials"].copy()
    expressions = {
        expression: {
            str(neutral_materials[int(material)]): copy_index("materials", variant)
            for material, variant in materials.items()
            if int(material) in neutral_materials
        }
        for expression, materials in source_extras.get("steamboyFaceExpressions", {}).items()
    }
    if expressions:
        document["extras"] = {"steamboyFaceExpressions": expressions}

    document["buffers"] = [{"byteLength": len(output)}]
    return output


def export_head(source, destination):
    if source.resolve() == destination.resolve():
        raise ValueError("Choose a separate file for the hatless head.")
    document, binary = read_glb(source)
    output = extract_head(document, binary)
    metadata = json.dumps(document, separators=(",", ":")).encode()
    metadata += b" " * (-len(metadata) % 4)
    output.extend(b"\0" * (-len(output) % 4))
    destination.parent.mkdir(parents=True, exist_ok=True)
    result = tempfile.NamedTemporaryFile(dir=destination.parent, suffix=".glb", delete=False)
    temporary = Path(result.name)
    try:
        with result:
            result.write(struct.pack("<4sII", b"glTF", 2, 28 + len(metadata) + len(output)))
            result.write(struct.pack("<II", len(metadata), JSON_CHUNK))
            result.write(metadata)
            result.write(struct.pack("<II", len(output), BIN_CHUNK))
            result.write(output)
        temporary.replace(destination)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("destination", type=Path)
    args = parser.parse_args()
    export_head(args.source, args.destination)


if __name__ == "__main__":
    main()
