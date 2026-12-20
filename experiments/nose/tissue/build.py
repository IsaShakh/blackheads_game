"""Build the folded tissue from an empty Blender 5.2 scene. All lengths are mm."""
import argparse
from math import cos, radians, sin
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector

HERE = Path(__file__).resolve().parent
ANGLES = (0, 45, 60)
THICKNESS = 0.22
ROLL = radians(-11)
ACROSS, HEIGHT, BEND = 100, 84, 14  # intervals per panel, vertical edge and half turn


def sheet():
    """Trace one strip through four panels and three alternating rounded folds."""
    # The first panel runs right to left. The air gaps narrow under the centre.
    ends = (11.4, -11.4, 12.9, -11.8, 14.15)
    radii = (0.67, 0.55, 0.60)
    x, y = [], []
    depth = 0.
    for i, (start, end) in enumerate(zip(ends, ends[1:])):
        x.extend(np.linspace(start, end, ACROSS, endpoint=False))
        y.extend([depth] * ACROSS)
        if i < len(radii):
            r = radii[i]
            a = np.linspace(0, np.pi, BEND, endpoint=False)
            x.extend(end + (-1)**(i+1) * r * np.sin(a))
            y.extend(depth + r * (1 - np.cos(a)))
            depth += 2 * r
    x.append(ends[-1])
    y.append(depth)
    x, y = np.array(x), np.array(y)
    z = np.linspace(-10.5, 10.5, HEIGHT+1)[:, None]

    # Stagger the open ends and let the cut edges bow towards the folds.
    u, v, layer = x / 11.4, z / 10.5, y / depth
    x = x + u**2 * (0.35*np.sin(3*v + 1.8*layer) + 0.22*v - 0.15)
    z = z + v**2 * (0.35*np.sin(3.2*u - 1.3*v) + 0.18*np.sin(6*u + v))
    z = z + layer*(1.4*u + 0.67) + 0.48*np.sin(5.8*layer)

    u, v = x / 11.4, z / 10.5

    def bell(t):
        return np.exp(-t*t)

    # Compute the air gaps at the same physical position for all four layers.
    y = y * (0.52 + 0.31*u*u + 0.26*v*v + 0.07*np.sin(3*u+4*v))
    y += 0.086*np.sin(5*v - 1.2*u)*np.sin(5*layer)
    tip = bell((u - 1.14)/0.22) * bell((v - 1.06)/0.34)
    y -= 3.45*tip*bell(layer/0.18)
    y += 0.24*np.sin(8*v + 0.7)*bell((u-1)/0.09)*bell(layer/0.18)

    # Broad drape, then tapered ridges pulled in from specific corners.
    relief = 0.6*u*u + 0.62*v*v + 0.3*u*v
    relief += 0.42*np.sin(4.5*u - 2*v + 0.6) + 0.32*np.sin(5*v + 2.3*u)
    relief += 0.18*np.sin(8*u + 4*v)*np.sin(4*v-0.8*u)
    relief += 0.09*np.sin(14*u + 7*v)*np.sin(9*v+2*u)

    def crease(line, width, fade):
        t = line / width
        return (bell(t) - 0.44*bell((t-1.6)/1.3))*bell(fade)

    relief += 0.86*crease(u - 0.55 + 0.28*v + 0.11*v*v, 0.11, (v+0.81)/0.7)
    relief += 0.57*crease(u - 0.45 + 0.17*v, 0.065, (v+0.92)/0.5)
    relief += 1.12*crease(v - 0.67 - 0.42*u + 0.18*u*u, 0.115, (u+0.89)/0.56)
    relief += 0.29*crease(v - 0.84 - 0.22*u + 0.28*u*u, 0.073, (u+0.76)/0.44)
    relief += 0.84*crease(u + 0.4 - 0.42*v, 0.098, (v-0.96)/0.64)
    relief += 0.76*crease(u + 0.82 + 0.39*v, 0.12, (v+0.94)/0.62)
    relief -= 0.57*crease(v - 0.05 - 0.66*u + 0.3*u*u, 0.09, (u-0.98)/0.53)
    relief += 0.62*crease(v + 0.12 + 0.58*u - 0.15*u*u, 0.076, (u+0.12)/0.84)
    relief += 0.48*crease(u - 0.74 - 0.27*v, 0.066, (v-0.82)/0.39)
    relief -= 0.42*crease(v + 0.72 - 0.38*u, 0.055, (u+0.42)/0.46)
    relief += 0.15*crease(u + 0.91 - 0.05*v, 0.045, v/0.64)
    relief += 0.12*crease(v - 0.93 + 0.03*np.sin(9*u), 0.04, (u-0.5)/0.7)
    relief += 0.033*np.sin(22*u - 9*v + 1.4*np.sin(7*v))*np.sin(15*v + 5*u)
    relief += 0.022*np.sin(31*v + 16*u + np.cos(14*u))*np.sin(14*u - 5*v)
    relief += 0.25*crease(v + 0.44 - 0.33*u - 0.06*np.sin(4*u), 0.045, (u+0.64)/0.37)
    relief += 0.22*crease(u - 0.55 + 0.1*v - 0.13*v*v, 0.059, (v-0.86)/0.5)

    # The unpressed working face just touches the y=0 plane at its centre.
    r2 = (x + 0.29*z)**2 + (0.78*z)**2
    y += 0.012*r2*bell(r2/24) + (1 - bell(r2/20)) * (0.92 + relief)
    a = ROLL
    return np.stack((x*cos(a) - z*sin(a), y, z*cos(a) + x*sin(a)), axis=-1)


