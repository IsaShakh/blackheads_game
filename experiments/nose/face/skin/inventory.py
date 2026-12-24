"""Check the tracked deliverables independently of intermediate frames."""
import json
from pathlib import Path
import re
from PIL import Image

ROOT = Path(__file__).resolve().parent
MACRO = ['tip', 'bridge']+[k+s for k in ('wing', 'fold', 'join', 'cheek', 'side') for s in 'LR']
CLOSE = ['forehead', 'chin', 'lips', 'lining']+[k+s for k in ('path', 'malar', 'under') for s in 'LR']
RAKE = ['rake'+side+'-path'+view for side in 'LR' for view in 'LR']
LAYERS = [k+a for k in ['Region', 'Lower', 'Margin', 'Follicle', 'Film', 'Relief', 'Zones'] for a in ['', 'A']]


def check():
    images = {}

    def add(folder, names, size):
        for name in names:
            images[ROOT/folder/(name+'.png')] = size

    for folder in ['before', 'views']:
        add(folder, MACRO+CLOSE+RAKE, (900, 900))
        add(folder, ['aligned', 'right45', 'left45', 'right90'], (2160, 2700))
    add('views', ['front', 'left90'], (2160, 2700))
    add('../head/views/portrait/large', ['front', 'left90'], (2160, 2700))
    add('a23', ['tip', 'bridge', 'wingL', 'wingR'], (900, 900))
    add('layers', ['height', 'roughness', 'influence', 'base', 'broad', 'narrow', 'final'], (1100, 1100))
    add('layers', ['face'], (1500, 1500))
    add('layers', LAYERS+['neck', 'scatter', 'protected', 'detail', 'repeat', 'tiltR', 'tiltL'], (900, 900))
    add('layers/pits', MACRO, (900, 900))
    add('', ['identity', 'studio', 'nose', 'cheeks', 'close', 'light', 'components', 'zones', 'movement', 'profiles', 'glint', 'revision'], None)
    add('', ['probe'], (1780, 364))
    for path, size in images.items():
        with Image.open(path) as im:
            assert im.format == 'PNG' and (not size or im.size == size), path
            im.load()
            assert any(a < b for a, b in im.convert('RGB').getextrema()), path
    for name in ['audit', 'measurements', 'motion']:
        json.loads((ROOT/(name+'.json')).read_text(encoding='utf8'))
    assert (ROOT/'skin.blend').stat().st_size > 100_000_000, 'Fetch the LFS object'
    links = 0
    for doc in ['README.md', 'HANDOFF.md']:
        for link in re.findall(r'\]\(([^)]+)\)', (ROOT/doc).read_text(encoding='utf8')):
            if not link.startswith('https://'):
                assert (ROOT/link.split('#')[0]).exists(), (doc, link)
                links += 1
    print('RESULT PASS', len(images), 'PNG,', links, 'local links')


if __name__ == '__main__':
    check()
