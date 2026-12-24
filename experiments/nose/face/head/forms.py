"""Anatomical sections of portrait 02. Millimetres, depth d points forwards."""
import numpy as np
from sculpt import anatomy, g, join

EYE_X, EYE_D, EYE_Z = 28.7, -14.6, 34.6
ORBIT_ADVANCE = -3.58
RX, RD, RZ, SLOPE = 14.6, 12.7, 12.45, .21


def ramp(x, lo, hi):
    u = np.clip((x-lo)/(hi-lo), 0, 1)
    return u*u*(3-2*u)


def orbital_shift(x, y, z):
    # A single deformation for both the lid and the underlying globe.
    # Preserve the shape of the cornea and feather into the orbital rim.
    u = np.abs(x)
    nasal = 18.9-10*ramp(z, 8, 24)
    medial = ramp(u, nasal, nasal+17.1)
    # The lateral canthus wraps back toward the temple. Keep the optical
    # centre rigid and move the canthus and socket with the sclera.
    recess = 2.77*ramp(u, 32.18, 46.62)
    support = ramp(u, 62, 44)*ramp(abs(z-EYE_Z), 29.6, 8.4)
    # Blend the glabella outside A0.2. The same field is evaluated at
    # every point of the globe so the ocular clearance is preserved.
    brow = (1.84*g((z-39)/13)+1.2*g((z-51)/11))*ramp(z, 28.5, 42.2)
    brow = brow*g(u/12.1)+.92*g((u-17)/11)*g((z-52)/10.4)*ramp(z, 29, 39)
    brow *= ramp(u, 28, 16)
    return ((ORBIT_ADVANCE-recess)*medial*support-brow)*ramp(y, 58, 30)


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


def lip_lines(x):
    # The upper tubercle sits slightly to one side of the mental cleft.
    u = np.hypot(x-.36, 1.05)
    # Transverse sections through the closed commissures, in mm.
    # The seam flattens before the corners. The peaks and the lower
    # vermilion are independent of the seam curvature.
    part = spline(u, [(0, -30.46), (2, -30.36), (6.2, -30.07),
                      (12, -30.33), (17.7, -30.82), (22.5, -30.99), (25, -30.69)])
    part += .009*x + .17*g((x+12)/3.6) - .08*g((x-8)/2.6)
    edge = spline(u, [(0, 8.31), (2, 8.58), (5.8, 9.44), (9, 8.31),
                      (14, 5.79), (19.8, 2.49), (23.3, .56)])
    bottom = spline(u, [(0, 12.52), (6.8, 11.96), (12, 9.81), (17, 5.84),
                        (20.6, 2.67), (23.5, .47)])
    return part, edge+.21*g((x+6)/3.11), bottom+.17*g((x+7)/4.3)


