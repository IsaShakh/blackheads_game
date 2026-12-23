"""Broad anatomical displacements in the A0.2 reference frame, in mm."""
import numpy as np
from forms import ramp, g


def proportions(vertices):
    x, y, z = vertices.T
    u = np.abs(x)
    side = np.sign(x)
    # No support in the nasal or orbital patch. The angle of the mandible
    # sits behind the cheek pad, the chin stays narrow at the midline.
    angle = ramp(u, 22, 46)*ramp(y, 9, 52)*ramp(y, 99, 69)
    masseter = angle*g((z+35)/18.6)
    dz = -2.81*masseter
    dx = .97*masseter - 1.15*ramp(u, 33, 56)*g((z+13)/12)
    dx += .38*ramp(u, 18, 40)*g((z+46)/13.6)*g((y-35)/17)
    dy = 1.45*masseter
    # Turn the side plane underneath the mandibular body. The transition
    # runs upward to the gonial angle and fades out well before the ear.
    line = z+65.2-.483*y
    span = ramp(y, 3, 26)*ramp(y, 91, 62)*ramp(u, 13, 37)
    dx += span*(.54*g((line-5)/8.6)-1.96*g((line+5.8)/7.9))
    dz -= span*.54*g(line/9)
    # Short labiomental depression and a rounded edge below it.
    dy += 1.83*g((z+47)/7.8)*ramp(z, -34, -42)*g((x/16)**2)*ramp(y, 17, 0)
    # Give the neck space below and behind the mandible. Widen smoothly
    # into the sternomastoid and the trapezius at the base.
    neck = ramp(z, -30, -64)*ramp(y, 24, 57)
    dx += neck*ramp(u, 0, 41)*(6.56+15.2*ramp(z, -70, -124))
    dy += 10.96*ramp(z, -18, -81)*ramp(y, 12, 49) + 1.64*ramp(y, 90, 124)*ramp(z, 9, -42)
    dy += 11.13*g((z+21)/24)*ramp(y, 82, 124)
    # The upper vault is rounder and taller, the frontal plane fuller at
    # the hairline. Keep the brow and the outer corners of the eyes fixed.
    vault = ramp(z, 42, 124)
    dz += 10.35*vault
    dx += ramp(u, 0, 58)*(3.17*ramp(z, 30, 94) + 1.13*g((z-98)/26))
    dx += .93*ramp(u, 42, 61)*g((z-19)/15.4)
    dy -= 1.5*g((z-96)/23)*ramp(z, 55, 88)*ramp(y, 41, 5)
    dy += (6.2 + 3.74*g((z-10)/25))*ramp(y, 91, 157)*ramp(z, -34, 20)
    # Lower the pinna with its attachment and decrease its backward lean.
    ear = ramp(u, 53, 72)*ramp(abs(y-95), 37, 19)*ramp(abs(z-16), 40, 27)
    dz -= 2.16*ear
    dx += 3.08*ear
    dy -= (.062*(z-16)+2.35)*ear
    # Bring the far cheek up to the silhouette beneath the outer canthus.
    dx += 1.18*ramp(u, 42, 55)*g((z-9)/15.4)*g((y-23)/17)
    # Lock the nose, sockets and eyelid margins including the clearance
    # to the two separate globes.
    safe = 1-ramp(u, 60, 45)*ramp(z, 67, 49)*ramp(y, 51, 30)*ramp(z, -29, -13)
    x += side*dx*safe
    y += dy*safe
    z += dz*safe
