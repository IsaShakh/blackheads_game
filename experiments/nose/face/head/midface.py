"""Paired malar planes and the glabella. Cubic control nets in local mm."""
import numpy as np
from forms import EYE_X, EYE_Z, RX, RZ, g, margins, orbital_shift, EYE_D, SLOPE, RD


def fade(x, a, b):
    t = np.clip((x-a)/(b-a), 0, 1)
    return t**3*(10+t*(6*t-15))


def basis(t):
    i = np.floor(t).astype(int)
    f = t-i
    return i, ((1-f)**3/6, (4-6*f*f+3*f**3)/6,
               (1+3*f+3*f*f-3*f**3)/6, f**3/6)


def patch(u, v, net):
    """Uniform cubic splines. Even extension at the sagittal plane."""
    i, a = basis(u)
    j, b = basis(v)
    out = np.zeros_like(u)
    for k in range(4):
        row = np.clip(j+k-1, 0, len(net)-1)
        for l in range(4):
            col = np.minimum(abs(i+l-1), net.shape[1]-1)
            out += a[l]*b[k]*net[row, col]
    return out


# Depth along -Y. The anterior cheek widens under the orbital margin
# and turns gradually onto the lateral plane over the masseter.
MALAR = np.array([
    # |X|    15     20     25     30     35     40     45     50     55     60     65
    [      4.7,  -1.2,  -4.7,  -7.4, -10.5, -14.5, -19.3, -26.4, -37.5, -53.0, -72.0],  # -35
    [      4.6,    .1,  -3.8,  -5.6,  -8.3, -11.8, -16.7, -24.0, -35.2, -49.0, -68.0],
    [      4.0,    .7,  -1.9,  -3.6,  -6.4,  -9.5, -14.2, -21.2, -30.4, -45.0, -60.0],
    [      4.1,   1.8,   -.1,  -1.7,  -4.1,  -7.4, -12.1, -18.6, -26.9, -38.5, -53.0],
    [      4.1,   2.8,   1.6,    .1,  -2.4,  -5.7, -10.6, -16.8, -24.1, -34.5, -49.0],
    [      4.1,   3.8,   2.9,   1.5,  -1.0,  -4.3,  -9.0, -15.0, -22.5, -31.6, -47.0],
    [      4.6,   4.5,   3.7,   2.3,    .0,  -3.4,  -7.9, -13.9, -21.0, -29.8, -45.0],
    [      4.8,   4.8,   4.3,   3.0,    .8,  -2.4,  -7.0, -13.0, -20.0, -28.0, -44.0],  # 0
    [      4.9,   4.9,   4.6,   3.4,   1.4,  -1.8,  -6.3, -12.4, -19.4, -27.1, -42.0],
    [      4.2,   4.5,   4.2,   3.1,   1.2,  -1.9,  -6.4, -12.3, -19.1, -26.8, -41.0],
    [      3.0,   2.5,   2.2,   1.3,   -.6,  -3.6,  -8.1, -13.7, -20.2, -28.0, -42.0],
    [       .0,  -1.9,  -2.0,  -2.5,  -4.1,  -7.3, -12.0, -17.5, -23.2, -29.6, -44.0],
    [     -3.1,  -4.9,  -5.2,  -5.7,  -7.6, -12.3, -18.9, -23.8, -27.1, -32.5, -45.0],
    [     -3.5,  -4.8,  -4.3,  -4.7,  -7.7, -12.6, -22.3, -27.6, -30.1, -35.3, -46.0]   # 30
])

