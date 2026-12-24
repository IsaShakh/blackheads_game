"""Blender module for the working mesh and its exact tangent frame."""

from pathlib import Path
import bpy
import numpy as np

root = Path(__file__).resolve().parent
cache = root / "cache"


def build(name, v, t, uv=None):
    m = bpy.data.meshes.new(name)
    m.vertices.add(len(v))
    m.vertices.foreach_set("co", np.ascontiguousarray(v, "f").ravel())
    m.loops.add(t.size)
    m.loops.foreach_set("vertex_index", np.ascontiguousarray(t, "i").ravel())
    m.polygons.add(len(t))
    m.polygons.foreach_set("loop_start", np.arange(0, t.size, 3, dtype="i"))
    m.update(calc_edges=True)
    if uv is not None:
        layer = m.uv_layers.new(name="Surface")
        layer.uv.foreach_set("vector", np.ascontiguousarray(uv, "f").ravel())
        m.shade_smooth()
        m.update()
        assert not m.validate()
    return m


def array(seq, key, dim, dtype="f"):
    a = np.empty((len(seq), dim), dtype)
    seq.foreach_get(key, a.ravel())
    return a


def buffers(m):
    m.calc_tangents(uvmap="Surface")
    return dict(
        v=array(m.vertices, "co", 3),
        t=array(m.loops, "vertex_index", 1, "i").reshape(-1, 3),
        uv=array(m.uv_layers.active.uv, "vector", 2).reshape(-1, 3, 2),
        n=array(m.corner_normals, "vector", 3).reshape(-1, 3, 3),
        tangent=array(m.loops, "tangent", 3).reshape(-1, 3, 3),
        sign=array(m.loops, "bitangent_sign", 1).reshape(-1, 3),
    )


def surface():
    with np.load(cache / "atlas.npz") as data:
        return build("Face02", data["v"], data["t"], data["uv"])


if __name__ == "__main__":
    m = surface()
    a = buffers(m)
    assert a["sign"].min() == 1 and np.linalg.norm(a["tangent"], axis=2).min() > 0.99
    np.savez(cache / "mesh.npz", **a)
    print("MikkTSpace OK", len(m.vertices))
