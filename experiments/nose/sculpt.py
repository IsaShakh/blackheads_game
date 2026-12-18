"""Parametric nasal study in millimetres. Positive d points out of the face."""
import numpy as np


def join(a, b, k):
    return np.minimum(a, b) - np.maximum(0, k - np.abs(a-b))**2 * (.25 / k)


def g(x):
    return np.exp(-x*x)


def anatomy(x, d, z, masks=False):
    # Slight drift of the nasal axis and the alar bases.
    u = x + .55*g((z-12)/13) - .42*g(z/5)
    v = np.abs(u)
    h = z + .021*x
    t = d - .015*x

    # Infraorbital concavity, cheek, premaxilla and paired philtral pillars.
    # Round off the far cheek behind the cheekbone, outside the review crop.
    cheek = 1.8 - .0028*x*x - .019*np.maximum(0, v-42)**2
    cheek += 4.9*g((v-31)/19)*g((h-5)/18)
    cheek += 3.1*g((v-46)/17)*g((h-13)/14)
    cheek -= 6.1*g((v-26)/14)*g((h-27)/8.5)
    cheek += 2.8*g((v-13)/12)*g((h-39)/9)
    cheek += 4.3*g((h+22)/12)*g(u/20)
    cheek += 1.1*g((v-3.1+.12*(h+12))/1.85)*g((h+18)/7)
    cheek -= .73*g(u/2.5)*g((h+18)/6)
    fold = v - 18 + .59*(h+8) + .008*(h+8)**2
    cheek -= .5*g(fold/2.1)*g((h+10)/9)
    cheek += 1.05*g((fold-5)/5.5)*g((h+10)/14)
    cheek += .8*g((v-6)/7)*g((h+23-.45*g(u/2))/1.55)
    # The nostril floor rises from the cheek, continuous with the upper lip.
    cheek += 2.45*g((v-9)/6.5)*g((h+9.4)/4.2)
    field = t-cheek

    # Vault and sidewalls. Elliptical sections with a round lower end.
    top = 19 - .36*h + 1.3*g((h-16)/7) + .011*np.maximum(0,h-27)**2
    width = 9.5 - 2.45*g((h-21)/12) + 1.2*g((h-5)/6)
    mid = top*.46
    vault = (np.sqrt((u/width)**2 + ((t-mid)/(top-mid))**2
                     + (np.minimum(0, h-4)/8.5)**2) - 1)*8
    field = join(field, vault, 8.3)

    # Lobule and paired lower lateral cartilages.
    tip = (np.sqrt((u/9.4)**2 + ((t-14.5)/8.4)**2 + ((h-1.6)/7.6)**2)-1)*8.4
    tip += .19*g(u/1.7)*g(h/3)
    tip -= .41*g((v-3.1)/2.4)*g((h-.2)/3.3)
    field = join(field, tip, 4.4)

    # Columella sweeps back under the tip toward the upper lip.
    col = (np.sqrt((u/3.15)**2 + ((t-10.0)/9.6)**2
                   + ((h+6.6-.21*(t-11))/3.6)**2)-1)*3.9
    field = join(field, col, 3.65)

    # Alar arc, turning posterolaterally and narrowing at the sill.
    a = v-10.9
    b = t-8.3
    # Lift the outer rim at the opening while retaining the foot of the wing.
    rim = 2.15*g((v-10)/5.5)*g((t-13)/5)*g((h+6)/5.5)
    c = h+2.4 - rim
    ala = (np.sqrt(((.899*a+.438*b)/6.1)**2 + ((.899*b-.438*a)/8.45)**2
                   + (c/6.25)**2)-1)*6.8
    field = join(field, ala, 1.45 + 1.5*g((v-6)/5))

    # Oblique, slightly arched vestibules. The lumen narrows inside the nose.
    s = .65*(v-8.32) - .76*(t-10.4)
    q = .76*(v-8.32) + .65*(t-10.4)
    depth = h+8 + .46*q
    cross = q + .32*(h+8) + .037*s*s
    radius = 3.4*(1+.035*s) - .45*g((s+1.4)/2.5)*g((h+6)/3)
    hole = (np.sqrt((s/6.32)**2 + (cross/radius)**2
                    + (np.maximum(depth, 0)/11.5)**2
                    + (np.maximum(-h-5.9, 0)/3.9)**2) - 1)*3.7
    if masks:
        lumen = np.clip((depth-1)/5,0,1)*np.clip(1-np.maximum(0,hole)/1.8,0,1)
        oil = np.clip(.19 + .78*g((v-7)/11)*g((h-1)/14) + .33*g(u/8)*g((h-17)/12)
                      + .22*g((v-14)/6)*g((h+2)/7),0,1)
        blush = .50*g(v/14)*g((h+1)/7) + .53*g((v-16)/4)*g((h+2)/6)
        blush += .42*g((v-29)/13)*g((h-1)/14)
        return lumen, oil, blush
    return -join(-field, hole, 1.65)


def axis(step, tight, extent, outer_step):
    """Sparse outer sampling for the cheek without a seam in the mesh."""
    a = np.arange(0, tight+step, step)
    while a[-1] < extent:
        a = np.append(a, a[-1]+min(outer_step, step + (a[-1]-tight)*.06))
    return np.r_[-a[:0:-1], a].astype('f')


def surface(step=.18, outer_step=.85, extent=(86, 45, 72)):
    """Surface nets with quads wound toward positive field values."""
    axes = [axis(step, tight, limit, outer_step)
            for tight, limit in zip((20, 23, 12), extent)]
    axes[1] = axes[1][axes[1] < 28]
    # Only cells near the surface need vertices.
    x,d,z = axes
    vol = np.empty((len(x),len(d),len(z)), 'f')
    for i, h in enumerate(z):
        vol[:,:,i] = anatomy(x[:,None], d[None,:], h)
    inside = vol < 0
    crossings, cells = [], []
    shape = np.array(vol.shape)
    strides = np.array([shape[1]*shape[2],shape[2],1])
    for n in range(3):
        ii = (n+1)%3
        jj = (n+2)%3
        ind = np.array(np.nonzero(np.diff(inside,axis=n))).T
        keep = np.logical_and(ind>0, ind<shape-1)
        ind = ind[keep[:,ii] & keep[:,jj]]
        idx = ind @ strides
        v0, v1 = vol.ravel()[idx], vol.ravel()[idx+strides[n]]
        pos = np.stack([a[ind[:,k]] for k,a in enumerate(axes)], axis=1)
        pos[:,n] += (axes[n][ind[:,n]+1]-pos[:,n]) * (v0/(v0-v1))
        crossings.append(pos)
        quad = idx[:,None] - [0,strides[ii],strides[ii]+strides[jj],strides[jj]]
        # Flipping d -> -y later changes handedness.
        rev = v0 < 0
        quad[rev] = quad[rev,::-1]
        cells.append(quad)
    _, inv = np.unique(np.concatenate(cells), return_inverse=True)
    faces = inv.reshape(-1,4).astype('i')
    ids = faces.ravel()
    samples = np.concatenate(crossings)
    count = np.bincount(ids)
    verts = np.stack([np.bincount(ids, np.repeat(v,4))/count for v in samples.T],axis=1)
    # Average the one-ring neighbours to soften the grid pattern.
    nei = np.roll(faces,1,axis=1).ravel()
    for _ in range(6):
        avg = np.stack([np.bincount(ids,v[nei])/count for v in verts.T],axis=1)
        verts += (avg-verts)*.6
    verts[:,1] *= -1
    return verts, faces
