"""Assemble the original Cycles frames, then audit the decoded videos."""
import json
from pathlib import Path
import subprocess
import sys
import cv2
import imageio_ffmpeg
import numpy as np
from sequences import CLIPS, travel, zoom_camera

ROOT = Path(__file__).resolve().parent
# Leave the cut end of the neck below the frame. The top-left pixel stays
# fixed, so the turn tracking coordinates still refer to the source pixels.
CROP_HEIGHT = {'turn': 832, 'zoom': 832}


def encode(tag):
    n, w, h, _ = CLIPS[tag]
    folder = ROOT/'cache'/'frames'/tag
    assert all((folder/f'{i:03d}.png').is_file() for i in range(n))
    crop = ['-vf', f'crop={w}:{CROP_HEIGHT[tag]}:0:0'] if tag in CROP_HEIGHT else []
    subprocess.run([imageio_ffmpeg.get_ffmpeg_exe(), '-v', 'error', '-y', '-framerate', '24',
                    '-i', str(folder/'%03d.png'), '-frames:v', str(n), '-an', *crop, '-c:v', 'libx264',
                    '-preset', 'slow', '-crf', '12', '-pix_fmt', 'yuv420p', '-movflags', '+faststart',
                    str(ROOT/(tag+'.mp4'))], check=True)


def zoom_track(frames, width, height):
    with np.load(ROOT/'tracking.npz') as data:
        depths = data['tip_y']
    delta = depths-depths[76, 76]
    axis = np.arange(-380, 381, 5, dtype='f')*7.6/900
    x, down = np.meshgrid(axis, axis)
    grid = []
    for frame in range(frames):
        d, span, lift = zoom_camera(frame)
        scale = width*d/span/(d+delta)
        grid.append((width*.5-.5+x*scale, height*.5-.5+(down+lift)*scale))
    return grid


def audit(tag):
    n, w, h, _ = CLIPS[tag]
    sensor_height = h
    h = CROP_HEIGHT.get(tag, h)
    video = cv2.VideoCapture(str(ROOT/(tag+'.mp4')))
    assert video.isOpened() and abs(video.get(cv2.CAP_PROP_FPS)-24) < .001
    previous = None
    track = None
    if tag == 'turn':
        with np.load(ROOT/'tracking.npz') as data:
            track, points = data['pixels'], data['points']
        assert track.shape == (n, len(points), 2)
        brightness = np.full(track.shape[:2], np.nan)
    if tag == 'zoom':
        grid = zoom_track(n, w, sensor_height)
        assert all(0 <= x.min() and x.max() < w-1 and 0 <= y.min() and y.max() < h-1 for x, y in grid)
        tip = []
    diff, residuals, shifts = [], [], []
    for i in range(n):
        success, frame = video.read()
        assert success and frame.shape == (h, w, 3)
        gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
        if tag == 'zoom':
            tip.append(cv2.remap(gray.astype('f'), *grid[i], cv2.INTER_LINEAR))
        if track is not None:
            for j, (x, y) in enumerate(np.rint(track[i]).astype(int)):
                if 2 <= x < w-2 and 2 <= y < h-2:
                    brightness[i, j] = gray[y-2:y+3, x-2:x+3].mean()
        if previous is not None:
            delta = cv2.absdiff(gray, previous)
            assert delta.max() > 0, (tag, i)
            diff.append(delta.mean())
            if tag in ('left', 'right'):
                dx, dz = np.subtract(travel(tag, i), travel(tag, i-1))
                shifted = cv2.warpAffine(previous, np.float32([[1, 0, -dx], [0, 1, dz]]), (w, h))
                valid = np.s_[10:-10, 32:-32]
                residuals.append(cv2.absdiff(shifted, gray)[valid].mean())
                # Estimate the remaining displacement on high-pass luminance.
                def detail(im):
                    a = im[valid].astype('f')
                    return a-cv2.GaussianBlur(a, (0, 0), 3)
                a, b = detail(shifted), detail(gray)
                window = cv2.createHanningWindow(a.shape[::-1], cv2.CV_32F)
                offset, response = cv2.phaseCorrelate(a, b, window)
                shifts.append((np.linalg.norm(offset), response))
        previous = gray
    assert not video.read()[0]
    video.release()

    def stats(x):
        return np.percentile(x, [50, 95, 100]).round(4).tolist()

    report = dict(frames=n, size=[w, h], fps=24, mean_abs_delta=stats(diff),
                  peak_frame=int(np.argmax(diff)+1))
    if track is not None:
        for side, sign in [('left', 1), ('right', -1)]:
            # Near cheek only, from full face to 60 degrees.
            rows = np.arange(n//2, n//2+sign*65, sign)
            ids = points[:, 0]*sign > 0
            curve = brightness[rows][:, ids]
            changes = np.abs(np.diff(curve, axis=0))
            centres = []
            pos = points[ids]
            for sample in curve[::16]:
                area = np.isfinite(sample) & (np.abs(pos[:, 0]) >= 22)
                peak = area & (sample >= np.percentile(sample[area], 90))
                centres.append(pos[peak].mean(axis=0, dtype='float64').round(2).tolist())
            report[side] = dict(visible_pairs=int(np.isfinite(changes).sum()),
                                patch_delta=stats(changes[np.isfinite(changes)]),
                                peak_pair_end=int(rows[np.unravel_index(np.nanargmax(changes), changes.shape)[0]+1]),
                                bright_cheek_xyz_mm=centres)
    if tag == 'zoom':
        # The last third, when fine details are resolving on the tip.
        start = 2*n//3
        close = np.asarray(tip[start:])
        changes = np.abs(np.diff(close, axis=0)).mean(axis=(1, 2))
        # Deviation from the mean of the two neighboring observations.
        flicker = np.abs(close[1:-1]-.5*(close[:-2]+close[2:])).mean(axis=(1, 2))
        report['tip'] = dict(first_frame=start, count=close.shape[1]*close.shape[2],
                             tracked_delta=stats(changes), temporal_residual=stats(flicker),
                             worst_frame=int(start+1+np.argmax(flicker)))
    if shifts:
        error, confidence = np.array(shifts).T
        report.update(compensated=stats(residuals), residual_px=stats(error),
                      phase_response=stats(confidence), worst_frame=int(np.argmax(residuals)+1))
    return report


if __name__ == '__main__':
    tags = [t for t in sys.argv[1:] if t in CLIPS] or CLIPS
    summary = {}
    for tag in tags:
        if '--encode' in sys.argv:
            encode(tag)
        summary[tag] = audit(tag)
        print(tag, summary[tag], flush=True)
    if len(tags) == len(CLIPS):
        (ROOT/'motion.json').write_text(json.dumps(summary, indent=2)+'\n', encoding='utf8')
    print('RESULT PASS videos')
