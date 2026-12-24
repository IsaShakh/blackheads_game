"""Cross-check scale on raw field projections and cheek brightness on matched views."""
from pathlib import Path
import json
import cv2
import numpy as np

HERE = Path(__file__).resolve().parent


def pits(path):
    frame = cv2.imread(str(path), cv2.IMREAD_UNCHANGED)
    assert frame.dtype == np.uint16 and frame.shape[:2] == (900, 900)
    # Pits mm -> Raw 16-bit. Positive values below are depressions.
    return (frame[:, :, 0].astype('f')/65535-.2)/7.5


def measure(h):
    spacing = 7.6/h.shape[1]
    mask = (h > .006).astype('uint8')
    _, labels, stats, _ = cv2.connectedComponentsWithStats(mask, 8)
    x, y, w, height, area = stats[1:].T
    valid = (x > 0) & (y > 0) & (x+w < mask.shape[1]) & (y+height < mask.shape[0]) & (area >= 12)
    diameter = 2*np.sqrt(area[valid]/np.pi)*spacing
    assert len(diameter)
    return dict(count=len(diameter), area_percent=round(float(mask.mean()*100), 3),
                diameter_mm=np.percentile(diameter, [25, 50, 75]).round(4).tolist(),
                depth_p99_mm=round(float(np.percentile(h, 99)), 5))


def register(tip):
    # All three cameras look at (0, y0, 1). The camera right vector is
    # (cos(yaw), sin(yaw), 0). Recover the same surface points in each image.
    with np.load(HERE/'tracking.npz') as data:
        depth = data['tip_y']
    assert depth.shape == (153, 153)
    axis = np.arange(-380, 381, 5, dtype='f')
    u, v = np.meshgrid(axis, axis)
    y = (depth-depth[76, 76])*900/7.6
    def read(image, x):
        assert np.abs(x).max() < 448
        return cv2.remap(image, (449.5+x).astype('f'), 449.5+v, cv2.INTER_LINEAR)
    front = read(tip, u)
    result = {}
    for angle, name in [(-32, 'tiltR'), (32, 'tiltL')]:
        theta = np.radians(angle)
        other = read(pits(HERE/'layers'/(name+'.png')), u*np.cos(theta)+y*np.sin(theta))
        diff = np.abs(other-front)
        r = float(np.corrcoef(front.ravel(), other.ravel())[0, 1])
        result[name] = dict(samples=front.size, correlation=r, mean_mm=float(diff.mean()),
                            p95_mm=float(np.percentile(diff, 95)), max_mm=float(diff.max()))
        assert r > .99, result
    return result


def alignment(key, height):
    if key.startswith('..'):
        return 585., 590., 575.
    c = height/940
    return 378.3*c, 410.8*c, (818.7-410.8)*c


def cheek():
    # Landmarks used in head/sheets.ps1. Work in the concept's pixel frame.
    result = {}
    for key in ['../concept/three-quarter', 'before/aligned', 'views/aligned']:
        im = cv2.imread(str(HERE/(key+'.png')), cv2.IMREAD_GRAYSCALE)
        ax, ay, span = alignment(key, im.shape[0])
        x, y = np.meshgrid(np.arange(493, 724), np.arange(653, 783))
        u = (ax+(x-585)*span/575).astype('f')
        v = (ay+(y-590)*span/575).astype('f')
        level = cv2.remap(im.astype('f'), u, v, cv2.INTER_LINEAR)
        bright = cv2.GaussianBlur(level, (0, 0), 5)
        ids = bright >= np.percentile(bright, 90)
        result[key] = [round(float(a[ids].mean()), 1) for a in [x, y]]
    return result


def main():
    report = {}
    for path in sorted((HERE/'layers/pits').glob('*.png')):
        report[path.stem] = measure(pits(path))
    assert len(report) == 12
    tip = pits(HERE/'layers/pits/tip.png')
    other = pits(HERE/'layers/repeat.png')
    delta = np.abs(other-tip)
    assert delta.mean() < .0001
    report['orthographic_repeat_mm'] = [float(delta.mean()), float(delta.max())]
    report['tilted_tip'] = register(tip)
    report['bright_centroid_px'] = cheek()
    print(json.dumps(report, indent=2))
    (HERE/'measurements.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf8')
    print('RESULT PASS macro')


if __name__ == '__main__':
    main()
