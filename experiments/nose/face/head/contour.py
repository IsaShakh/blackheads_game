"""Anatomical displacements in the A0.2 reference frame, in mm."""
import numpy as np
from forms import ramp, g, orbital_shift


def proportions(vertices):
    x, y, z = vertices.T
    u, side = np.abs(x), np.sign(x)
    # From the mental pad towards the ramus. The lateral border runs up
    # and back, the medial submental plane rises sooner towards the hyoid.
    angle = ramp(u, 21, 47)*ramp(y, 10, 52)*ramp(y, 103, 70)
    masseter = angle*g((z+31-.25*(y-62))/22)
    dz = -2.35*masseter
    dx = .82*masseter - 1.27*ramp(u, 32, 57)*g((z+14)/18)
    dy = 1.78*masseter
    line = z+65-.46*y
    span = ramp(y, 1, 23)*ramp(y, 94, 63)*ramp(u, 12, 39)
    dx += span*(.37*g((line-5)/10)-.98*g((line+6)/10))
    dx += 1.21*g((u-31)/13)*g((z+55)/10)*g((y-24)/19)
    dz -= span*.41*g(line/10)
    dz += 2.12*g((y-32)/19)*g((z+66)/13)*g(u/20)*ramp(y, 5, 23)
    # Advance the centre of the chin a little, preserve the short hollow.
    dy += (1.22*g((z+46)/6.7)-1.05*g((z+55)/9))*ramp(z, -34, -42)*g((x/16)**2)*ramp(y, 19, 0)
    dy -= 1.27*g((u-24)/13)*g((z+47)/13)*ramp(y, 42, 13)
    # Keep the cheekbone high without a ledge over the masseter.
    dx += .74*ramp(u, 43, 61)*g((z-13)/20)
    dx += 1.32*ramp(u, 42, 57)*g((z-7)/19)*g((y-23)/20)
    dx += .51*g((u-55)/15)*g((z+5)/21)*g((y-32)/16)
    dx += (1.08*g((z+41)/14)-.81*g((z+12)/11)+.28*g((z+23)/10))*ramp(u, 31, 51)*g((y-52)/33)
    dx += .9*g((u-34)/12)*g((z+51)/14)*g((y-25)/18)
    dx += .29*g((z+44)/8.3)*ramp(u, 25, 45)*g((y-49)/27)
    # Nuchal attachment and two oblique sternomastoid ridges. Ease the
    # lateral contour under the ear instead of making a horizontal shelf.
    neck = ramp(z, -27, -72)*ramp(y, 24, 57)
    dx += neck*ramp(u, 0, 41)*(6.18+17.85*ramp(z, -68, -130))
    dy += 10.28*ramp(z, -21, -86)*ramp(y, 8, 52)
    dy += ramp(y, 83, 124)*(2.2*ramp(z, 8, -49)+9.53*g((z+24)/34))
    band = g((u-38-.30*(z+62))/8.4)*g((y-70-.45*(z+62))/21)*g((z+62)/49)
    dx += 1.14*band
    dy -= 1.17*band
    # Broad parietals, a flatter vertex behind the ear line and a longer
    # frontal slope. The occipital bulge is below the parietal eminences.
    vault = ramp(z, 49, 126)
    dz += vault*(6.78 + 2.28*np.tanh((y-79)/32)-2.46*g((y-78)/29))
    dx += ramp(u, 0, 58)*(1.57*ramp(z, 32, 88)+1.62*g((z-99)/23))
    dx += 2.13*g((y-109)/32)*g((z-85)/28)*ramp(u, 24, 64)
    dx -= 1.41*g((y-45)/26)*g((z-55)/26)*ramp(u, 41, 65)
    dy -= 1.85*g((z-94)/31)*ramp(z, 56, 88)*ramp(y, 42, 5)
    dy += (3.3+4.9*g((z-26)/31))*ramp(y, 89, 157)*ramp(z, -40, 25)
    dy += 3.2*vault*ramp(y, 17, 114)
    # Seat the pinna close to the mastoid without pulling on the temple.
    ear = ramp(u, 54, 72)*ramp(abs(y-96), 49, 21)*ramp(abs(z-16), 52, 27)
    dz -= 1.98*ear
    dx += (1.71-.049*(y-92)-.011*(z-10))*ear
    dy -= (.041*(z-16)+1.52)*ear
    safe = 1-ramp(u, 60, 45)*ramp(z, 67, 49)*ramp(y, 51, 30)*ramp(z, -29, -13)
    x += side*dx*safe
    y += dy*safe
    z += dz*safe
    # Return the paranasal plane behind the alar rim, retaining a broad
    # cushion below each orbit. No effect at the nose or the sockets.
    y += 1.91*ramp(u, 18.6, 28.9)*g((u-26)/16)*g((z+1)/14)*ramp(z, 22, 8)*ramp(y, 20, 7)
    y -= orbital_shift(x, y, z)
    profile(vertices)