def mouth(x, z):
    part, edge, bottom = lip_lines(x)
    h = z-part
    u = np.hypot(x-.36, 1.05)
    gate = ramp(u, 24.5, 18)
    upper = 4.67 + 1.33*g((x-.33)/5.4) + 1.52*g((u-9.7)/6.35)
    lower = 3.44 + 2.27*g((u-7.43)/6.86)
    arch = g((u/21.6)**2)
    top = upper*g((h-.61*edge)/(.82*edge+1.98))*ramp(h-edge, 5.19, -4.13)
    top += .76*g((h-3.59)/3.58)*g((x-.53)/4.93)
    base = lower*g((h+.44*bottom)/(.69*bottom+.71))*ramp(h+bottom, -4.1, 2.25)
    base += .28*g((h+1.67)/1.42)*g((u-9.2)/5.7)
    lip = mix(base, top, ramp(h, -.65, .56))
    lip -= (1.18+.59*g((u-7.6)/4.4))*g(h/(.44+.14*g(u/9))) + .56*g(h/1.74)
    lip += .17*g((h-edge)/1.72) + .16*g((h+bottom)/1.63)
    # Short oblique compression lines converge towards the mouth opening.
    folds = 0.
    for cx, slope, width, reach in [
            (-15, .41, .5, 3.1), (-11.6, .18, .41, 5), (-9.8, .23, .6, 4),
            (-6.2, .14, .44, 5.2), (-3.7, .07, .48, 3.25), (1, -.014, .51, 6),
            (4.8, -.19, .41, 4.5), (7.2, -.12, .46, 3.2), (10.4, -.22, .45, 4),
            (14.2, -.44, .54, 3.66)]:
        folds -= .119*g((x-cx-slope*h-.105*np.sin(1.74*h+cx))/width)*g((h+2.2)/reach)
    # Narrow creases at the upper tubercle and paired lateral lip volumes.
    furrows = 0.
    for i, cx in enumerate((-14, -10.6, -8, -5.9, -3.1, -.53, 2.2, 4.97, 8.25, 10.1, 13)):
        q = x-cx-.018*h*cx-.16*np.sin(1.4*h+i)
        furrows -= (.088+.025*np.cos(i*4))*g(q/.44)*g((h-3.1)/(2.3+.67*np.sin(i)))
    lip += 1.96*folds + 1.74*furrows
    # Philtral columns diverge towards the Cupid's bow.
    philtrum = (.64*g((u-3.1+.235*(z+13))/2.07) - .37*g(u/2.49))*g((z+17)/6)
    modiolus = -1.83*g((u-21.56)/3.63)*g((h+.17)/2.55)
    modiolus -= .79*g((u-21.7+.23*h)/4.45)*g((h+3.1)/4)
    modiolus += .18*g((u-24.8+.42*h)/3.7)*g((h+2.7)/4.9)
    return arch*gate*lip + philtrum + modiolus - 1.1*g((z+44)/3.14)*g(u/14)


def planes(x, z):
    u = np.abs(x)
    # Curvature of the muzzle and chin, malar fat pads and zygomatic arch.
    d = u*0 + 1.6 + 3.1*g((z-57)/28) - .0033*np.maximum(0, z-57)**2*g((z-87)/25)
    d += 6.39*g((z+54.1)/16.7)*g((x-.56)/21.35)
    d += .39*np.sign(x)*g((u-41)/13)*g((z-1)/18)
    d += 6.15*g((z+26)/17)*g(u/20)
    d -= 1.7*g((u-24)/11)*g((z+28)/15)
    d -= 8.5*ramp(u, 3, 37)*g((z+55)/17)
    d += 1.72*g((u-32)/19)*g((z-4)/24)
    d += 1.24*g((u-30)/12)*g((z-6)/17)
    d += 1.04*g((u-35)/10)*g((z+7)/17)
    d += 3.96*g((u-44)/17)*g((z-12-.22*(u-42))/18)
    d -= 1.49*g((u-45)/16)*g((z+15)/23)
    d += .98*g((u-54)/14)*g((z+23)/22)
    d -= 4.5*g((u-52)/11)*g((z-38)/14)
    # Orbital roof and low brow with a lateral peak.
    d += 2.98*g((u-23)/22)*g((z-51-2.25*g((u-36)/12))/8.1)
    d += 2.1*g(u/10)*g((z-44)/11)
    d -= 11.1*g((u-26)/17)*g((z-34)/11.1)
    d -= 4.1*g((u-41)/12)*g((z-35)/7)
    d += 1.8*g((u-31)/16)*g((z-62)/14)
    d += 1.79*g((u-32)/13)*g((z+17)/20)
    d -= .94*g((u-26)/9.6)*g((z+2)/11.5)
    d -= .32*g((u-20+.50*(z+11))/3.7)*g((z+13)/10)
    d += .27*g((u-25)/7.6)*g((z+15)/8.4)
    d -= 1.2*g((u-12)/4)*g((z-25)/6)
    d -= .46*g((u-21)/11)*g((z-20+.4*(u-21))/6.9)
    if -56 < z < -6:
        d += mouth(x, z)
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
    h = planes(x, z)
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
        axis = -80 + .224*(z+45)
        width = 40 + 10.1*g((z+135)/34) + 5.7*g((z+8)/24)
        depth = 46 + 4.5*g((z+113)/30)
        neck = ((x/width)**2 + ((d-axis)/depth)**2-1)*21
        # The paired sternomastoid ridges run down and inwards.
        neck -= 2.16*g((u-30-.31*(z+58))/8.5)*ramp(d, -90, -66)*g((z+66)/53)
        neck -= 1.25*g(u/11)*g((z+79)/17)*ramp(d, -75, -55)
        head = join(head, neck, 20)
        head = cut(head, -116-z, 2.4)
    return head


