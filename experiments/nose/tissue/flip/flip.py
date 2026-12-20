"""Extend a copy of the approved stroke. Blender 5.2, lengths in mm."""
import argparse
from math import cos, radians, sin
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent / "deform" / "stroke.blend"
sys.dont_write_bytecode = True
sys.path[:0] = [str(SOURCE.parent), str(HERE.parent)]
from build import ACROSS, HEIGHT as PANEL_HEIGHT, BEND
from motion import FPS, LAST as FREE, smooth

HOLD, LAST = 145, 172
MARK = 23069  # WorkingFace, 4.33 mm right of Contact, 1.75 mm along local Z
INK_RADIUS = 0.0165  # Sheet UV units
WIDTH, HEIGHT = 1080, 960


def mark(obj):
    """Print on the original sheet, so even subframes use the actual render surface."""
    mesh = obj.data
    sheet = mesh.uv_layers["Sheet"]
    centre = next(sheet.uv[l.index].vector[:] for l in mesh.loops if l.vertex_index == MARK)
    obj.vertex_groups.new(name="InkCentre").add([MARK], 1, "REPLACE")
    original = obj.active_material
    original.use_fake_user = True
    ink = original.copy()
    ink.name = "Cotton with registration mark"
    obj.active_material = ink
    tree = ink.node_tree
    shader = tree.nodes["Principled BSDF"]
    base = shader.inputs["Base Color"]
    cotton = base.links[0].from_socket
    uv = tree.nodes.new("ShaderNodeUVMap")
    uv.uv_map = sheet.name
    uv.location = (-820, 840)
    distance = tree.nodes.new("ShaderNodeVectorMath")
    distance.operation = "DISTANCE"
    distance.location = (-590, 840)
    distance.inputs[1].default_value = (*centre, 0)
    tree.links.new(uv.outputs["UV"], distance.inputs[0])
    mask = tree.nodes.new("ShaderNodeValToRGB")
    mask.location = (-330, 840)
    ramp = mask.color_ramp
    ramp.interpolation = "CONSTANT"
    ramp.elements.remove(ramp.elements[1])
    ramp.elements[0].color = (1, 1, 1, 1)
    for radius, value in ((0.34, 0), (0.65, 1), (1, 0)):
        ramp.elements.new(INK_RADIUS * radius).color = (value, value, value, 1)
    tree.links.new(distance.outputs["Value"], mask.inputs["Fac"])
    tint = tree.nodes.new("ShaderNodeMixRGB")
    tint.blend_type = "MULTIPLY"
    tint.location = (50, 840)
    tint.inputs[2].default_value = (0.002, 0.045, 0.33, 1)
    tree.links.new(mask.outputs["Color"], tint.inputs[0])
    tree.links.new(cotton, tint.inputs[1])
    tree.links.new(tint.outputs[0], base)
    sheen = tree.nodes.new("ShaderNodeMath")
    sheen.operation = "MULTIPLY_ADD"
    sheen.location = (340, 840)
    amount = shader.inputs["Sheen Weight"]
    sheen.inputs[1].default_value = -0.85 * amount.default_value
    sheen.inputs[2].default_value = amount.default_value
    tree.links.new(mask.outputs["Color"], sheen.inputs[0])
    tree.links.new(sheen.outputs[0], amount)


# Tangent angles in radians at six-frame intervals. Cup bends both ends,
# lag lets the tips trail the roll, twist separates the near and far corners.
BENDS = (
    (-0.62,  0.03,  0.12),  # lift
    (-0.46,  0.17,  0.16),
    ( 0.24,  0.42,  0.18),
    ( 0.38,  0.77,  0.04),  # acceleration
    (-0.08,  0.82, -0.18),
    (-0.35,  0.36, -0.18),
    (-0.21, -0.28, -0.12),  # change of direction
    ( 0.31, -0.40,  0.10),
    ( 0.12,  0.12,  0.08),
    ( 0.29,  0.05, -0.02),
    ( 0.42, -0.06, -0.16),  # resting drape
)


def angles(frame):
    # Quadratic B-spline, repeated end pose. The first span starts at rest.
    controls = np.array((*BENDS, BENDS[-1]))
    t = min((frame-FREE-9)/6, len(BENDS)-0.5)
    d = abs(t - np.arange(len(controls)))
    weights = np.where(d < 0.5, 0.75-d*d, 0.5*np.maximum(1.5-d, 0)**2)
    return weights @ controls


def shell_indices():
    """Pair the two skins and the three rings of the cut rim as in build.shell."""
    cols = 4*ACROSS + 3*BEND + 1
    grid = np.arange((PANEL_HEIGHT+1)*cols).reshape(-1, cols)
    rim = np.concatenate((grid[:-1, 0], grid[-1, :-1], grid[:0:-1, -1], grid[0, :0:-1]))
    return grid.size, rim


