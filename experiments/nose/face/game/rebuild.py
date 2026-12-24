"""Independent scene build from the approved portrait and the second measured topology."""

from pathlib import Path
import sys
import json
import hashlib
import bpy
import numpy as np

root = Path(__file__).resolve().parent
sys.path.insert(0, str(root))
sys.dont_write_bytecode = True
from export import cache, generate, digest
from studio import create


def payload():
    head = bpy.data.scenes.get("Scene")
    if not head or not head.objects.get("Head"):
        head = next(s for s in bpy.data.scenes if s.objects.get("Head"))
    o = head.objects["Head"]
    tree = o.active_material.node_tree

    def value(sock):
        if sock.is_linked or not hasattr(sock, "default_value"):
            return None
        a = sock.default_value
        return list(a) if hasattr(a, "__len__") and not isinstance(a, str) else a

    nodes = sorted(
        (
            n.name,
            n.type,
            getattr(n, "operation", None),
            getattr(n, "interpolation", None),
            (n.image.name, n.image.colorspace_settings.name, n.image.alpha_mode)
            if n.type == "TEX_IMAGE"
            else None,
            [value(i) for i in n.inputs],
        )
        for n in tree.nodes
    )
    links = sorted(
        (x.from_node.name, x.from_socket.identifier, x.to_node.name, x.to_socket.identifier)
        for x in tree.links
    )
    return hashlib.sha256(json.dumps([nodes, links]).encode()).hexdigest()


def check():
    folder = cache / "rebuilt"
    folder.mkdir(exist_ok=True)
    file = folder / "copy.blend"
    a = generate(cache / "reference")
    graph = payload()
    create(file)
    b = generate(folder, file)
    assert graph == payload()
    second = np.load(cache / "second.npz")
    for key in ("v", "t"):
        assert np.array_equal(b[key], second[key])
    for key, buffer in a.items():
        assert np.array_equal(buffer, b[key]), key
    for name in ("Face02.fbx", "Anchors.json"):
        assert digest(folder / name) == digest(cache / "reference" / name) == digest(root / "export" / name)
    data = dict(
        shader=graph,
        buffers={k: hashlib.sha256(v.tobytes()).hexdigest() for k, v in a.items()},
        fbx=digest(folder / "Face02.fbx"),
        anchors=digest(folder / "Anchors.json"),
    )
    (root / "reports/rebuild.json").write_text(json.dumps(data, indent=2) + "\n")
    print("RESULT PASS rebuilt scene", graph)


if __name__ == "__main__":
    check()
