"""Anatomical sections of portrait 02. Millimetres, depth d points forwards."""
import numpy as np
from sculpt import anatomy, g, join

EYE_X, EYE_D, EYE_Z = 28.7, -14.6, 34.6
RX, RD, RZ, SLOPE = 14.6, 12.7, 12.45, .21


def ramp(x, lo, hi):
    u = np.clip((x-lo)/(hi-lo), 0, 1)
    return u*u*(3-2*u)


def mix(a, b, weight):
    return a*(1-weight) + b*weight


def cut(a, b, radius):
    return -join(-a, -b, radius)


def spline(t, knots):
    """Cubic Hermite interpolation with centred slopes and flat ends."""
    x, y = np.array(knots, dtype=float).T
    slopes = np.r_[0, (y[2:]-y[:-2])/(x[2:]-x[:-2]), 0]
    i = np.clip(np.searchsorted(x, t)-1, 0, len(x)-2)
    dx = x[i+1]-x[i]
    u = np.clip((t-x[i])/dx, 0, 1)
    return (mix(y[i], y[i+1], u*u*(3-2*u)) +
            dx*u*(1-u)*((1-u)*slopes[i]-u*slopes[i+1]))


def mouth(u, z):
    # The oral fissure follows the dental arch. The upper tubercle sits
    # a little lower than the two lateral pads.
    t = u/23.1
    part = -29.8 - .48*g(u/4.2) + .29*g((u-7)/4.3) - .67*g((u-19)/5.5)
    h = z-part
    gate = ramp(u, 24.1, 18.5)
    edge = (8.2 + 2.12*g((u-6.1)/3.9) - 1.05*g(u/2.9)) * np.maximum(.13, 1-t*t)
    bottom = 11.9*np.maximum(.09, 1-t**2.5)
    upper = 5.18 + 1.55*g(u/4.7) + 1.62*g((u-11)/6.7)
    lower = 4.86 + 1.59*g((u-8.6)/7.1)
    arch = g((u/23.1)**2)
    top = upper*g((h-.46*edge)/(.87*edge+1.7))*ramp(h-edge, 3.75, -3.7)
    base = lower*g((h+.43*bottom)/(.65*bottom+.7))*ramp(h+bottom, -3.9, 2.4)
    lip = mix(base, top, ramp(h, -.6, .45))
    lip -= 3.45*g(h/.66) + .87*g(h/1.93)
    lip += .52*g((h-edge)/1.29) + .26*g((h+bottom)/1.3)
    # Philtral columns diverge towards the Cupid's bow.
    philtrum = (.69*g((u-3.4+.24*(z+13))/2.15) - .46*g(u/2.72))*g((z+17)/6)
    modiolus = -2.25*g((u-22.3)/3.3)*g((h-.05)/2.35)
    modiolus -= .85*g((u-21.5)/4.7)*g((h+3.1)/4)
    return arch*gate*lip + philtrum + modiolus - 1.14*g((z+44)/2.91)*g(u/13)


def planes(u, z):
    # Curvature of the muzzle and chin, malar fat pads and zygomatic arch.
    d = u*0 + 1.6 + 3.1*g((z-57)/28) - .0033*np.maximum(0, z-57)**2*g((z-87)/25)
    d += 6.1*g((z+53)/17)*g(u/20)
    d += 6.15*g((z+26)/17)*g(u/20)
    d -= 1.7*g((u-24)/11)*g((z+28)/15)
    d -= 8.5*ramp(u, 3, 37)*g((z+55)/17)
    d += 2.12*g((u-32)/19)*g((z-4)/24)
    d += .47*g((u-26)/11)*g((z-6)/17)
    d += 3.89*g((u-46)/16)*g((z-13-.24*(u-42))/16)
    d -= 2.6*g((u-45)/13)*g((z+13)/18)
    d += 1.8*g((u-54)/10)*g((z+21)/16)
    d -= 4.5*g((u-52)/11)*g((z-38)/14)
    # Orbital roof and low brow with a lateral peak.
    d += 2.98*g((u-23)/22)*g((z-51-2.25*g((u-36)/12))/8.1)
    d += 2.1*g(u/10)*g((z-44)/11)
    d -= 11.1*g((u-26)/17)*g((z-34)/11.1)
    d -= 4.1*g((u-41)/12)*g((z-35)/7)
    d += 1.8*g((u-31)/16)*g((z-62)/14)
    d += 1.79*g((u-32)/13)*g((z+17)/20)
    d -= .72*g((u-20+.50*(z+11))/3.15)*g((z+13)/12)
    d -= 1.2*g((u-12)/4)*g((z-25)/6)
    d -= .93*g((u-21)/9)*g((z-20+.45*(u-21))/5.6)
    if -56 < z < -6:
        d += mouth(u, z)
    return d


