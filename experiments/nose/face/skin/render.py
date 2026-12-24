"""Cycles evidence for A4.1.4. No changes saved to the loaded file."""
from math import cos, radians, sin
from pathlib import Path
import sys
import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
HEAD = HERE.parent/'head'
NOSE = HERE.parents[1]
sys.path[:0] = [str(HERE), str(HEAD), str(NOSE)]
sys.dont_write_bytecode = True

# x, z of the first front hit (mm), yaw, horizontal field in mm
MACRO = {'tip': (0, 1, 0, 7.6), 'bridge': (0, 17, 0, 7.6)}
CLOSE = {'forehead': (0, 71, 0, 34), 'chin': (0, -53, 0, 36),
         'lips': (0, -29, 0, 52), 'lining': (0, -6, 0, 38)}
for side, sign in [('L', 1), ('R', -1)]:
    for label, x, z, angle in [('wing', 13, 0, 35), ('fold', 17, -2, 43),
                               ('join', 22, 3, 32), ('cheek', 34, 6, 22), ('side', 54, 6, 53)]:
        MACRO[label+side] = (x*sign, z, angle*sign, 7.6)
    CLOSE['under'+side] = (30*sign, 25, 16*sign, 34)
    CLOSE['path'+side] = (25*sign, 3, 32*sign, 50)
    CLOSE['malar'+side] = (43*sign, 11, 48*sign, 38)

GAME = ['tip', 'bridge', 'wingL', 'wingR']
PORTRAITS = ['front', 'left45', 'right45', 'left90', 'right90', 'aligned']


def setup(scene):
    assert bpy.app.background and bpy.app.version == (5, 2, 6)
    assert scene.render.engine == 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    prefs.compute_device_type = 'OPTIX'
    devices = prefs.get_devices_for_type('OPTIX')
    for device in devices:
        device.use = device.type == 'OPTIX'
    gpu = [d.name for d in devices if d.use]
    assert gpu
    print('OPTIX', gpu, flush=True)
    c = scene.cycles
    c.device = 'GPU'
    c.seed, c.use_animated_seed = 0, False
    c.use_adaptive_sampling, c.use_denoising = False, True
    c.denoising_input_passes = 'RGB_ALBEDO_NORMAL'
    r = scene.render
    r.use_persistent_data = True
    r.resolution_percentage = 100
    r.image_settings.file_format = 'PNG'
    r.image_settings.color_mode = 'RGB'
    r.image_settings.compression = 35


def still(scene, dest, w, h, samples):
    dest.parent.mkdir(parents=True, exist_ok=True)
    scene.cycles.samples = samples
    scene.render.resolution_x, scene.render.resolution_y = w, h
    scene.render.filepath = str(dest.with_suffix('.png'))
    assert 'FINISHED' in bpy.ops.render.render(write_still=True)
    assert Path(scene.render.filepath).is_file()
    print('FRAME', dest.name, flush=True)


def portrait(scene, name):
    marker = scene.timeline_markers[name]
    scene.frame_set(marker.frame)
    assert scene.camera.name == name


def fixed(scene):
    portrait(scene, 'front')
    scene.timeline_markers.clear()
    scene.objects['Portrait lights'].animation_data_clear()
    cam = scene.camera.data
    cam.shift_x = cam.shift_y = 0
    cam.type, cam.sensor_fit = 'ORTHO', 'HORIZONTAL'


def aim(cam, center, yaw, width, slope=0):
    a = radians(yaw)
    axis = Vector((sin(a), -cos(a), slope)).normalized()
    cam.location = Vector(center) + 360*axis
    cam.rotation_euler = (-axis).to_track_quat('-Z', 'Y').to_euler()
    cam.data.ortho_scale = width


def shot(scene, name):
    x, z, yaw, width = (MACRO | CLOSE)[name]
    hit, p, normal, _ = scene.objects['Head'].ray_cast((x, -65, z), (0, 1, 0))
    assert hit
    aim(scene.camera, p, yaw, width, -.55 if name == 'lining' else 0)


def lighting(scene, mode):
    for obj in scene.objects:
        if obj.type == 'LIGHT':
            obj.hide_render = True
    scene.world = bpy.data.worlds.new('Test')
    scene.world.color = (.09, .105, .13) if mode == 'game' else (.27,)*3
    scene.view_settings.exposure = 0 if mode == 'game' else -1.08
    scene.view_settings.look = 'None' if mode == 'game' else 'AgX - Medium High Contrast'
    # Four visibility disks in NoseSceneBuilder.cs. Radiometry from nose/build.py.
    lamps = [((-82, -70, 105), 570000, 84), ((102, -70, 50), 145000, 88),
             ((0, -66, -65), 12500, 115), ((70, 32, 80), 380000, 70)]
    if mode == 'neutral':
        lamps = [((-178, -282, 180), 3750000, 265), ((214, -222, 90), 1610000, 290),
                 ((0, -235, -131), 412000, 170)]
    elif mode.startswith('rake'):
        sign = 1 if mode == 'rakeL' else -1
        lamps = [((sign*339, -70, 95), 3980000, 110), ((-sign*240, -265, 100), 1220000, 355)]
    for name, (pos, power, size) in zip(['Softbox', 'Fill', 'Bounce', 'Rim'], lamps):
        obj = scene.objects[name]
        obj.parent = None
        obj.hide_render, obj.visible_glossy = False, True
        obj.location = pos
        obj.rotation_euler = (Vector((0, -11, 7))-obj.location).to_track_quat('-Z', 'Y').to_euler()
        obj.data.energy, obj.data.size, obj.data.shape = power, size, 'DISK'
        obj.data.color = (1, 1, 1)


def reference(scene):
    from skin import skin_material
    for obj in scene.objects:
        if obj.type in {'MESH', 'CURVES'}:
            obj.hide_render = True
    with bpy.data.libraries.load(str(NOSE/'nose.blend')) as (_, data):
        data.objects = ['Nose_Game']
    obj = data.objects[0]
    scene.collection.objects.link(obj)
    obj.modifiers.clear()
    obj.hide_render = False
    mat = bpy.data.materials.new('A2.3 clean')
    skin_material(mat, NOSE/'Maps')
    obj.data.materials.clear()
    obj.data.materials.append(mat)
    assert len(obj.data.polygons) == 48638


def main():
    series, *subset = sys.argv[sys.argv.index('--')+1:]
    scene = bpy.context.scene
    setup(scene)
    original = Path(bpy.data.filepath).resolve() == HEAD/'portrait.blend'
    root = HERE/('before' if original else 'views')
    if series == 'portraits':
        for name in subset or PORTRAITS:
            portrait(scene, name)
            still(scene, root/name, 2160, 2700, 96)
    else:
        fixed(scene)
        if series == 'a23':
            reference(scene)
            root = HERE/'a23'
        lighting(scene, 'game' if series in ('a23', 'macro') else series)
        names = GAME if series == 'a23' else MACRO if series == 'macro' else CLOSE
        for name in subset or names:
            shot(scene, name)
            still(scene, root/(name if series in ('a23', 'macro', 'neutral') else series+'-'+name),
                  900, 900, 48)
    print('RESULT PASS', series)


if __name__ == '__main__':
    main()