# Paired brow heads separated by a soft glabellar plane. The narrow
# radix widens superiorly without leaving a vertical ridge at X=0.
ROOT = np.array([
    # X    0     4     8    12    16    20    24    28    32
    [   11.6, 10.1,  4.1,   .9, -1.9, -3.5, -4.7, -5.4, -6.3],  # 24
    [    9.39, 8.22, 4.18,   .63, -2.6, -3.8, -4.1, -4.2, -5.0],
    [    7.18, 5.65, 3.13,   .42, -1.9, -3.6, -3.0, -3.3, -4.0],
    [    4.86, 3.65, 1.81,   .27, -1.1, -2.5, -2.1, -2.3, -3.2],
    [    3.29, 2.48, 1.34,   .18, -1.1, -2.8, -2.1, -2.0, -2.4],
    [    3.14, 2.89,  2.14,   .9,  -.3, -2.3, -3.5, -3.6, -4.9],
    [    4.2,  3.8,  3.52,  3.2,  2.3,   .4, -1.7, -3.2, -4.2],
    [    4.5,  4.6,  4.8,  4.8,  4.4,  3.4,  2.4,   .6, -1.1],
    [    4.6,  4.7,  4.8,  4.7,  4.4,  3.9,  3.0,  1.7,  -.2],
    [    4.5,  4.6,  4.7,  4.5,  4.0,  3.6,  2.9,  1.5,  -.8],
    [    4.3,  4.4,  4.4,  4.2,  3.8,  3.2,  2.4,   .9, -1.0],
    [    3.9,  3.9,  3.9,  3.6,  3.1,  2.4,  1.3,  -.1, -2.3]   # 68
])


def fair_radix(x, y, z):
    """Fair the transition over the top of A0.2 in physical coordinates.

    Estimate the anterior surface on a uniform grid. A second, broader
    Gaussian compensates for the shrinkage of a curved surface under
    averaging. Avoid vertex-index filtering across the variable grid.
    """
    t = np.arange(-22., 22.01, .25)
    u, v = x, z-33
    support = (abs(u) < 18) & (abs(v) < 21) & (y < 3.6)
    i = np.rint((u[support]-t[0])*4).astype(int)
    j = np.rint((v[support]-t[0])*4).astype(int)
    idx = i*len(t)+j
    n = np.bincount(idx, minlength=t.size**2).reshape(t.size, -1)
    w = np.bincount(idx, y[support], minlength=t.size**2).reshape(n.shape)
    # Use one vote per occupied cell, independent of vertex density.
    values = w/np.maximum(n, 1)
    def mean(sigma):
        k = g((t[:, None]-t)/(sigma*np.sqrt(2)))
        return (k @ values @ k)/np.maximum(k @ (n > 0) @ k, 1e-10)
    fitted = 1.57*mean(2.74)-.57*mean(4.31)

    a = abs(u)
    free = fade(z, 28.32, 32.12)
    edge = fade(a, 8.44+4*fade(z, 23, 18), 11.6+4*fade(z, 23, 18))
    weight = (free+(1-free)*edge)*fade(z, 21, 26)*fade(z, 46, 39)
    # Let the upper end fall off across the orbital rim. Reduce the
    # displacement at the rim to avoid a vertical crease near the lid.
    weight *= fade(a, 16.7, 9.18)*fade(y, 3.4, 1.6)
    ids = weight > 0
    d = patch((u[ids]-t[0])*4, (v[ids]-t[0])*4, fitted.T)-y[ids]
    y[ids] += weight[ids]*.84*np.tanh(d/.84)


