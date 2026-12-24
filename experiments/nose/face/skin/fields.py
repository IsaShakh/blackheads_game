"""Anatomical fields on the approved sculpture. No UVs or target eligibility."""
import numpy as np
from forms import g, ramp
from sculpt import anatomy

LAYERS = {
    'Region': ('nose', 'left-cheek', 'right-cheek', 'forehead'),
    'Lower': ('glabella', 'chin', 'jaw', 'neck'),
    'Margin': ('lining', 'lid', 'vermilion', 'ordinary'),
    'Follicle': ('radius', 'depth', 'density', 'grain'),
    'Film': ('wide', 'oil', 'roughness', 'softness'),
    'Tint': ('red', 'green', 'blue', 'alpha')
}


def read(mesh, name):
    out = np.empty((len(mesh.vertices), 4), 'f')
    mesh.color_attributes[name].data.foreach_get('color', out.ravel())
    return out


def evaluate(mesh):
    xyz = np.empty((len(mesh.vertices), 3), 'f')
    mesh.vertices.foreach_get('co', xyz.ravel())
    x, y, z = xyz.T
    u = abs(x)
    front = ramp(y, 78, 28)
    lip, tear, _, hollow = read(mesh, 'Zones').T
    # Match the protected A0.2 vestibules, fade to the rim before the lumen.
    lumen = np.zeros_like(x)
    i = (u < 20) & (y < 4) & (abs(z) < 15)
    lumen[i] = anatomy(x[i], -y[i], z[i], masks=True)[0]
    lining = ramp(lumen, 0, .065)
    wet = ramp(tear, .012, .22)
    mouth = ramp(lip, .01, .28)
    ordinary = (1-lining)*(1-wet)*(1-mouth)
    yield 'Margin', (lining, wet, mouth, ordinary)

    # Overlapping soft envelopes, +X is the character's left.
    nose = front*g((u/(17.6-7*ramp(z, 3, 26)))**4)*ramp(z, -17, -4)*ramp(z, 35, 18)
    pad = front*ramp(u, 9, 25)*ramp(u, 70, 50)*ramp(z, -43, -11)*ramp(z, 32, 13)
    brow = front*ramp(z, 43, 62)*ramp(z, 122, 91)*ramp(u, 63, 41)
    left = pad*ramp(x, -6, 6)
    yield 'Region', (nose, left, pad-left, brow)
    mid = front*g(u/11)*g((z-42)/13)
    chin = front*g(u/21)*g((z+53)/14)
    jaw = g((z+57-.42*u)/12)*ramp(u, 14, 35)*ramp(y, 100, 38)
    neck = ramp(z, -45, -80)*ramp(y, 7, 42)
    yield 'Lower', (mid, chin, jaw, neck)

    orbital = front*g((u-30)/18)*g((z-33-.11*(u-31))/10)
    malar = front*g((u-44)/14)*g((z-13-.37*(u-41))/12)
    ridge = front*g(u/7.8)*g((z-20)/17)
    # The envelope varies aperture, never absolute coordinates or phase.
    center = front*g((u/31)**2)*g((z-1)/24)
    central = .54*center + .46*nose
    zone = np.clip(central + .36*brow + .29*chin + .17*mid, 0, 1)
    strength = ordinary*(1-.79*orbital)
    size = .72+.28*zone-.14*ridge
    depth = (.46+.49*zone+.17*pad*(1-zone)-.08*ridge)*strength
    density = (.79+.21*zone)*strength
    micro = (.66+.26*zone+.16*pad*(1-zone)+.08*jaw-.1*neck)*strength
    micro += (.995-micro)*(.76*malar+.47*orbital+.12*pad)*ordinary
    yield 'Follicle', (size, depth, density, micro)

    # Keep the highlight off the philtral columns. Spread the cheek
    # response along the upper malar plane toward the outer canthus.
    philtrum = front*g(u/17)*g((z+15.3)/6.7)*(1-mouth)
    crest = front*g((u-48)/11.5)*g((z-13-.36*(u-41))/12)
    inner = front*g((u-30)/12)*g((z-14)/11)
    trough = front*g((u-17)/12)*g((z-20)/9)*(1-wet)
    wide = (.54+.41*crest+.036*pad-.13*inner-.165*orbital
            -.19*hollow-.17*lining-.04*neck-.21*philtrum-.12*trough)
    oil = (.042+.78*central+.24*ridge+.36*brow+.11*mid+.13*chin)*strength*(1-.98*philtrum)*(1-.64*trough)
    rough = (.426-.069*central-.034*ridge-.105*crest+.047*inner-.034*brow+.085*orbital
             +.09*lining+.024*neck+.04*hollow+.139*philtrum+.056*trough)
    soft = (.30+.44*ramp(u, 4, 21)+.18*ramp(z, 15, 2))*(1-lining)
    yield 'Film', (wide, oil, rough, soft)

    # Keep the authored stains and seed 4112, temper local painted contrast.
    tint = read(mesh, 'Pigment')
    ear = ramp(u, 55, 66)*g((y-95)/23)*g((z-14)/27)
    temple = g((u-57)/10)*g((z-41)/19)*ramp(y, 82, 45)
    muzzle = front*g(u/28)*g((z+24)/15)
    veil = (.10*pad+.11*ridge+.16*muzzle+.09*orbital+.29*ear)*ordinary
    tint[:, :3] += (np.array((.544, .289, .176), 'f')-tint[:, :3])*veil[:, None]
    for mask, delta in [
        (nose, (.004, -.007, -.003)), (pad, (.005, -.004, .002)),
        (malar, (.003, .002, .001)), (temple, (-.021, -.009, -.004)),
        (orbital, (-.004, -.004, .003)), (brow, (.004, .005, -.001)),
        (chin, (.008, -.005, .002)), (muzzle, (-.008, .001, .002)),
        (ear, (.008, -.004, .003)), (neck, (-.013, -.004, -.003))]:
        tint[:, :3] += np.asarray(delta, 'f')*(mask*ordinary)[:, None]
    yield 'Tint', tint.T


def build(mesh):
    for name, channels in evaluate(mesh):
        data = np.stack(channels, axis=1).astype('f')
        assert np.isfinite(data).all() and data.min() >= 0 and data.max() <= 1.00001, (
            name, data.min(axis=0), data.max(axis=0))
        attr = mesh.color_attributes.new(name=name, type='FLOAT_COLOR', domain='POINT')
        assert attr.name == name
        attr.data.foreach_set('color', data.ravel())
