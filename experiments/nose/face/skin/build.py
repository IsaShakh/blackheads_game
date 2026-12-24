"""Build the separate material scene from the accepted portrait, never from a preview."""
from hashlib import sha256
from pathlib import Path
import sys
import bpy

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from render import HEAD, setup, portrait, fixed, shot, still, lighting
from fields import build
from material import create

SOURCE = '1f2c1be2deabaf3d54c60ea7699365b6ae4a1cad8c231edf3c79b89d4ef21d98'


def main():
    source = Path(bpy.data.filepath).resolve()
    assert source == HEAD/'portrait.blend' and sha256(source.read_bytes()).hexdigest() == SOURCE
    mode, = sys.argv[sys.argv.index('--')+1:]
    assert mode in ('save', 'repeat') or mode.isalnum()
    scene = bpy.context.scene
    setup(scene)
    obj = scene.objects['Head']
    assert obj.active_material.name == 'Portrait • complexion'
    build(obj.data)
    obj.active_material = create()
    if mode in ('save', 'repeat'):
        dest = HERE/'skin.blend' if mode == 'save' else HERE/'cache'/'repeat.blend'
        dest.parent.mkdir(parents=True, exist_ok=True)
        assert dest.resolve().is_relative_to(HERE)
        bpy.context.preferences.filepaths.save_version = 0
        scene.render.filepath = '//cache/preview/'
        assert 'FINISHED' in bpy.ops.wm.save_as_mainfile(filepath=str(dest), copy=True, compress=True)
    else:
        folder = HERE/'cache'/mode
        for name in ['front', 'aligned']:
            portrait(scene, name)
            still(scene, folder/name, 768, 960, 12)
        fixed(scene)
        for light, names in [('game', ['tip', 'wingL', 'cheekL', 'sideL']),
                             ('neutral', ['pathL', 'underL']), ('rakeR', ['pathR'])]:
            lighting(scene, light)
            for name in names:
                shot(scene, name)
                still(scene, folder/name, 680, 680, 24)
    print('RESULT PASS', mode)


if __name__ == '__main__':
    main()