def sculpt(vertices):
    x, y, z = vertices.T
    u = np.abs(x)
    mask = (u < 31) & (z > 17.4) & (z < 67) & (y < 12)
    a, b = u[mask], z[mask]
    arch = fade(b, 40, 54)
    # Let the sidewalls settle before the centre. Preserve the A0.2
    # cut at Z=28 and the neighbouring faces of the nasal strip.
    release = fade(a, 8.38+4*fade(b, 23, 18), 12.62+4*fade(b, 23, 18))
    release *= .64*fade(b, 22.8, 30.2)
    weight = (release+(1-release)*fade(b, 28.27, 33.65))*fade(b, 67, 55)
    edge = 3.45*fade(b, 30, 25.5)
    weight *= fade(a, 16.8+13*arch+edge, 11.4+5*arch+edge)*fade(y[mask], 9.6, 4)
    depth = patch(a/4, (b-24)/4, ROOT)
    depth += .09*g(a/3.1)*g((b-34)/6.7)
    depth += .12*np.tanh(x[mask]/9)*g((b-47)/10)
    weight *= fade(abs(y[mask]+depth), 4.8, 2.2)
    y[mask] -= weight*(y[mask]+depth)
    # Reconstruct the slope from the outermost protected section to
    # the canthus. The ridge of the old field migrated laterally near
    # Z=29, leaving a notch when it met the orbital control net.
    border = 18.8-10*np.clip((b-6)/17, 0, 1)
    lift = .38*fade(a, border, border+9.1)*g((a-16.5)/7.6)*g((b-23)/6.9)
    y[mask] -= lift*fade(b, 17.5, 22)*fade(b, 30, 26)*fade(y[mask], 8, 4)

    fair_radix(x, y, z)
    # Interpolate just the lateral shoulder of the bridge from measured
    # transverse sections. Fade in beyond the final protected voxel ring.
    net = np.array([
        # X       8    10    12    14    16
        [      4.12, 1.87,  .55, -.62, -1.32],  # Z 22
        [      4.66, 1.77,  .21, -.98, -2.05],
        [      5.03, 1.99,  .22, -.92, -2.15],
        [      5.67, 2.77,  .58, -.83, -2.14],
        [      5.19, 3.01,  .91, -.76, -1.92],
        [      3.66, 2.13,  .62, -.56, -1.71],
        [      2.71, 1.56,  .47, -.46, -1.16],
        [      2.03, 1.18,  .31, -.33, -1.05]])
    strength = .97*fade(a, 8.29, 9.84)*fade(a, 15.91, 11.44)
    strength *= fade(b, 23.1, 25.92)*fade(b, 37., 31.04)*fade(y[mask], 4.1, 2.8)
    target = patch((a-8)/2, (b-22)/2, net)
    y[mask] -= strength*(target+y[mask])

    mask = (u > 13) & (u < 62) & (z > -34) & (z < 30) & (y < 55)
    a, b = u[mask], z[mask]
    start = 18.5-5.3*fade(b, 8, 23)
    weight = fade(a, start, start+8.5)*fade(a, 61.5, 48)
    roll = fade(a, 30, 51)
    weight *= fade(b, -34, -13)*fade(b, 25.5+4*roll, 14.5-2.5*roll)
    depth = patch((a-15)/5, (b+35)/5, MALAR)
    # Let the outer apex rise laterally rather than cross the whole
    # cheek at constant height. Ease into the plane below the zygoma.
    # A single diagonal volume rather than overlapping peaks above
    # a horizontal trough. Leave the preauricular setback independent.
    rise = b-.34*(a-38)
    depth += 1.98*g((a-43.4)/14.3)*g((rise-11.52)/15.94)
    depth -= 1.36*g((a-45)/17.7)*g((rise+11)/15.1)
    depth -= .78*g((a-26)/11.9)*g((b-2)/14.7)
    depth += .32*np.sign(x[mask])*g((a-39)/14)*g((b-3)/17)
    # The posterior wall of each lid has the same X and Z as anterior
    # skin. Exclude it using the distance to the sculpting surface.
    delta = y[mask]+depth
    lid = fade(b, 15, 22)*fade(a, 50, 41)
    weight *= 1-lid*(1-fade(abs(delta), 5.6, 2.9))
    # At the lateral edge the depth difference grows as the skin turns
    # away from the face. Keep the displacement monotone in that region.
    # A hard return to the original surface leaves a ridge on the masseter.
    outer = fade(a, 39, 52)
    limited = delta/(1+(delta/3.8)**4)**.25
    weight *= fade(y[mask], 54, 29)
    y[mask] -= weight*(delta + outer*(limited-delta))
    lateral_rim(vertices)


