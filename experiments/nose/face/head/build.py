"""Build the neutral sculpt in a fresh background session."""
import sys
import argparse
from pathlib import Path
from math import cos, sin, pi, sqrt

import bpy
import numpy as np

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HERE.parents[1])]
from forms import EYE_X, EYE_D, EYE_Z, RX, RD, RZ, SLOPE, cornea, orbital_shift
from surface import skin
from studio import studio


def material(name, value):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (value, value, value, 1)
    bsdf = mat.node_tree.nodes['Principled BSDF']
    bsdf.inputs['Base Color'].default_value = mat.diffuse_color
    bsdf.inputs['Roughness'].default_value = .67
    return mat


def mesh_object(name, vertices, faces, mat):
    mesh = bpy.data.meshes.new(name)
    mesh.vertices.add(len(vertices))
    mesh.vertices.foreach_set('co', np.asarray(vertices, 'f').ravel())
    mesh.loops.add(faces.size)
    mesh.loops.foreach_set('vertex_index', faces.ravel())
    mesh.polygons.add(len(faces))
    mesh.polygons.foreach_set('loop_start', np.arange(len(faces), dtype='i')*4)
    mesh.update(calc_edges=True)
    if mesh.validate(verbose=True):
        raise RuntimeError('Invalid geometry: '+name)
    mesh.shade_smooth()
    mesh.materials.append(mat)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    print(name, len(vertices), len(faces), flush=True)
    return obj


def eyes(mat):
    iris, pupil = material('Iris • value study', .073), material('Pupil • value study', .017)
    for side in (-1, 1):
        # Fixed ring order keeps Blender's internal edit-mesh ordering out
        # of the comparison between independently built files.
        n, rings = 160, 112
        vertices = [(side*EYE_X, -EYE_D-RD-cornea(0, 0), EYE_Z)]
        faces = []
        for i in range(1, rings):
            r, z = sin(pi*i/rings), cos(pi*i/rings)
            radial = min(1., max(0., (z-.77)/.11))
            start = len(vertices)
            for j in range(n):
                phi = 2*pi*j/n
                dx = r*cos(phi)*(RX+(13.5-RX)*radial)
                dz = r*sin(phi)*(RZ+(13.5-RZ)*radial)
                depth = sqrt(max(0., 1-(dx/RX)**2-(dz/RZ)**2)) if z > .77 else z
                bump = cornea(side*dx, dz) if depth > 0 else 0
                vertices.append((side*EYE_X+dx, -EYE_D-depth*RD+SLOPE*side*dx-bump, EYE_Z+dz))
                a, b = start+j, start+(j+1)%n
                faces.append((0, a, b) if i == 1 else (a-n, a, b, b-n))
        pole = len(vertices)
        vertices.append((side*EYE_X, -EYE_D+RD, EYE_Z))
        for j in range(n):
            faces.append((start+j, pole, start+(j+1)%n))
        name = 'Globe.' + ('L' if side > 0 else 'R')
        data = bpy.data.meshes.new(name)
        coords = np.array(vertices)
        coords[:, 1] -= orbital_shift(*coords.T)
        data.from_pydata(coords.tolist(), [], faces)
        data.update()
        assert not data.validate()
        obj = bpy.data.objects.new(name, data)
        bpy.context.scene.collection.objects.link(obj)
        for material_slot in (mat, iris, pupil):
            data.materials.append(material_slot)
        for p in data.polygons:
            x, y, z = p.center
            r = ((x-side*EYE_X)**2 + (z-EYE_Z)**2)**.5
            if y < -EYE_D-5:
                p.material_index = 2 if r < 2.45 else int(r < 5.4)
        data.shade_smooth()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--output', type=Path, default=HERE/'head.blend')
    args = parser.parse_args(sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else [])
    if (not bpy.app.background or (args.output.resolve().parent != HERE and
            not args.output.resolve().is_relative_to((HERE/'preview').resolve())) or
            args.output.suffix != '.blend'):
        raise RuntimeError('Background build in the head directory only')
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    clay = material('Neutral clay', .36)
    face = mesh_object('Head', *skin(), clay)
    eyes(clay)
    studio(scene)
    bpy.context.view_layer.objects.active = face
    face.select_set(True)
    for area in bpy.context.screen.areas:
        if area.type == 'VIEW_3D':
            space = area.spaces.active
            space.region_3d.view_location = (0, 40, 10)
            space.region_3d.view_distance = 352
            space.region_3d.view_perspective = 'CAMERA'
            space.overlay.show_overlays = False
            space.shading.color_type = 'MATERIAL'
    result = bpy.ops.wm.save_as_mainfile(filepath=str(args.output.resolve()), compress=True)
    assert 'FINISHED' in result
    print('RESULT', args.output, flush=True)


if __name__ == '__main__':
    main()