def shell(points):
    """Offset along local normals. Round only the cut rim, not the folded spines."""
    rows, cols = points.shape[:2]
    dz, ds = np.gradient(points, axis=(0, 1))
    normal = np.cross(dz, ds)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    normal = normal.reshape(-1, 3)
    front = points.reshape(-1, 3) + 0.5 * THICKNESS * normal
    grid = np.arange(len(front)).reshape(rows, cols)
    front -= front[grid[rows//2, ACROSS//2]].copy()
    back = front - THICKNESS * normal
    i = grid[:-1, :-1].ravel()
    faces = np.stack((i, i+cols, i+cols+1, i+1), axis=1)
    quads = [faces, faces[:, ::-1] + len(front)]
    vertices = [front, back]

    rim = np.concatenate((grid[:-1, 0], grid[-1, :-1], grid[:0:-1, -1], grid[0, :0:-1]))
    edge = front[rim]
    tangent = np.roll(edge, -1, axis=0) - np.roll(edge, 1, axis=0)
    out = np.cross(tangent, normal[rim])
    out /= np.linalg.norm(out, axis=1, keepdims=True)
    rings = [rim]
    for angle in (45, 90, 135):
        a = radians(angle)
        offset = (sin(a)*out + (cos(a)-1)*normal[rim]) * THICKNESS/2
        rings.append(np.arange(len(rim)) + sum(map(len, vertices)))
        vertices.append(edge + offset)
    rings.append(rim + len(front))
    for p, q in zip(rings, rings[1:]):
        quads.append(np.stack((p, q, np.roll(q, -1), np.roll(p, -1)), axis=1))
    return np.concatenate(vertices), np.concatenate(quads), grid, sheet_uv(points, rim, faces)


def sheet_uv(points, rim, faces):
    """Unroll by mean edge lengths. Carry the visible edge around to the reverse."""
    def distance(axis):
        steps = np.linalg.norm(np.diff(points, axis=axis), axis=-1)
        return np.r_[0., steps.mean(axis=1-axis).cumsum()]

    s, t = distance(1), distance(0)
    coords = np.stack(np.meshgrid(-s, t), axis=-1)
    # Follow the stagger of the layers so the texture stays square on the folds.
    height = -points[:, :, 0]*sin(ROLL) + points[:, :, 2]*cos(ROLL)
    coords[:, :, 1] += 0.68 * (height - height.mean(axis=1, keepdims=True))
    front = coords.reshape(-1, 2)
    lip = np.pi * THICKNESS / 2
    back = front.copy()
    back[:, 0] = lip - front[:, 0]
    uv = [front[faces], back[faces[:, ::-1]]]
    a = front[rim]
    b = np.roll(a, -1, axis=0)
    outward = np.repeat([(1, 0), (0, 1), (-1, 0), (0, -1)], [len(t)-1, len(s)-1]*2, axis=0)
    cuts = np.linspace(0, lip, 5)
    for start, end in zip(cuts, cuts[1:]):
        uv.append(np.stack((a + start*outward, a + end*outward,
                            b + end*outward, b + start*outward), axis=1))
    # Cut both sides inside the second panel. The third seam is on the far cut edge.
    corners = np.concatenate(uv)
    split = s[np.argmin(abs(s - s[-1]/3))]
    strip = np.searchsorted([-split, split + lip], corners[:, :, 0].mean(axis=1))
    bottom = 0.
    for i in range(3):
        part = corners[strip == i]
        part -= part.min(axis=(0, 1))
        part[:, :, 1] += bottom
        bottom = part[:, :, 1].max() + 0.85
        corners[strip == i] = part
    return 0.01 + 0.98 * corners / corners.max()


def make_tissue(scene):
    vertices, faces, grid, uv = shell(sheet())
    if not np.isfinite(vertices).all():
        raise ValueError("Invalid tissue positions")
    mesh = bpy.data.meshes.new("Tissue")
    mesh.from_pydata(vertices.tolist(), [], faces.tolist())
    if mesh.validate(verbose=True):
        raise ValueError("Blender had to repair the tissue mesh")
    mesh.uv_layers.new(name="Sheet").uv.foreach_set("vector", uv.astype(np.float32).ravel())
    mesh.shade_smooth()
    mesh.update()
    obj = bpy.data.objects.new(mesh.name, mesh)
    scene.collection.objects.link(obj)
    obj["sheet_thickness_mm"] = THICKNESS
    centre = int(grid[HEIGHT//2, ACROSS//2])
    obj.vertex_groups.new(name="WorkingFace").add(grid[:, :ACROSS+1].ravel().tolist(), 1, "REPLACE")
    obj.vertex_groups.new(name="Contact").add([centre], 1, "REPLACE")
    marker = bpy.data.objects.new("Contact", None)
    scene.collection.objects.link(marker)
    marker.parent = obj
    marker.location = mesh.vertices[centre].co
    marker.empty_display_type = "SINGLE_ARROW"
    marker.empty_display_size = 3
    marker.rotation_euler.x = radians(90)  # local +Z points out of the working side, towards -Y
    marker.show_name = True
    marker.show_in_front = True
    material = bpy.data.materials.new("Neutral")
    shader = material.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (0.73, 0.72, 0.69, 1)
    shader.inputs["Roughness"].default_value = 0.86
    mesh.materials.append(material)
    bpy.context.view_layer.objects.active = obj
    return obj


def studio(scene, size, samples):
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 0.001
    scene.unit_settings.length_unit = "MILLIMETERS"
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.seed = 0
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 4
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.view_settings.view_transform = "AgX"
    scene.world = bpy.data.worlds.new("Studio")
    scene.world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.05, 0.07, 0.10, 1)
    target = Vector((0.2, 4.1, 0.15))
    rig = bpy.data.collections.new("Studio")
    scene.collection.children.link(rig)

    def place(data, location):
        obj = bpy.data.objects.new(data.name, data)
        rig.objects.link(obj)
        obj.location = location
        obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()
        obj.hide_set(True)
        return obj

    for name, pos, power, size_mm in (
        ("Key", (-45, -21, 12), 62500, 27),
        ("Fill", (30, -30, -12), 5200, 39),
        ("Rim", (24, 8, 24), 10500, 12),
    ):
        light = bpy.data.lights.new(name, "AREA")
        light.shape = "DISK"
        light.size = size_mm
        light.energy = power
        place(light, pos)

    backdrop = bpy.data.meshes.new("Backdrop")
    backdrop.from_pydata([(-160, 16, -160), (160, 16, -160),
                          (160, 16, 160), (-160, 16, 160)], [], [(0, 1, 2, 3)])
    base = bpy.data.objects.new("Backdrop", backdrop)
    rig.objects.link(base)
    base.hide_set(True)
    slate = bpy.data.materials.new("Slate")
    mat = slate.node_tree.nodes["Principled BSDF"]
    mat.inputs["Base Color"].default_value = (0.034, 0.055, 0.088, 1)
    mat.inputs["Roughness"].default_value = 1
    backdrop.materials.append(slate)
    # Measure polar angles from -Y. Orbit towards the open edge to expose the layers.
    scene.frame_start, scene.frame_end = 1, len(ANGLES) + 1
    for frame, angle in enumerate(ANGLES, 1):
        camera = bpy.data.cameras.new(f"View {angle:02d}")
        camera.lens = 90
        camera.clip_start, camera.clip_end = 0.5, 1000
        polar = radians(angle)
        tilt = radians(64)
        direction = Vector((sin(polar)*cos(tilt), -cos(polar), sin(polar)*sin(tilt)))
        camera.shift_x = 0.085 * sin(polar)
        camera.shift_y = 0.025 * sin(polar)
        obj = place(camera, target + direction * 98)
        scene.timeline_markers.new(obj.name, frame=frame).camera = obj
    # Same perspective as 60 degrees, with a tighter crop for the material study.
    detail = camera.copy()
    detail.name = "Edge"
    detail.lens = 216
    detail.shift_x, detail.shift_y = -0.18, 0.46
    edge = place(detail, obj.location)
    scene.timeline_markers.new(edge.name, frame=scene.frame_end).camera = edge
    scene.frame_set(2)
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            view = area.spaces.active
            view.region_3d.view_location = target
            view.region_3d.view_distance = 55
            view.region_3d.view_perspective = "CAMERA"
            view.overlay.show_cursor = False
            view.overlay.show_floor = False
            view.overlay.show_axis_x = view.overlay.show_axis_y = False
            view.overlay.show_relationship_lines = False
            view.shading.show_cavity = True


def comparison(scene, folder, size):
    """Make a compact strip from the rendered PNGs after saving the clean scene."""
    side = min(size, 560)
    scene.render.resolution_x = 3*side
    scene.render.resolution_y = side
    scene.view_settings.view_transform = "Standard"  # PNGs have already passed through AgX.
    scene.render.use_sequencer = True
    strips = scene.sequence_editor_create().strips
    for i, angle in enumerate(ANGLES):
        source = folder / f"tissue-{angle:02d}.png"
        image = strips.new_image(source.name, str(source), i+1, 1)
        image.transform.scale_x = image.transform.scale_y = side / size
        image.transform.offset_x = (i-1)*side
        image.blend_type = "ALPHA_OVER"
        label = strips.new_effect(f"{angle}°", "TEXT", i+4, 1, length=1)
        label.text = label.name
        label.font_size = max(8, side//17)
        label.location = (i+0.07)/3, 0.07
        label.anchor_x = "LEFT"
        label.anchor_y = "CENTER"
        label.blend_type = "ALPHA_OVER"
    scene.frame_set(1)
    scene.render.filepath = str(folder / "comparison.png")
    if "FINISHED" not in bpy.ops.render.render(write_still=True):
        raise RuntimeError("Failed to render comparison")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE)
    parser.add_argument("--size", type=int, default=1200)
    parser.add_argument("--samples", type=int, default=96)
    parser.add_argument("--optix", action="store_true")
    parser.add_argument("--no-render", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background or args.size < 64 or args.samples < 1:
        parser.error("Use Blender -b, size >= 64 and samples >= 1")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    tissue = make_tissue(scene)
    studio(scene, args.size, args.samples)
    bpy.context.view_layer.update()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = "//views/"
    result = bpy.ops.wm.save_as_mainfile(filepath=str(output / "tissue.blend"),
                                         compress=True, relative_remap=False)
    if "FINISHED" not in result:
        raise RuntimeError("Could not save tissue.blend")
    if not args.no_render:
        if args.optix:
            prefs = bpy.context.preferences.addons["cycles"].preferences
            prefs.compute_device_type = "OPTIX"
            devices = prefs.get_devices_for_type("OPTIX")
            if not any(d.type == "OPTIX" for d in devices):
                raise RuntimeError("No OptiX GPU available. Run without --optix for CPU.")
            for device in devices:
                device.use = device.type == "OPTIX"
            scene.cycles.device = "GPU"
        shots = [(f"View {angle:02d}", f"{angle:02d}") for angle in ANGLES]
        for frame, (camera, suffix) in enumerate([*shots, ("Edge", "edge")], 1):
            scene.frame_set(frame)
            if scene.camera.name != camera:
                raise RuntimeError("Unexpected camera")
            scene.render.filepath = str(output / "views" / f"tissue-{suffix}.png")
            if "FINISHED" not in bpy.ops.render.render(write_still=True):
                raise RuntimeError(f"Failed to render {camera}")
        comparison(scene, output / "views", args.size)
    print("RESULT", len(tissue.data.vertices), "vertices, mm", tuple(tissue.dimensions))


if __name__ == "__main__":
    main()