def bent(middle, owner, offset, cup, lag, twist):
    """Integrate tangents along the stack. Rotate each sheet section as a unit."""
    x, y, z = middle.T

    def angle(u):
        return cup*u/14 + lag*(1 - np.exp(-(u/7.8)**2)) + twist*u*z/160

    dx, dy = np.zeros_like(x), np.zeros_like(x)
    for i in range(24):
        theta = angle(x * ((i+0.5)/24))
        dx += np.cos(theta)
        dy += np.sin(theta)
    theta = angle(x)[owner]
    # The neutral surface is 2.7 mm above the contact. No scaling across the rim.
    a = offset[:, 0]
    b = (y[owner]-2.7) + offset[:, 1]
    return np.column_stack(((x*dx/24)[owner] + a*np.cos(theta) - b*np.sin(theta),
                            2.7 + (x*dy/24)[owner] + a*np.sin(theta) + b*np.cos(theta)))


def flex(obj):
    rest = np.empty((len(obj.data.vertices), 3), np.float32)
    obj.data.vertices.foreach_get("co", rest.ravel())
    rest = rest.astype(float)
    count, rim = shell_indices()
    middle = (rest[:count] + rest[count:2*count])/2
    owner = np.concatenate([np.arange(count)]*2 + [rim]*3)
    offset = rest - middle[owner]
    frames = range(FREE, HOLD+1)
    samples = np.empty((len(frames), len(rest)*2))
    for row, frame in zip(samples, frames):
        xy = bent(middle, owner, offset, *angles(frame))
        row[:] = (xy - rest[:, :2]).ravel()

    # Factor the sampled displacements into a small set of native shape keys.
    # No playback script, mesh cache or per-vertex animation channels required.
    values, modes = np.linalg.eigh(samples @ samples.T)
    for i, (value, weights) in enumerate(zip(values[::-1], modes.T[::-1])):
        if value < 1e-5:  # discard modes with less than 0.0032 mm total L2 error
            break
        peak = weights[np.argmax(abs(weights))]
        points = rest.copy()
        points[:, :2] += ((weights @ samples)*peak).reshape(-1, 2)
        key = obj.shape_key_add(name=f"Bend {i+1:02d}", from_mix=False)
        key.data.foreach_set("co", points.astype(np.float32).ravel())
        key.slider_min = -1
        for frame, weight in zip(frames, weights/peak):
            key.value = float(weight) if frame > FREE else 0
            key.keyframe_insert("value", frame=frame)


def animate(scene, obj):
    scene.frame_set(FREE)
    start = obj.matrix_world.translation.copy()
    parent_inverse = obj.parent.matrix_world.inverted()
    camera = scene.objects["Oblique"]
    scene.camera = camera
    key = scene.objects["Key"]
    key.location = (-44, -15, 44)
    key.rotation_euler = (Vector((0, 0, 14)) - key.location).to_track_quat("-Z", "Y").to_euler()
    key.data.energy = 81000
    scene.objects["Fill"].data.energy = 14000
    scene.frame_end = LAST
    scene.render.resolution_x, scene.render.resolution_y = WIDTH, HEIGHT
    for frame, title in ((82, "Lift and bend"), (103, "Turn"), (122, "Catch"),
                         (HOLD, "Inspect")):
        scene.timeline_markers.new(title, frame=frame)

    for frame in range(1, HOLD+1):
        def ramp(a, b):
            return float(smooth((frame-a)/(b-a)))

        lift, turn = ramp(73, 101), ramp(82, 124)
        catch, settle = ramp(104, 128), ramp(124, 144)
        rise = 25.4*lift + 4.5*ramp(87, 111)
        if frame >= FREE:
            centre = start + Vector((1.6*ramp(73, 88) - 9.5*turn + 0.85*settle,
                                     2.2*turn, rise - 5.0*catch + 0.65*settle))
            obj.location = parent_inverse @ centre
            obj.rotation_euler = (radians(90 - 64*ramp(94, 126) + 6*settle),
                                  radians(154*turn - 9*settle),
                                  radians(-9*lift + 15*turn - 4*settle))
            obj.keyframe_insert("location", frame=frame)
            obj.keyframe_insert("rotation_euler", frame=frame)

        # A continuous follow shot. Keep the cap in view during the release.
        follow = ramp(73, 104)
        target = Vector((0.5 + 2.7*ramp(44, 80) + 1.3*follow - 3.6*turn, 2.2*turn,
                         1.6 + 2*ramp(46, 73) + 24.2*follow + 4.5*ramp(87, 111) - 3.3*catch))
        elevation = radians(30 + 6*turn)
        camera.location = target + Vector((0, -cos(elevation), sin(elevation))) * 95
        camera.rotation_euler = (target - camera.location).to_track_quat("-Z", "Y").to_euler()
        camera.data.ortho_scale = 53 - 14*ramp(96, 142)
        camera.keyframe_insert("location", frame=frame)
        camera.keyframe_insert("rotation_euler", frame=frame)
        camera.data.keyframe_insert("ortho_scale", frame=frame)
    scene.frame_set(HOLD)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender -b")
    if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(SOURCE)):
        raise RuntimeError("Cannot load stroke.blend")
    scene = bpy.context.scene
    tissue = scene.objects["Tissue"]
    if (scene.frame_end, scene.render.fps) != (FREE, FPS):
        raise ValueError("Unexpected source timeline")
    mark(tissue)
    flex(tissue)
    animate(scene, tissue)
    folder = args.output.resolve()
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / "flip.blend"
    if "FINISHED" not in bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True,
                                                     relative_remap=False):
        raise RuntimeError("Cannot save the flip")
    print("RESULT", path, LAST, "frames at", FPS, "fps")


if __name__ == "__main__":
    main()
