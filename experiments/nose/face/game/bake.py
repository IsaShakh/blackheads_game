"""Bake the approved Cycles graph as unlit, signed fields over flat UV triangles."""

import sys
from pathlib import Path
import bpy
import numpy as np

root = Path(__file__).resolve().parent
sys.path[:0] = [str(root), str(root.parent / "skin")]
sys.dont_write_bytecode = True
from mesh import build, cache
from render import setup, still

dest = cache / ("rebake" if "repeat" in sys.argv else "bake")
dest.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
with bpy.data.libraries.load(str(root.parent / "skin/skin.blend")) as (_, data):
    data.materials = ["Portrait • Skin 02"]
mat = data.materials[0]
s = bpy.context.scene
s.render.engine = "CYCLES"
setup(s)
s.view_settings.view_transform = "Raw"
s.view_settings.look = "None"
s.render.film_transparent = True
s.render.image_settings.color_mode = "RGBA"
s.render.image_settings.color_depth = "16"
s.cycles.use_denoising = False
s.cycles.pixel_filter_type = "GAUSSIAN"
s.render.filter_size = 0.01
s.cycles.max_bounces = 0
s.cycles.use_auto_tile = True
s.cycles.tile_size = 2048
a = np.load(cache / "projection.npz")
uv = a["v"]
# Work at millimetric scale for robust ray/triangle tests.
m = build("Transfer", np.column_stack([uv * 1000, np.zeros(len(uv))]), a["t"])
for name in ("Tint", "Zones", "Margin", "Film", "Follicle", "Relief", "Shape", "Rest", "Detail"):
    layer = m.color_attributes.new(name=name, type="FLOAT_COLOR", domain="POINT")
    raw = a[name]
    buf = np.ones((len(uv), 4), "f")
    buf[:, : raw.shape[1]] = raw
    layer.data.foreach_set("color", buf.ravel())
o = bpy.data.objects.new(m.name, m)
s.collection.objects.link(o)
m.materials.append(mat)
mat.cycles.emission_sampling = "NONE"
cam = bpy.data.objects.new("Atlas", bpy.data.cameras.new("Ortho"))
s.collection.objects.link(cam)
s.camera = cam
cam.data.type = "ORTHO"
cam.data.sensor_fit = "HORIZONTAL"
cam.data.clip_end = 2000
tree = mat.node_tree
g = tree.nodes["Skin"]
src = g.node_tree
old = next(n for n in src.nodes if n.type == "TEX_COORD")
rest = src.nodes.new("ShaderNodeVertexColor")
rest.layer_name = "Rest"
for link in list(old.outputs["Object"].links):
    src.links.new(rest.outputs["Color"], link.to_socket)
assert not old.outputs["Object"].links
em = tree.nodes.new("ShaderNodeEmission")
tree.links.new(em.outputs[0], tree.nodes["Material Output"].inputs["Surface"])


def rgb(*fields):
    node = tree.nodes.new("ShaderNodeCombineXYZ")
    for spec, target in zip(fields, node.inputs):
        gain, offset = 1.0, 0.0
        if isinstance(spec, tuple):
            spec, gain, offset = spec
        value = g.outputs[spec] if isinstance(spec, str) else spec
        if gain != 1.0 or offset:
            op = tree.nodes.new("ShaderNodeMath")
            op.operation = "MULTIPLY_ADD"
            tree.links.new(value, op.inputs[0])
            op.inputs[1].default_value, op.inputs[2].default_value = gain, offset
            value = op.outputs[0]
        tree.links.new(value, target)
    return node.outputs[0]


def attribute(name):
    node = tree.nodes.new("ShaderNodeVertexColor")
    node.layer_name = name
    return node.outputs[0]


shape = tree.nodes.new("ShaderNodeSeparateXYZ")
tree.links.new(attribute("Shape"), shape.inputs[0])
height = rgb(("Height mm", 1.25, 0.5), ("Pits mm", -7.5, 0.2), ("Micro mm", 3.0, 0.5))
fields = {
    "Albedo": g.outputs["Base color"],
    "Normal": attribute("Detail"),
    "Surface": rgb(shape.outputs[0], "Roughness", shape.outputs[1]),
    "Film": rgb("Broad", "Coat", "Coat roughness"),
    "Zones": rgb(("Scatter mm", 0.5, 0), "Softness", "Oil"),
    "Relief": height,
    "Macro": height,
    "Central": height,
    "EdgeR": height,
    "EdgeL": height,
}
for name, value in fields.items():
    if "subset" in sys.argv and name not in sys.argv:
        continue
    detail = name == "Macro"
    cam.location = (375, 450, 120) if name == "Central" else (380, 420, 120) if detail else (500, 500, 120)
    cam.data.ortho_scale = 150 if name == "Central" else 560 if detail else 1000
    tree.links.new(value, em.inputs["Color"])
    if name.startswith("Edge"):
        cam.location = (95 if name == "EdgeR" else 655, 420, 120)
        cam.data.ortho_scale = 70
        still(s, dest / name, 1024, 4096, 1)
    else:
        still(s, dest / name, 8192 if detail else 4096, 4096, 1)
print("RESULT PASS", dest)