def mass(x, d, z):
    """Continuous sections from chin to occiput. A separate lower plane
    gives the mandibular angle and under-chin turn into the throat."""
    u = np.abs(x)
    w = spline(z, [(-75, 33), (-60, 38), (-43, 49), (-30, 54),
                   (-15, 57.8), (0, 61.6), (14, 64.3), (30, 63.1),
                   (45, 63.1), (64, 64.8), (93, 66.7)])
    c = spline(z, [(-65, -38), (-38, -53), (-12, -60), (22, -68),
                   (58, -75), (99, -78)])
    back = spline(z, [(-65, -88), (-30, -111), (-10, -129),
                      (13, -150), (44, -163), (64, -164), (95, -162)])
    h = planes(u, z)
    power = 2.1 + .68*g((z-12)/46)
    # The vault closes on the crown without a pole in the mesh.
    crown = (max(0, z-59)/77)**2
    side = (u/w)**power
    a = (side + crown - 1)*32
    front = a + 32*(np.maximum(0, d-c)/(h-c))**2
    rear = 32*((u/w)**2.1 + (np.minimum(0, d-c)/(back-c))**2 + crown - 1)
    head = mix(front, rear, ramp(d-c, 5, -17))
    if z < 65:
        jaw = -69.2 + .0106*u*u + .0015*(d+6)**2 + 3.6*ramp(-d, 7, 51)
        jaw += .019*np.maximum(0, d+7)**2 + 22*ramp(-d, 59, 142)
        head = cut(head, jaw-z, 13)
    if z < 23:
        axis = -80 + .23*(z+45)
        width = 40 + 10.1*g((z+135)/34) + 5.7*g((z+8)/24)
        depth = 46 + 4.5*g((z+113)/30)
        neck = ((x/width)**2 + ((d-axis)/depth)**2-1)*21
        # The paired sternomastoid ridges run down and inwards.
        neck -= 3.2*g((u-30-.31*(z+58))/6)*ramp(d, -90, -66)*g((z+66)/53)
        neck -= 1.65*g(u/9)*g((z+79)/13)*ramp(d, -75, -55)
        head = join(head, neck, 20)
        head = cut(head, -116-z, 2.4)
    return head


def lids(f, x, d, z):
    u = np.abs(x)
    a, b = u-EYE_X, z-EYE_Z
    # Aperture, measured along a slightly rising canthal axis.
    t = (u-16.2)/26.4
    line = -4.68 + 4.37*t + .15*np.sign(x)*g(a/11)
    bulge = 4*t*(1-t)
    top = line + 6.09*bulge*(1.27-.51*t) + .17*np.sign(x)*g(a/9)
    low = line - 2.82*bulge*(.54+.81*t) - .36*g((t-.15)/.087)
    upper = b-top
    lower = low-b
    gate = g((a-1)/11)
    # Pinch and turn the two canthi rather than extending a crease over the nose.
    gap = cut(upper, lower, 1.56)
    gap += .34*g((t-.125)/.067)*g((b+3.7)/1.29)
    gap -= .24*g((t-.058)/.056)*g((b+4.4)/.78)
    # The same ellipsoid parametrises the separate globe and the socket.
    r = (a/RX)**2 + (b/RZ)**2
    y = d-EYE_D+SLOPE*a
    orbit = (np.sqrt(r+(y/RD)**2)-1)*RD
    # Thin margins, pretarsal rolls and the low superior palpebral sulcus.
    thickness = 1.38 + .93*ramp(b, -4, 2)
    thickness += .89*g((lower-2.85)/2.45)*g((a+2)/11)
    thickness += .42*g((upper-.95)/1.2)*gate
    pad = orbit-thickness
    f = join(f, pad, 6.4)
    # Low crease fading into a slight hood towards the outer canthus.
    front = ramp(y, 3, 10)
    f += .74*g((upper-2.52)/1.02)*front*g((a-1)/9)
    f -= .86*g((upper-5.7)/3.8)*front*g(a/10)
    f += .56*g((lower-5.75)/1.75)*g((a+2)/11)*front
    f += .38*g((lower-1.42)/.55)*front*g((a+1)/9)
    f -= .6*g((a-12)/6.7)*g((b-3.8)/3.75)*ramp(y, 1, 6)
    f += 1.04*g((a-14.4)/6.2)*g((b-.24)/1.8)*ramp(y, 1, 6)
    # Transport the opening outwards, rounding the wet line into the globe.
    opening = cut(gap+.12*(orbit-.4)*ramp(b, -2, 1), -y, 1)
    void = join(orbit-.19, opening, .62)
    # The lacrimal lake is partially covered by a small medial cushion.
    cushion = (np.sqrt(((a+11.85)/2.32)**2+((b+4.18)/1.36)**2+
                       ((orbit-.78)/1.11)**2)-1)*1.3
    void = cut(void, -cushion, .92)
    void = join(void, orbit-.185, .36)
    return cut(f, -void, .79)


