"""Retarget a SteamBoy outfit to the common Mii Fighter skeleton."""

from collections import defaultdict

import numpy as np
import ssbh_data_py as ssbh

from models import read_accessor

OUTFIT_PARTS = {"body", "costume", "shirt", "trousers", "shoes", "gloves", "wristwear", "ring"}
WEAPON_MESHES = {"gunshape", "miiswordsman_sheath_highshape", "miiswordsman_sheath_lowshape",
                 "miis_sword_vis_o_objshape"}
AXIS_SCALE = np.array([10., 8.8, 10.], dtype=np.float32)


def bone_names():
    names = {"Hips": "Hip", "Spine": "Waist", "Chest": "Bust", "Neck": "Neck", "Head": "Head"}
    limbs = {"Shoulder": "Clavicle", "UpperArm": "Shoulder", "LowerArm": "Arm", "Hand": "Hand",
             "UpperLeg": "Leg", "LowerLeg": "Knee", "Foot": "Foot", "Toes": "Toe"}
    fingers = ("Index", "Middle", "Ring", "Little", "Thumb")
    joints = ("Proximal", "Intermediate", "Distal")
    for side in ("Left", "Right"):
        names.update({side + source: target + side[0] for source, target in limbs.items()})
        names.update({side + finger + joint: f"Finger{side[0]}{digit}{segment}"
                      for digit, finger in enumerate(fingers, 1) for segment, joint in enumerate(joints, 1)})
    return names


class OutfitRig:
    def __init__(self, document, binary, skeleton):
        self.document = document
        self.binary = binary
        skin = document["skins"][0]
        matrices = read_accessor(document, binary, skin["inverseBindMatrices"]).reshape(-1, 4, 4)
        origins = np.linalg.inv(matrices)[:, 3, :3]
        native = {bone.name: skeleton.calculate_world_transform(bone)[3, :3] for bone in skeleton.bones}
        parents = {child: index for index, node in enumerate(document["nodes"])
                   for child in node.get("children", [])}
        mapping = bone_names()
        named_joints = {node: i for i, node in enumerate(skin["joints"])
                        if document["nodes"][node].get("name") in mapping}
        self.targets, translations = [], []
        for node in skin["joints"]:
            while node not in named_joints and node in parents:
                node = parents[node]
            anchor = named_joints.get(node)
            name = mapping[document["nodes"][node]["name"]] if anchor is not None else "Hip"
            source = origins[anchor] if anchor is not None else origins[0]
            self.targets.append(name)
            translations.append(native[name] - source * AXIS_SCALE)
        self.translations = np.asarray(translations, dtype=np.float32)

    def fit(self, positions, normals, attributes, used):
        joints = read_accessor(self.document, self.binary, attributes["JOINTS_0"])[used]
        weights = read_accessor(self.document, self.binary, attributes["WEIGHTS_0"])[used].astype(np.float32)
        totals = weights.sum(axis=1)
        if (totals <= 0).any():
            raise ValueError("The avatar outfit contains vertices without skin weights.")
        weights /= totals[:, None]
        points = positions * AXIS_SCALE + (self.translations[joints] * weights[:, :, None]).sum(axis=1)
        normals = normals / AXIS_SCALE
        normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)
        by_bone = defaultdict(list)
        for vertex, (joint_row, weight_row) in enumerate(zip(joints, weights)):
            weights_by_bone = defaultdict(float)
            for joint, weight in zip(joint_row, weight_row):
                if weight > 0:
                    weights_by_bone[self.targets[joint]] += float(weight)
            for bone, weight in weights_by_bone.items():
                by_bone[bone].append(ssbh.mesh_data.VertexWeight(vertex, weight))
        return points, normals, [ssbh.mesh_data.BoneInfluence(name, vertices) for name, vertices in by_bone.items()]