def cornea(a, b):
    # In the optical zone the cornea is steeper than the sclera.
    # Fade out the orbital tilt near the apex, not at the canthi.
    r2 = (a/6.48)**2 + (b/6.48)**2
    return (1.01+.155*a)*np.maximum(0, 1-r2)**1.39


def margins(x, bridge=False):
    u = np.abs(x)
    a = u-EYE_X
    if bridge:
        # Legacy field only in the A0.2 blend zone.
        t = (u-15.67)/27.63
        line = -5.09 + 4.46*t + .18*np.sign(x)*g(a/11)
        bulge = 4*t*(1-t)
        top = line + 5.39*bulge*(1.282-.456*t) + .127*np.sign(x)*g(a/9)
        top -= .369*g((t-.788)/.154) + .4*g((t-.123)/.1)
        low = line - 2.61*bulge*(.545+.7*t) - .24*g((t-.12)/.068)
        low += .56*g((t-.22)/.126) + .28*g((t-.62)/.161) - .16*g((t-.802)/.142)
        low += .13*np.sign(x)*g((t-.27)/.125)
        return t, top, low
    # Trace the wet margins independently. Extend across each canthus so
    # the cut closes cleanly. The flat apex is temporal to the pupil.
    t = (u-15.84)/26.95
    top = spline(t, [(-.12, -11), (0, -5.71), (.10, -2.29), (.24, 1.08),
                     (.39, 2.66), (.54, 2.96), (.68, 2.57), (.81, 1.71),
                     (.941, .17), (1, -.48), (1.11, -1.72)])
    low = spline(t, [(-.12, -3.1), (0, -5.24), (.105, -4.78), (.19, -4.71),
                     (.33, -4.94), (.48, -4.96), (.64, -4.33), (.77, -3.39),
                     (.923, -1.24), (1, -.15), (1.1, 2.45)])
    top += np.sign(x)*(.16*g((t-.38)/.3)-.14*g((t-.85)/.21))
    low += np.sign(x)*(.13*g((t-.24)/.28)-.09*g((t-.69)/.26))
    return t, top, low


