"""Frame counts, pixel dimensions, Cycles samples. Positions are in pixels."""
CLIPS = {'turn': (193, 768, 960, 12), 'zoom': (121, 720, 900, 16),
         'left': (169, 864, 576, 16), 'right': (169, 864, 576, 16)}


def zoom_camera(frame):
    t = frame/(CLIPS['zoom'][0]-1)
    f = t*t*(3-2*t)
    return 760*(74/760)**f, 195*(7.6/195)**f, 15*(1-f)


def travel(label, frame):
    t = frame/(CLIPS[label][0]-1)
    # Ease gently at either end without a long pause.
    f = t*.35+.65*t*t*(3-2*t)
    return (1 if label == 'left' else -1)*2520*f, 240*f
