"""Attach a converted head to the stock fighter's head joint."""

import shutil

import numpy as np
import ssbh_data_py as ssbh

from outfit import WEAPON_MESHES


def attach_head(body, head, output, outfit=None):
    skeleton = ssbh.skel_data.read_skel(str(body / "model.nusktb"))
    neck = next(bone for bone in skeleton.bones if bone.name == "Head")
    head_origin = skeleton.calculate_world_transform(neck)[3, :3]
    body_mesh = ssbh.mesh_data.read_mesh(str(body / "model.numshb"))
    body_model = ssbh.modl_data.read_modl(str(body / "model.numdlb"))
    body_materials = ssbh.matl_data.read_matl(str(body / "model.numatb"))
    output.mkdir(parents=True, exist_ok=True)
    if outfit is not None:
        outfit_mesh = ssbh.mesh_data.read_mesh(str(outfit / "model.numshb"))
        outfit_model = ssbh.modl_data.read_modl(str(outfit / "model.numdlb"))
        outfit_materials = ssbh.matl_data.read_matl(str(outfit / "model.numatb"))
        body_mesh.objects = [mesh for mesh in body_mesh.objects if mesh.name.lower() in WEAPON_MESHES]
        body_model.entries = [entry for entry in body_model.entries if entry.mesh_object_name.lower() in WEAPON_MESHES]
        used_materials = {entry.material_label for entry in body_model.entries}
        body_materials.entries = [entry for entry in body_materials.entries if entry.material_label in used_materials]
        clothes, assignments = outfit_mesh.objects, outfit_model.entries
        for mesh, entry in zip(clothes, assignments, strict=True):
            mesh.name = entry.mesh_object_name = "SteamBoyOutfit"
        body_mesh.objects += clothes
        body_model.entries += assignments
        body_materials.entries += outfit_materials.entries
        for texture in outfit.glob("*.nutexb"):
            shutil.copyfile(texture, output / texture.name)
    head_mesh = ssbh.mesh_data.read_mesh(str(head / "model.numshb"))
    head_model = ssbh.modl_data.read_modl(str(head / "model.numdlb"))
    head_materials = ssbh.matl_data.read_matl(str(head / "model.numatb"))
    assert len(head_mesh.objects) == len(head_model.entries)

    added_meshes = []
    added_assignments = []
    for obj, assignment in zip(head_mesh.objects, head_model.entries):
        original_positions = obj.positions[0].data
        points = original_positions + np.array([head_origin[0], head_origin[1], head_origin[2]], dtype=np.float32)
        indices = obj.vertex_indices
        added_meshes.append(ssbh.mesh_data.MeshObjectData(
            "SteamBoyHeadShape", obj.subindex, vertex_indices=indices,
            positions=[ssbh.mesh_data.AttributeData("Position0", points)], normals=obj.normals,
            tangents=obj.tangents, texture_coordinates=obj.texture_coordinates,
            bone_influences=[ssbh.mesh_data.BoneInfluence(
                "Head", [ssbh.mesh_data.VertexWeight(i, 1.0) for i in range(len(points))])]))
        added_assignments.append(ssbh.modl_data.ModlEntryData(
            "SteamBoyHeadShape", obj.subindex, assignment.material_label))

    body_mesh.objects += added_meshes
    body_model.entries += added_assignments
    body_materials.entries += head_materials.entries
    body_mesh.save(str(output / "model.numshb"))
    body_model.save(str(output / "model.numdlb"))
    body_materials.save(str(output / "model.numatb"))
    ssbh.meshex_data.MeshExData.from_mesh_objects(body_mesh.objects).save(str(output / "model.numshexb"))
    print("Attached", len(added_meshes), "head meshes at", head_origin)