# Depth along +Y at 4 mm intervals. The zygoma runs obliquely from
# the infraorbital rim to the temple. The lower cheek rolls underneath.
ORBITAL_RIM = np.array([
    # X 28    32    36    40    44    48    52    56    60    64
    [ -2.6, -1.6,   .5,  3.6,  7.6, 12.6, 18.1, 24.9, 34.0, 51.0],  # 0
    [ -4.1, -3.1, -1.6,   .9,  4.7,  9.4, 15.1, 21.3, 29.9, 43.1],
    [ -4.5, -3.6, -2.1,   .1,  3.1,  7.3, 12.6, 18.8, 26.4, 39.9],
    [ -4.1, -3.2, -1.8,   .1,  3.0,  6.9, 11.6, 17.4, 25.3, 38.3],
    [ -2.1, -1.4,  -.1,  1.8,  5.0,  8.9, 13.1, 18.2, 25.2, 38.9],
    [  1.3,  1.9,  3.2,  5.9,  9.2, 13.2, 16.9, 21.3, 27.1, 40.3],  # 20
    [  4.3,  5.2,  7.9, 11.3, 14.5, 17.5, 20.7, 24.4, 30.1, 42.4],
    [  3.1,  4.9,  7.9, 12.2, 17.6, 20.7, 23.8, 27.1, 32.6, 44.6],
    [  3.1,  4.2,  7.1, 12.3, 18.7, 22.2, 25.3, 28.7, 34.3, 46.2],
    [  2.4,  3.2,  5.2,  9.4, 17.4, 22.6, 26.1, 29.6, 35.0, 46.5],
    [  2.5,  3.1,  4.9, 10.1, 17.1, 22.6, 26.1, 29.8, 35.6, 47.2],  # 40
    [  3.4,  4.4,  7.8, 13.3, 18.6, 23.1, 26.5, 30.1, 36.3, 47.7],
    [  2.4,  5.2,  8.1, 13.6, 18.7, 22.8, 26.4, 30.4, 36.6, 47.5],
    [  -.2,  2.7,  6.7, 11.3, 16.1, 20.8, 25.1, 29.5, 35.7, 46.1],
    [ -1.5,   .3,  3.4,  7.8, 13.2, 18.9, 23.4, 28.1, 34.3, 44.7]   # 56
])


def lateral_rim(vertices):
    x, y, z = vertices.T
    mask = (abs(x) > 27) & (abs(x) < 66) & (z > 0) & (z < 56) & (y < 56)
    a, b = abs(x[mask]), z[mask]
    # Fade with the oblique orbital margin, clear of the globe.
    radius = np.hypot(a-EYE_X, (b-EYE_Z)*RX/RZ)
    weight = fade(radius, 14.98, 22.01)*fade(a, 27, 44)
    weight *= fade(a, 65.5, 54)*fade(b, 0, 14)*fade(b, 56, 44)
    weight *= fade(y[mask], 55, 33)
    target = patch((a-28)/4, b/4, ORBITAL_RIM)
    target -= .26*np.sign(x[mask])*g((a-42)/14)*g((b-9)/15)
    y[mask] += .56*weight*(target-y[mask])
    # Fullness rises obliquely as the cheek turns around the zygoma.
    apex = 2.37*g((a-46.39)/11.34)*g((b-14.48-.33*(a-44))/14.74)
    apex -= .19*g((a-33.8)/8.95)*g((b-11.94)/11.65)
    y[mask] -= apex*fade(radius, 14.91, 22.72)*fade(b, 0, 16.7)*fade(a, 27, 38)*fade(y[mask], 55, 32)
    fair_temple(vertices)
    lower_pad(vertices)


def lower_pad(vertices):
    """Round the pretarsal tissue without moving the wet line or socket."""
    x, y, z = vertices.T
    mask = (abs(x) > 16) & (abs(x) < 46) & (z > 13) & (z < 35) & (y < 23)
    a, b, d = x[mask], z[mask], y[mask]
    t, _, low = margins(a)
    h = EYE_Z+low-b
    u = abs(a)-EYE_X
    # Gate by the forward hemisphere and distance outside the eye.
    axial = -d-orbital_shift(a, d, b)-EYE_D+SLOPE*u
    r = np.sqrt((u/RX)**2+((b-EYE_Z)/RZ)**2+(axial/RD)**2)
    skin = fade(axial, 1, 5)*fade(r, 1.044, 1.148)
    skin *= fade(t, .025, .24)*fade(t, 1.059, .81)*fade(h, .26, 2.44)*fade(h, 11, 6)
    y[mask] -= .55*skin*g((h-3.21-.04*u)/3.45)*g((u-2.01)/11.1)


