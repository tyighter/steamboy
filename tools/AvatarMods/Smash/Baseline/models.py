"""Convert head and headwear meshes to Smash model resources."""

from pathlib import Path
import io
import sys

import numpy as np
from PIL import Image
import ssbh_data_py as ssbh
from brawl import nutexb

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from export_mii_head import read_glb


def read_accessor(document, binary, index):
    accessor = document["accessors"][index]
    view = document["bufferViews"][accessor["bufferView"]]
    dtype = np.dtype({5121: "u1", 5123: "<u2", 5125: "<u4", 5126: "<f4"}[accessor["componentType"]])
    width = {"VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16, "SCALAR": 1}[accessor["type"]]
    return np.ndarray(
        (accessor["count"], width), dtype, binary,
        view.get("byteOffset", 0) + accessor.get("byteOffset", 0),
        (view.get("byteStride", width * dtype.itemsize), dtype.itemsize))


def pack(source, donor, output, key, part_filter=None, hats=False, lens_donor=None, fit_skeleton=None):
    document, binary = read_glb(source)
    rig = document["skins"][0]
    head_joint = next(i for i, node in enumerate(rig["joints"]) if document["nodes"][node].get("name") == "Head")
    matrices = read_accessor(document, binary, rig["inverseBindMatrices"]).reshape(-1, 4, 4)
    head_origin = np.linalg.inv(matrices[head_joint])[3, :3]
    outfit = None
    if fit_skeleton is not None:
        from outfit import OutfitRig
        outfit = OutfitRig(document, binary, fit_skeleton)
    model = ssbh.modl_data.read_modl(str(donor / "model.numdlb"))
    mesh = ssbh.mesh_data.MeshData()
    matl = ssbh.matl_data.MatlData()
    assignments, objects, materials = [], [], []
    output.mkdir(parents=True, exist_ok=True)
    prefix = key
    for suffix, color in (("nor", (128, 128, 255, 255)), ("prm", (0, 150, 255, 32))):
        destination = output / f"{prefix}_{suffix}.nutexb"
        pixels = Image.new("RGBA", (16, 16), color)
        destination.write_bytes(nutexb.build(destination.stem, *pixels.size, pixels.tobytes(), srgb=False))
    mesh_name = model.entries[0].mesh_object_name
    for part in document["meshes"]:
        if part_filter is not None and part["name"] not in part_filter:
            continue
        for surface in part["primitives"]:
            material_id = surface["material"]
            material = document["materials"][material_id]
            factor = material["pbrMetallicRoughness"].get("baseColorFactor", [1, 1, 1, 1])
            transparent = material.get("alphaMode") == "BLEND"
            image = document["images"][document["textures"][material["pbrMetallicRoughness"]["baseColorTexture"]["index"]]["source"]]
            image_view = document["bufferViews"][image["bufferView"]]
            offset = image_view["byteOffset"]
            pixels = Image.open(io.BytesIO(binary[offset:offset + image_view["byteLength"]])).convert("RGBA")
            size = tuple(1 << (dimension - 1).bit_length() for dimension in pixels.size)
            if size != pixels.size:
                pixels = pixels.resize(size, Image.Resampling.LANCZOS)
            if factor[3] < 1:
                pixels.putalpha(pixels.getchannel("A").point(lambda alpha: round(alpha * factor[3])))
            label = f"hatless_{key}_{material_id:02}"
            (output / f"{label}.nutexb").write_bytes(nutexb.build(label, *pixels.size, pixels.tobytes(), srgb=True))

            attrs = surface["attributes"]
            index = read_accessor(document, binary, surface["indices"]).ravel()
            used, indices = np.unique(index, return_inverse=True)
            indices = indices.astype(np.uint32)
            positions = read_accessor(document, binary, attrs["POSITION"])[used]
            normals = read_accessor(document, binary, attrs["NORMAL"])[used]
            if outfit is not None:
                positions, normals, influences = outfit.fit(positions, normals, attrs, used)
            else:
                positions = ((positions - head_origin) * (9.5 * 1.34) +
                             [0, -0.40 + 0.52 * 1.34, -0.15 * 1.34]).astype(np.float32)
                influences = [ssbh.mesh_data.BoneInfluence(
                    "TopN", [ssbh.mesh_data.VertexWeight(i, 1.0) for i in range(len(used))])]
            if hats:
                # Smash attaches headgear below the private body model's head origin.
                # Give the exported hat room for the uncovered hairstyle under its brim.
                positions[:, (0, 2)] *= 1.34
                brim_height = float(positions[:, 1].min())
                positions[:, 1] = brim_height + 1.20 + (positions[:, 1] - brim_height) * 1.28
                positions[:, 2] -= 0.24
            uv = read_accessor(document, binary, attrs["TEXCOORD_0"])[used]
            tan = np.nan_to_num(ssbh.mesh_data.calculate_tangents_vec4(positions, normals, uv, indices))
            attr = ssbh.mesh_data.AttributeData
            n = len(objects)
            objects.append(ssbh.mesh_data.MeshObjectData(
                mesh_name, n, vertex_indices=indices, positions=[attr("Position0", positions)],
                normals=[attr("Normal0", normals)], tangents=[attr("Tangent0", tan)],
                texture_coordinates=[attr("map1", uv)], bone_influences=influences))
            assignments.append(ssbh.modl_data.ModlEntryData(mesh_name, n, label))
            shaders = ssbh.matl_data.read_matl(str(donor / "model.numatb")).entries
            template = next((entry for entry in shaders if entry.shader_label.endswith("_sort") == transparent), shaders[0])
            if part["name"] == "glasses" and transparent:
                template = next(entry for entry in ssbh.matl_data.read_matl(str(lens_donor)).entries
                                if entry.material_label == "alp_bayonetta_003_renz")
                vectors = template.vectors
                for vector in vectors:
                    if vector.param_id.name == "CustomVector14":
                        vector.data = [*vector.data[:3], factor[3]]
                template.vectors = vectors
            template.material_label = label
            textures = template.textures
            for texture in textures:
                if texture.param_id.name == "Texture0":
                    texture.data = label
                elif texture.param_id.name == "Texture4":
                    texture.data = f"{prefix}_nor"
                elif texture.param_id.name == "Texture6":
                    texture.data = f"{prefix}_prm"
            template.textures = textures
            materials.append(template)
    mesh.objects = objects
    matl.entries = materials
    model.entries = assignments
    mesh.save(str(output / "model.numshb"))
    matl.save(str(output / "model.numatb"))
    model.save(str(output / "model.numdlb"))
    ssbh.meshex_data.MeshExData.from_mesh_objects(objects).save(str(output / "model.numshexb"))
    print(f"{key}: {len(objects)} material surfaces")