def profile(vertices):
    """Shape soft tissues in sagittal sections. Coordinates remain in mm."""
    x, y, z = vertices.T
    u = np.abs(x)
    front = ramp(y, 32, 8)
    # The medial cheek turns behind the fixed alar rim. Diffuse the return
    # across the malar fat pad, stopping below the floor of the socket.
    cheek = ramp(u, 18.8, 35)*g((u-29)/16.5)
    dy = 1.05*front*cheek*g((z-1)/16)*ramp(z, 21, 10)
    dy += .68*ramp(u, 18.4, 24.7)*g((u-24)/10.2)*g((z+4)/9)*front
    dy -= .87*front*g((u-35)/13)*g((z-16)/8)*ramp(u, 19, 26)*ramp(z, 21, 14)
    # Let the lateral cheek turn away from the muzzle.
    dy += 1.94*g((u-46)/12)*g((z-3)/22)*ramp(y, 43, 13)*ramp(u, 31, 44)*ramp(z, 22, 12)
    # Raise the philtral columns, roll the upper lip forward and keep
    # the lower vermilion a little behind it. Preserve the columella.
    upper = 3.02*g((z+16.83)/6.23)*ramp(z, -11.18, -17.32)
    upper += 1.64*g((z+14.42)/3.66)*g(u/8.4)
    lower = 1.34*g((z+27.1)/5.1)+1.62*g((z+33.5)/5.22)
    chin = 2.07*g((z+51.1)/8.58)-.13*g((z+43)/4.3)
    dy += front*ramp(z, -11.2, -14)*((lower-upper)*g(u/12.9)+chin*g((u/16.8)**2))
    # Separate the suprahyoid plane from the rising front of the throat.
    throat = ramp(y, 13, 36)*ramp(y, 75, 52)*ramp(z, -44, -62)
    dy += throat*((3.45*g((z+65.5)/4.16)+1.53+.64*ramp(z, -82, -96))*g(u/27))
    dz = 1.13*g((y-32)/10.7)*g((z+67)/9)*g(u/19)*ramp(y, 12, 27)
    # Blend the underside of the mental pad into the ascending border.
    dz += 1.05*g((u-21.1)/7.6)*g((y-10)/18)*g((z+62)/6.5)
    x -= np.sign(x)*.25*g((z+34)/10)*g((y-45)/28)*ramp(u, 39, 51)
    # Tilt the helix, keeping its lobe anchored to the mandible.
    ear = ramp(u, 53, 68)*ramp(abs(y-94), 41, 22)*ramp(abs(z-16), 42, 29)
    dy += ear*(3.46-5.77*ramp(y, 85, 109)+1.86*ramp(z, 6, 33))
    dy -= ear*(2.26*g((y-92)/11.1)*ramp(z, 17, 34)+1.62*g((z+6)/10))
    dz -= ear*(2.33*ramp(z, 8, 39)+.56*ramp(z, 5, -12))
    y += dy
    z += dz