def fair_temple(vertices):
    """Fit the forward skin along an oblique plane through the cheekbone."""
    x, y, z = vertices.T
    for side in (-1, 1):
        ids = np.flatnonzero((side*x > 17) & (y < 62) & (abs(z-26) < 52))
        a, b = side*x[ids], z[ids]
        # Rotate into the local plane so we can sample the temple and
        # anterior cheek with the same spacing even at a steep turn.
        u = (a+y[ids])/np.sqrt(2)
        depth = (a-y[ids])/np.sqrt(2)
        step = .65
        grid = np.arange(-46, 46, step)
        n = len(grid)
        p, q = (u-45-grid[0])/step, (b-26-grid[0])/step
        i, j = np.rint(p).astype(int), np.rint(q).astype(int)
        valid = (i >= 0) & (j >= 0) & (i < n) & (j < n)
        field = np.full((n, n), -np.inf)
        np.maximum.at(field, (j[valid], i[valid]), depth[valid])
        # Each ray contributes only the outer surface, never the socket.
        occupied = np.isfinite(field)
        field[~occupied] = 0
        def filtered(sigma):
            k = g((grid[:, None]-grid)/(np.sqrt(2)*sigma))
            return (k @ field @ k)/np.maximum(k @ occupied @ k, 1.e-10)
        target = 1.46*filtered(5.45)-.46*filtered(8.9)
        radius = np.hypot(a-EYE_X, (b-EYE_Z)*RX/RZ)
        w = fade(radius, 14.61, 20.86)*fade(a, 26, 43.1)
        w *= fade(u, 77, 60)*fade(b, -17, -1)*fade(b, 55, 41)
        use = w > 0
        delta = patch(p[use], q[use], target)-depth[use]
        move = w[use]*1.78*np.tanh(delta/2.61)
        x[ids[use]] += side*move
        y[ids[use]] -= move


# Lateral setback in mm. Each row runs from the front cheek to the
# preauricular plane. Taper along the arch, not into the lower eyelid.
ARCH_SETBACK = np.array([
    # Y   0    12    24    36    48    60    72    84    96
    [     0,    0,    0,    0,    0,    0,    0,    0,    0],   # Z -20
    [     0,    0,    0,    0,    0,  .02,   .1,    0,    0],   # -14
    [     0,    0,  .14,  .42,  .91, 1.25, 1.43,    0,    0],   # -8
    [     0,    0,  .31, 1.26, 1.94, 2.38, 2.84,    0,    0],   # -2
    [     0,    0,  .85, 2.14, 2.65, 2.85, 3.38,    0,    0],   # 4
    [     0,  .06, 1.28, 2.68, 3.01, 2.87, 3.36,    0,    0],   # 10
    [     0,  .03,  .89, 2.08, 2.47, 1.96, 1.91,    0,    0],   # 16
    [     0,    0,  .48, 1.19, 1.07,  .57,  .39,    0,    0],   # 22
    [     0,    0,  .23,   .4,  .31,  .12,    0,    0,    0],   # 28
    [     0,    0,    0,    0,    0,    0,    0,    0,    0],   # 34
    [     0,    0,    0,    0,    0,    0,    0,    0,    0]    # 40
])


def soften_arch(vertices):
    """Turn the outer cheek into the side of the face, ahead of the ear."""
    x, y, z = vertices.T
    ids = np.flatnonzero((abs(x) > 37) & (y > -5) & (y < 87) & (z > -21) & (z < 40))
    a, d, b = np.abs(x[ids]), y[ids], z[ids]
    outer = fade(a, 37, 56)*fade(d, -5, 15)*fade(d, 87, 74)
    outer *= fade(b, -21, -14)*fade(b, 40, 30)
    side = patch(d/12, (b+20)/6, ARCH_SETBACK)
    x[ids] -= np.sign(x[ids])*outer*side
    # Carry the front pad down and soften the trough over the masseter.
    rim = fade(a, 37, 52)*fade(d, -5, 11)*fade(d, 42, 19)
    rim *= fade(b, 29, 17)*fade(b, -21, -5)
    y[ids] += rim*(.21*g((b-15)/10.8)-1.53*g((b+1)/13.6))
    # Keep the far contour rounded below the infraorbital rim.
    x[ids] += np.sign(x[ids])*rim*(.53*g(b/10.8)+1.11*g((b-22)/10.53))