def pinna(f, u, d, z):
    """Tilted shell. q increases towards the back, v towards the upper helix."""
    v = z-16
    q = -d-94-.24*v
    p = u-66.3-.46*q-.081*v
    r = np.sqrt((q/(14.7+.085*v))**2+(v/27.4)**2)
    # Shell with a deep conchal bowl. Roll the outer lip back over the scapha.
    hollow = g((q+4)/8.1)*g((v+2)/11.1)
    lateral = .7 + 3.2*r**2 - 5.2*hollow
    ear = cut(cut(p-lateral, -p-3.85, 2), 16*(r-1), 3.9)
    helix = np.hypot((r-.888)*(16+7*(v/27)**2), p-4.1)-2.15
    ear = join(ear, cut(helix, -q-v*.58-6, 3), 2.45)
    # Rising antihelix, superior crus and transverse inferior crus.
    stem = 6.4 - .041*(v+.7)**2
    arc = np.hypot(q-stem, p-2.85)-2.85
    ear = join(ear, cut(arc, abs(v+2)-12, 4), 2.3)
    for a, b, slope, rad in [(7, 7.8, -.47, 2.1), (12, 6, 1.15, 2.2)]:
        limb = np.hypot((v-a-slope*(q-2))*.8, p-2.75)-rad
        ear = join(ear, cut(limb, abs(q)-b, 3.2), 2.1)

    def knob(cx, cy, cz, rx, ry, rz):
        return (np.sqrt(((p-cx)/rx)**2+((q-cy)/ry)**2+((v-cz)/rz)**2)-1)*min(rx, ry, rz)

    ear = join(ear, knob(-.3, -2, -19, 6.4, 10.1, 8.7), 3.9)
    ear = join(ear, knob(3, -10.6, -2, 4.3, 3.3, 5.1), 1.9)
    ear = join(ear, knob(3.1, -3.2, -12, 3.6, 4.8, 3.25), 2.6)
    ear = join(ear, knob(-4.2, -6.3, .2, 7.9, 8.7, 16), 3.1)
    f = join(f, ear, 5.4)
    return cut(f, -knob(1.4, -6.1, -3.4, 5, 4.7, 5.65), 2.5)


def section(xs, ds, z):
    x, d = xs[:, None], ds[None, :]
    f = mass(x, d, z)
    if -22 < z < 49:
        ix, iy = abs(xs) < 43, ds > -20
        xx, dd = x[ix], d[:, iy]
        old = anatomy(xx, dd, z)
        limit = 18.9 - 10*ramp(z, 6, 26)
        span = 12.2 + 4.65*g((z-2)/19)
        weight = ramp(np.abs(xx), limit+span, limit)*ramp(z, -21, -11.2)*ramp(z, 48, 30)
        # No rescaling, reflection or displacement inside the nasal patch.
        i = np.ix_(ix, iy)
        f[i] = mix(f[i], old, weight*ramp(dd, -19, -8))
    if 13 < z < 56:
        i = np.ix_((abs(xs) > 6) & (abs(xs) < 52), (ds > -41) & (ds < 16))
        f[i] = lids(f[i], xs[i[0]], ds[i[1]], z)
    if -18 < z < 50:
        i = np.ix_(abs(xs) > 46, (ds > -120) & (ds < -64))
        f[i] = pinna(f[i], np.abs(xs[i[0]]), ds[i[1]], z)
    return f