def lids(f, x, d, z, bridge=False):
    a, b = np.abs(x)-EYE_X, z-EYE_Z
    t, top, low = margins(x, bridge)
    upper = b-top
    lower = low-b
    gate = g((a-1)/11)
    # Pinch and turn the two canthi rather than extending a crease over the nose.
    gap = cut(upper, lower, 2.12)
    gap += .23*g((t-.134)/.087)*g((b+3.7)/1.29)
    gap -= .24*g((t-.058)/.056)*g((b+4.4)/.78)
    # The same ellipsoid parametrises the separate globe and the socket.
    r = (a/RX)**2 + (b/RZ)**2
    y = d-EYE_D+SLOPE*a
    orbit = (np.sqrt(r+((y-cornea(a, b)*ramp(y, 4, 8))/RD)**2)-1)*RD
    # Thin margins, pretarsal rolls and the low superior palpebral sulcus.
    thickness = 1.38 + .93*ramp(b, -4, 2)
    # The lower pretarsal pad tapers and turns up at the lateral canthus.
    if bridge:
        roll = lower-2.95-.25*np.sign(x)+.086*a
        thickness += 1.36*g(roll/2.67)*g((a+1.67)/10.8)
        thickness += .42*g((upper-.95)/1.2)*gate
    else:
        roll = lower-3.32-.15*np.sign(x)+.02*a+.0041*a*a
        thickness += 2.51*g(roll/4.36)*g((a+.58)/12.2)
        thickness += .26*g((lower-1.83)/1.74)*g((a+3.1)/9.6)
        thickness += .41*g((lower-2.95)/2.87)*g((a-5.86)/5.7)
        thickness += .29*g((upper-.92)/1.71)*gate
    thickness += .88*g((upper-2.67)/2.65)*g((a-6)/6.57)
    pad = orbit-thickness+cornea(a, b)*ramp(orbit, .12, 1.35)
    f = join(f, pad, 6.4)
    # Low crease fading into a slight hood towards the outer canthus.
    front = ramp(y, 3, 10)
    crease = upper-1.65-.67*g((a-4)/7.6)-.21*np.sign(x)
    if bridge:
        f += .58*g(crease/.77)*front*g((a-3)/9.1)
        f -= 1.32*g((crease-2.08)/3.46)*front*g((a-1.65)/11)
    else:
        f += .32*g(crease/.82)*front*g((a-2)/9.39)
        f -= 1.33*g((crease-1.69)/4.48)*front*g((a-1.65)/12.4)
    if bridge:
        f -= .68*g((a+9+.43*b)/2.47)*g((b-.83)/5.62)*front
        f -= .6*g((a+11.5+.32*b)/2.2)*g((b-.6)/5.5)*front
        f += .42*g((roll-2.41-.19*a)/1.76)*g((a+2)/10.2)*front
        f += .29*g((lower-1.12+.05*a)/.57)*front*g((a+1)/9.8)
    else:
        f += .24*g((roll-3.48-.089*a)/2.56)*g((a+2)/10.74)*front
        f += .113*g((lower-1.18+.075*a)/.69)*front*g((a+1)/9.8)
    if bridge:
        f += .19*g((roll+.1-.20*a)/.54)*front*g((a-5)/6.45)
        f += .174*g((roll-1.83-.10*a+.007*a*a)/.74)*front*g((a+.5)/8.45)
    else:
        f -= .65*g((a+10.14+.42*b)/4.79)*g((b-.79)/6.67)*front
        f += .097*g((roll-2.03-.10*a+.007*a*a)/1.13)*front*g((a+.5)/7.6)
    f -= .52*g((lower-6.82-.24*a)/3.2)*front*g((a-6.2)/8.67)
    f -= 1.25*g((a-12)/6.7)*g((b-3.8)/3.75)*ramp(y, 1, 6)
    if bridge:
        f += 1.15*g((a-14.4)/6.2)*g((b+.29)/1.6)*ramp(y, 1, 6)
        f += .23*g((a-14.1)/3.06)*g((b+.49+.25*(a-14.1))/.62)*ramp(y, 1, 6)
    else:
        f += .47*g((a-13.84)/4.69)*g((b+.29)/1.59)*ramp(y, 1, 6)
        f += .18*g((a-14.18)/3.48)*g((b+.46+.24*(a-14.1))/.67)*ramp(y, 1, 6)
    # Transport the opening outwards, rounding the wet line into the globe.
    opening = cut(gap+.12*(orbit-.4)*ramp(b, -2, 1), -y, 1)
    if not bridge:
        # Draw the end of the opening across the lateral return, where
        # an exposed strip of the deeper socket casts a dark wedge.
        opening += .46*g((a-12.98)/2.27)*ramp(orbit, 2.84, .48)
    void = join(orbit-.19, opening, .62)
    # The lacrimal lake is partially covered by a small medial cushion.
    if bridge:
        cushion = (np.sqrt(((a+11.86)/2.09)**2+((b+4.19)/1.17)**2+
                           ((orbit-.59)/.91)**2)-1)*1.3
    else:
        cushion = (np.sqrt(((a+10.98)/2.1)**2+((b+4.56)/.89)**2+
                           ((orbit-.61)/.82)**2)-1)*1.16
    void = cut(void, -cushion, .92)
    void = join(void, orbit-.185, .36)
    rounding = .79 if bridge else .78+.43*g((a+11.6)/3.45)*g((b+5.23)/2.85)
    return cut(f, -void, rounding)


