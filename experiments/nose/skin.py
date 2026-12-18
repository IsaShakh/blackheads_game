"""Blender look development for the clean skin on the game mesh."""
import bpy


def skin_material(material, folder):
    tree = material.node_tree
    tree.nodes.clear()

    def node(kind, x, y, label=""):
        n = tree.nodes.new("ShaderNode" + kind)
        n.location = x, y
        n.label = label
        return n

    def link(socket, dest, name):
        tree.links.new(socket, dest.inputs[name])

    def texture(name, x, y):
        tex = node("TexImage", x, y, name)
        tex.image = bpy.data.images.load(str(folder / (name + ".png")))
        tex.image.colorspace_settings.name = "sRGB" if name == "Albedo" else "Non-Color"
        return tex

    def scaled(source, factor, bias, x, y, label):
        n = node("Math", x, y, label)
        n.operation = "MULTIPLY_ADD"
        link(source, n, 0)
        n.inputs[1].default_value = factor
        n.inputs[2].default_value = bias
        return n.outputs[0]

    base = texture("Albedo", -1100, 980)
    surface = node("SeparateColor", -780, 600, "AO / Roughness / Curvature")
    link(texture("Surface", -1100, 600).outputs[0], surface, 0)
    zones = node("SeparateColor", -780, 180, "Allowed / Softness / Oil")
    link(texture("Zones", -1100, 180).outputs[0], zones, 0)
    normal = node("NormalMap", -770, -220, "Sculpt · OpenGL")
    normal.uv_map = "Surface"
    link(texture("Normal", -1100, -220).outputs[0], normal, "Color")

    # The same per-corner UVs drive the baked maps and the repeating fine relief.
    coords = node("UVMap", -1530, -660)
    coords.uv_map = "Surface"
    tile = node("VectorMath", -1320, -660, "Fine skin · 12 repeats")
    tile.operation = "SCALE"
    tile.inputs["Scale"].default_value = 12
    link(coords.outputs[0], tile, 0)
    micro = texture("MicroHeight", -1100, -660)
    link(tile.outputs[0], micro, "Vector")
    bump = node("Bump", -260, -200, "Background pores")
    bump.inputs["Strength"].default_value = .86
    link(scaled(zones.outputs[2], .054, .035, -530, -40, "Relief (mm)"), bump, "Distance")
    link(micro.outputs[0], bump, "Height")
    link(normal.outputs[0], bump, "Normal")

    bsdf = node("BsdfPrincipled", 90, 660, "Clean skin")
    bsdf.subsurface_method = "BURLEY"
    bsdf.inputs["Subsurface Weight"].default_value = .34
    bsdf.inputs["Subsurface Radius"].default_value = (1, .41, .23)
    bsdf.inputs["Subsurface Scale"].default_value = 1.1
    bsdf.inputs["IOR"].default_value = 1.40
    bsdf.inputs["Coat Roughness"].default_value = .22
    link(base.outputs[0], bsdf, "Base Color")
    link(surface.outputs[1], bsdf, "Roughness")
    link(scaled(zones.outputs[2], .15, .012, -300, 360, "Oil film"), bsdf, "Coat Weight")
    link(bump.outputs[0], bsdf, "Normal")
    link(bump.outputs[0], bsdf, "Coat Normal")
    link(bsdf.outputs[0], node("OutputMaterial", 440, 660), "Surface")
