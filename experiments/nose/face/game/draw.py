"""Orthographic diagnostic rasterizer. All axes, normals and lengths refer to the real 3D surface."""

from numba import njit
import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from common import unit, norm, art


def label(image, text, xy=(16, 12), size=21, fill="#F9F4EB", bold=False):
    f = ImageFont.truetype("C:/Windows/Fonts/" + ("arialbd" if bold else "arial") + ".ttf", size)
    ImageDraw.Draw(image).text(xy, text, font=f, fill=fill)


def sheet(path, title, notes, items, cols, w, h):
    rows = (len(items) + cols - 1) // cols
    out = Image.new("RGB", (cols * (w + 12) + 36, 122 + (h + 56) * rows), (25, 32, 38))
    label(out, title, (24, 16), 32, bold=True)
    label(out, notes, (24, 63), 19, "#9AD4CA")
    for j, (name, im) in enumerate(items):
        if not isinstance(im, Image.Image):
            im = Image.open(im).convert("RGB")
        x = 24 + (j % cols) * (w + 12)
        y = 105 + (j // cols) * (h + 56)
        im = im.copy()
        im.thumbnail((w, h), Image.Resampling.LANCZOS)
        out.paste(im, (x + (w - im.width) // 2, y + (h - im.height) // 2))
        label(out, name, (x + 3, y + h + 9), 18)
    out.save(art / (path + ".jpg"), quality=95, subsampling=0)


@njit(cache=True)
def raster(p, t, W, H):
    order = np.full((H, W), -1, np.int32)
    weights = np.zeros((H, W, 3), np.float32)
    depth = np.full((H, W), -1e4, np.float32)
    for j in range(len(t)):
        a, b, c = t[j]
        x, y, z = p[a]
        u, w, h = p[b, 0] - x, p[b, 1] - y, p[b, 2] - z
        r, s, d = p[c, 0] - x, p[c, 1] - y, p[c, 2] - z
        det = u * s - r * w
        if det >= -1e-10:
            continue
        for row in range(max(0, int(np.ceil(y + min(0.0, w, s)))), min(H, int(y + max(0.0, w, s)) + 1)):
            for col in range(max(0, int(np.ceil(x + min(0.0, u, r)))), min(W, int(x + max(0.0, u, r)) + 1)):
                l = ((col - x) * s - (row - y) * r) / det
                m = ((row - y) * u - (col - x) * w) / det
                k = z + h * l + d * m
                if min(l, m, 1.0 - l - m) >= -1e-7 and k > depth[row, col]:
                    order[row, col] = j
                    weights[row, col] = 1 - l - m, l, m
                    depth[row, col] = k
    return order, weights


class View:
    def __init__(self, v, t, center, axis, width, shape):
        self.w, self.h = shape
        self.t = t
        right = unit(np.cross([0, 0, 1.0], axis))
        axis = unit(axis)
        self.basis = np.stack([right, np.cross(right, axis), axis]).T
        self.center = center
        self.scale = self.w / width
        self.pos = self.project(v)
        self.face, w = raster(self.pos, t, self.w, self.h)
        self.inside = self.face >= 0
        self.idx = self.face[self.inside]
        self.weights = w[self.inside]

    def project(self, v):
        return (v - self.center) @ self.basis * [self.scale, self.scale, 1] + [
            self.w / 2 - 0.5,
            self.h / 2 - 0.5,
            0,
        ]

    def sample(self, val, corner=False):
        a = val[self.idx] if corner else val[self.t[self.idx]]
        return np.einsum("ijk,ij->ik", a, self.weights)

    def image(self, rgb):
        out = np.zeros((self.h, self.w, 3), np.uint8)
        out[:] = [35, 43, 50]
        out[self.inside] = np.clip(rgb, 0, 255).astype("uint8")
        return Image.fromarray(out)

    def gray(self, n):
        n = unit(self.sample(n, n.ndim == 3)) @ self.basis
        diffuse = np.maximum(n @ unit(np.array([-0.62, -0.48, 0.65])), 0)
        spec = np.maximum(n @ unit(np.array([-0.33, -0.28, 0.9])), 0) ** 42
        return (62 + 135 * diffuse + 44 * spec + 25 * n[:, 2])[:, None] * np.array([1.0, 0.98, 0.96])

    def wire(self, rgb, thin=0.64):
        a, b, c = self.pos[self.t[self.idx].T, :2]
        x, y = b - a, c - a
        twice = np.abs(x[:, 0] * y[:, 1] - x[:, 1] * y[:, 0])
        distance = twice * np.min(self.weights / np.stack([norm(c - b), norm(y), norm(x)], 1).clip(1e-7), 1)
        return rgb * (1 - 0.82 * np.clip(thin + 0.48 - distance, 0, 1))[:, None]


def heat(values, a, b):
    arr = np.uint8(np.clip((values - a) / (b - a), 0, 1) * 255)
    return cv2.applyColorMap(arr, cv2.COLORMAP_TURBO).reshape(-1, 3)[:, ::-1]
