"""An isolated portrait with the shipped rest mesh. Eyes and groom stay as review context."""

from pathlib import Path
import sys
import bpy
import json

root = Path(__file__).resolve().parent
sys.path[:0] = [str(root), str(root.parent / "skin"), str(root.parent / "head"), str(root.parents[1])]
sys.dont_write_bytecode = True
from mesh import surface, cache
from render import setup, fixed, shot, lighting, still, portrait, MACRO, CLOSE


def material():
    mat = bpy.data.materials.new("02 • Baked skin")
    mat.diffuse_color = (0.495, 0.258, 0.16, 1)
    tree = mat.node_tree

    def node(kind):
        return tree.nodes.new("ShaderNode" + kind)

    def wire(value, target):
        if isinstance(value, bpy.types.NodeSocket):
            tree.links.new(value, target)
        else:
            target.default_value = value

    def calc(op, *values):
        k = node("Math")
        k.operation = op
        for f, i in zip(values, k.inputs):
            wire(f, i)
        return k.outputs[0]

    def vec(op, a, b):
        k = node("VectorMath")
        k.operation = op
        wire(a, k.inputs[0])
        wire(b, k.inputs[1])
        return k.outputs[0]

    def texture(name, uv, filter="Linear"):
        n = node("TexImage")
        n.image = bpy.data.images.load(str(root / "maps" / (name + ".png")))
        n.image.colorspace_settings.name = "sRGB" if name == "Albedo" else "Non-Color"
        n.image.alpha_mode = "CHANNEL_PACKED"
        n.extension = "EXTEND"
        n.interpolation = filter
        n.name = n.label = name
        wire(uv, n.inputs[0])
        return n.outputs

    def split(socket):
        n = node("SeparateXYZ")
        wire(socket, n.inputs[0])
        return n.outputs

    uv = node("TexCoord").outputs["UV"]
    target = tree.nodes["Principled BSDF"]
    target.subsurface_method = "RANDOM_WALK"
    for k, value in [("IOR", 1.44), ("Subsurface Weight", 0.463), ("Subsurface Radius", (1, 0.42, 0.24))]:
        wire(value, target.inputs[k])
    wire(texture("Albedo", uv)[0], target.inputs["Base Color"])
    wire(split(texture("Surface", uv)[0])[1], target.inputs["Roughness"])
    film = texture("Film", uv)
    for k, output in zip(("Specular IOR Level", "Coat Weight", "Coat Roughness"), split(film[0])):
        wire(output, target.inputs[k])
    wire(calc("MULTIPLY", film[1], 2.0), target.inputs["Subsurface Scale"])
    normal = node("NormalMap")
    normal.uv_map = "Surface"
    wire(texture("Normal", uv)[0], normal.inputs["Color"])
    base = texture("MicroHeight", uv, "Cubic")[0]
    local = vec("DIVIDE", vec("SUBTRACT", uv, (0.10, 0.28, 0)), (0.56, 0.28, 1))
    fine = texture("Macro", local, "Cubic")[0]
    x, y, _ = split(local)

    def band(a):
        return calc("MINIMUM", a, calc("SUBTRACT", 1.0, a))

    # The outer cheeks have their own strips. Feed them underneath the original
    # window, leaving every point at full Macro weight unchanged.
    u = split(uv)[0]
    side = calc("GREATER_THAN", u, 0.38)
    start = calc("ADD", 0.06, calc("MULTIPLY", side, 0.56))
    strip = calc("DIVIDE", calc("SUBTRACT", u, start), 0.07)
    packed = node("CombineXYZ")
    wire(calc("MULTIPLY", calc("ADD", strip, side), 0.5), packed.inputs[0])
    wire(y, packed.inputs[1])
    extension = texture("Edges", packed.outputs[0], "Cubic")[0]
    coverage = calc("MULTIPLY", calc("MINIMUM", band(strip), band(y)), 16.0)
    coverage = calc("MINIMUM", 1.0, calc("MAXIMUM", 0.0, coverage))
    coverage.node.name = "Strip weight"
    base = calc("ADD", base, calc("MULTIPLY", coverage, calc("SUBTRACT", extension, base)))
    weight = calc("MULTIPLY", calc("MINIMUM", band(x), band(y)), 24.0)
    weight = calc("MINIMUM", 1.0, calc("MAXIMUM", 0.0, weight))
    value = calc("ADD", base, calc("MULTIPLY", weight, calc("SUBTRACT", fine, base)))
    central = vec("DIVIDE", vec("SUBTRACT", uv, (0.30, 0.375, 0)), (0.15, 0.15, 1))
    core = texture("Central", central, "Cubic")[0]
    x, y, _ = split(central)
    weight = calc("MULTIPLY", calc("MINIMUM", band(x), band(y)), 12.0)
    weight = calc("MINIMUM", 1.0, calc("MAXIMUM", 0.0, weight))
    value = calc("ADD", value, calc("MULTIPLY", weight, calc("SUBTRACT", core, value)))
    bump = node("Bump")
    bump.name = "Height mm"
    wire(normal.outputs[0], bump.inputs["Normal"])
    wire(0.82, bump.inputs["Strength"])
    wire(0.8, bump.inputs["Distance"])
    wire(value, bump.inputs["Height"])
    for k in ("Normal", "Coat Normal"):
        wire(bump.outputs[0], target.inputs[k])
    assert all(l.is_valid for l in tree.links)
    return mat


def create(destination=root / "game.blend"):
    from portrait import save_portrait

    bpy.ops.wm.open_mainfile(filepath=str(root.parent / "skin/skin.blend"))
    scene = bpy.context.scene
    o = scene.objects["Head"]
    m = o.data
    o.data = surface()
    bpy.data.meshes.remove(m)
    o.data.materials.append(material())
    o["meshVersion"] = json.loads((root / "export/Anchors.json").read_text())["meshVersion"]
    bpy.ops.object.select_all(action="DESELECT")
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    save_portrait(scene, destination)


def render(scene, args):
    setup(scene)
    folder = root / "views"
    if args[0] == "portraits":
        for name in ["front", "left45", "right45", "left90", "right90"]:
            portrait(scene, name)
            still(scene, folder / name, 2160, 2700, 96)
        return
    fixed(scene)
    if args[0] == "trial":
        folder = cache / "trial2"
    if args[0] == "coarse":
        mat = scene.objects["Head"].active_material
        tree = mat.node_tree
        tree.links.new(tree.nodes["MicroHeight"].outputs[0], tree.nodes["Height mm"].inputs["Height"])
        folder = root / "review" / "coarse"
    lighting(scene, "game" if args[0] in ("trial", "macro", "coarse") else args[0])
    names = args[1:] or (MACRO if args[0] == "macro" else CLOSE)
    for name in names:
        shot(scene, name)
        still(scene, folder / ((args[0] + "-" if args[0].startswith("rake") else "") + name), 900, 900, 48)


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1 :]
    if "build" in args:
        create()
        args.remove("build")
    if args:
        bpy.ops.wm.open_mainfile(filepath=str(root / "game.blend"))
        render(bpy.context.scene, args)
    print("RESULT PASS", args)
