"""Portrait and diagnostic cameras. Positive yaw shows the +X cheek."""
from math import sin, cos, radians
from mathutils import Vector
import bpy

PORTRAIT = (0, 62, 10)
VIEWS = {
    'front': (0, 0, PORTRAIT, 728),
    'match': (32, 0, PORTRAIT, 728),
    'left45': (45, 0, PORTRAIT, 728),
    'right45': (-45, 0, PORTRAIT, 728),
    'left60': (60, 0, PORTRAIT, 728),
    'right60': (-60, 0, PORTRAIT, 728),
    'left90': (90, 0, PORTRAIT, 728),
    'right90': (-90, 0, PORTRAIT, 728),
    'below': (6, -.95, (0, 0, 3), 280),
    'eyes': (9, .02, (0, 2, 34), 276),
    'lips': (24, -.03, (0, 0, -40), 219),
    'cheeks': (16, 0, (0, -7, 5), 255),
    'back': (158, .08, PORTRAIT, 728),
    'ear': (108, .08, (65, 92, 16), 213),
    'clay': (24, .05, PORTRAIT, 728),
    **{f'nose{a:02d}': (a, -.11, (0, -11, 7), 146) for a in (0, 45, 60)},
    'near_profile': (81, 0, PORTRAIT, 728),
    'aligned': (28.7, 0, PORTRAIT, 728),
    'rear': (180, 0, (0, 87, -7), 974),
    'rear_left': (137, .09, (0, 87, -7), 974),
    'rear_right': (-137, .09, (0, 87, -7), 974),
    'overhead': (0, 10000, (0, 94, 0), 910),
    'full_profile': (90, 0, (0, 93, -7), 974),
    'tie': (146, -.075, (0, 158, -20), 324),
    'behind_left': (124, .085, (55, 107, 9), 302),
    'behind_right': (-124, .085, (-55, 107, 9), 302),
    'crown': (36, 1.14, (0, 65, 16), 765),
    'portrait31': (31, 0, PORTRAIT, 936),
    'side85': (85, 0, PORTRAIT, 936)
}


def place(scene, data, target, location):
    obj = bpy.data.objects.new(data.name, data)
    scene.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = (Vector(target)-obj.location).to_track_quat('-Z', 'Y').to_euler()
    return obj


def studio(scene):
    scene.unit_settings.system = 'METRIC'
    scene.unit_settings.scale_length = .001
    scene.unit_settings.length_unit = 'MILLIMETERS'
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 32
    scene.cycles.seed = 0
    scene.cycles.max_bounces = 3
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = 1200, 1500
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.filepath = '//views/'
    scene.view_settings.view_transform = 'AgX'
    scene.view_settings.exposure = -1.08
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.world = bpy.data.worlds.new('Studio grey')
    scene.world.color = (.19, .195, .21)
    for name, pos, power, size in [
        ('Softbox', (-264, -231, 294), 4850000, 237),
        ('Fill', (233, -246, 147), 1270000, 309),
        ('Bounce', (-25, -220, -146), 524000, 275),
        ('Rim', (189, 255, 210), 4800000, 205),
        ('Strip', (-256, 150, 89), 1300000, 180),
    ]:
        light = bpy.data.lights.new(name, 'AREA')
        light.energy, light.shape, light.size = power, 'DISK', size
        place(scene, light, PORTRAIT, pos)
    for frame, (name, (yaw, slope, target, distance)) in enumerate(VIEWS.items(), 1):
        cam = bpy.data.cameras.new(name)
        cam.lens, cam.clip_start, cam.clip_end, cam.display_size = 90, 1, 2000, 12
        a = radians(yaw)
        offset = Vector((sin(a), -cos(a), slope)).normalized()*distance
        obj = place(scene, cam, target, Vector(target)+offset)
        scene.timeline_markers.new(name, frame=frame).camera = obj
    scene.frame_start, scene.frame_end = 1, len(VIEWS)
    scene.frame_set(1)