def pinna(f, u, d, z):
    """Tilted shell. q increases towards the back, v towards the upper helix."""
    v = z-16.5
    q = (-d-92.7-.255*v)*.962
    p = u-66.3-.53*q-.092*v
    r = np.sqrt((q/(15.75+.079*v))**2+(v/27.4)**2)
    # Shell with a deep conchal bowl. Roll the outer lip back over the scapha.
    hollow = g((q+4)/8.9)*g((v+2)/11.1)
    lateral = .49 + 2.36*r**2 - 3.73*hollow - .67*g((v-12)/7.6)*g((q+3)/8)
    ear = cut(cut(p-lateral, -p-3.85, 2), 16*(r-1), 3.9)
    helix = np.hypot((r-.894)*(16+7*(v/27)**2), p-4.21+.84*ramp(v, -9, -23))-2.14-.42*g((v-18)/10)
    ear = join(ear, cut(helix, -q-v*.58-6, 3), 3.28)
    # Root both branches of the antihelix in the shell. Height is
    # measured along the tilted local normal. Unioning free tubes here
    # leaves a tunnel between the superior crus and the triangular fossa.
    stem = 7.02 - .037*(v+1.4)**2
    arc = np.hypot(q-stem, p-2.27)-2.36
    ear = join(ear, cut(arc, abs(v+2)-12, 4), 2.68)
    inferior = g((v-7.37+.53*(q-2))/3.16)*ramp(abs(q), 11.6, 6.35)
    superior = g((q-2.64-.46*(v-11.41))/2.91)*ramp(abs(v-12), 9, 4)
    cartilage = 3.42*inferior + 1.71*superior*(1-inferior)
    foot = cut(p-lateral-cartilage, -p-3.85, 2)
    ear = join(ear, cut(foot, 16*(r-1), 3.9), 1.77)

    def knob(cx, cy, cz, rx, ry, rz):
        return (np.sqrt(((p-cx)/rx)**2+((q-cy)/ry)**2+((v-cz)/rz)**2)-1)*min(rx, ry, rz)

    ear = join(ear, knob(-.75, -2.9, -19.45, 5.69, 10.18, 8.04), 3.71)
    ear = join(ear, knob(3, -10.6, -2, 4.3, 3.3, 5.1), 1.9)
    ear = join(ear, knob(3.51, -1.29, -11.42, 3.44, 4.73, 3.23), 3.17)
    ear = join(ear, knob(-4.2, -6.3, .2, 8.14, 8.7, 16), 4.51)
    f = join(f, ear, 4.71)
    f = cut(f, -knob(3.25, -3.36, -4.37, 5.34, 6.87, 6.46), 3.05)
    # Helical root crosses the concha. The tragus covers the auditory opening.
    root = np.hypot((v-2.29+.35*(q+5)), p-2.48)-1.37
    f = join(f, cut(root, abs(q+6.6)-5.41, 3), 2.31)
    f = join(f, knob(4.09, -9.93, -4.71, 2.89, 3.04, 3.67), 2.51)
    return cut(f, -knob(5.35, -6.94, -9.7, 3.87, 2.43, 3.06), 2.68)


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
        xx, dd = xs[i[0]], ds[i[1]]
        field = lids(f[i], xx, dd, z)
        if z < 32:
            # Preserve the old medial orbital field under A0.2, including
            # neighbouring rings used by the surface smoothing passes.
            stop = 11 + 7*ramp(z, 22, 10)
            region = (abs(xx) < stop+5).ravel()
            old = lids(f[i][region], xx[region], dd, z, bridge=True)
            weight = ramp(abs(xx[region]), stop+5, stop)*ramp(z, 32, 29.59)
            field[region] = mix(field[region], old, weight)
        f[i] = field
    if -18 < z < 50:
        i = np.ix_(abs(xs) > 46, (ds > -120) & (ds < -64))
        f[i] = pinna(f[i], np.abs(xs[i[0]]), ds[i[1]], z)
    return f
