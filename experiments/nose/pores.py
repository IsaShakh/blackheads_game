"""Three local Blender previews. Distances are mm, anchor +Z follows the skin normal."""
from math import cos, exp, sin, tau

import bpy
from mathutils import Vector
from mathutils.geometry import barycentric_transform

# Pore ID, frontal (x, z), radius and depth. The last two are art parameters.
PORES = {
    "Bridge": (1, 0, 16, .36, 1.65),
    "Tip": (2, 0, 1, .45, 1.95),
    "Wing": (3, 12, 0, .51, 2.15),
}


def drive(owner, field, controls, name, expression):
    # Simple expressions only, so opening the file never requires Auto Run Python.
    driver = owner.driver_add(field).driver
    var = driver.variables.new()
    var.name = "p"
    var.type = "SINGLE_PROP"
    var.targets[0].id = controls
    var.targets[0].data_path = f'["{name}"]'
    driver.expression = expression


def anchor_on_skin(collection, skin, name, identifier, x, z):
    hit, p, _, index = skin.ray_cast((x, -50, z), (0, 1, 0))
    if not hit:
        raise ValueError(f"{name} missed the nose")
    vertices = [skin.data.vertices[i] for i in skin.data.polygons[index].vertices]
    normal = barycentric_transform(p, *(v.co for v in vertices),
                                   *(v.normal for v in vertices)).normalized()
    anchor = bpy.data.objects.new(name, None)
    collection.objects.link(anchor)
    anchor.empty_display_size = .8
    anchor.location = p
    anchor.rotation_euler = normal.to_track_quat("Z", "Y").to_euler()
    anchor["pore_id"] = identifier
    return anchor, normal


# Reveal the walls as the tapered root emerges. The root must clear the lip
# along the normal before the extracted plug can travel sideways.
OPEN = "smoothstep(.36,.68,p)"
LIFT = "smoothstep(.735,.785,p)"
RELEASE = "smoothstep(.76,.82,p)"
SETTLE = "smoothstep(.85,1,p)"


def pressure(skin, anchor, normal, controls, radius):
    # Keep the central triangle stationary during initial pressure.
    key = skin.shape_key_add(name=anchor.name, from_mix=False)
    hollow = skin.shape_key_add(name="Hollow." + anchor.name, from_mix=False)
    for vertex in skin.data.vertices:
        delta = vertex.co - anchor.location
        if delta.length >= 4 or vertex.normal.dot(normal) < .7:
            continue
        r = (delta - normal * delta.dot(normal)).length
        falloff = min(1., max(0., (r-.85)/.65), (4-r)/.65)
        depth = .32 * exp(-((r-2.12)/.91)**2) * falloff
        key.data[vertex.index].co = vertex.co - depth * vertex.normal
        if delta.length < 1.9:
            depth = .33 * radius * exp(-(r/(.34 + .8*radius))**2)
            hollow.data[vertex.index].co = vertex.co - depth * vertex.normal
    drive(key, "value", controls, anchor.name, "smoothstep(0,.5,p)*(1-smoothstep(.66,.83,p))")
    drive(hollow, "value", controls, anchor.name, f"{OPEN}*(1-.76*{SETTLE})")


def cavity(skin, anchor, normal, controls, radius, length):
    """Temporarily refine a small patch and push a tapered pocket into it."""
    name = anchor.name
    group = bpy.data.node_groups.new("Cavity." + name, "GeometryNodeTree")
    group.interface.new_socket(name="Mesh", in_out="INPUT", socket_type="NodeSocketGeometry")
    group.interface.new_socket(name="Mesh", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    mod = skin.modifiers.new(group.name, "NODES")
    mod.node_group = group
    for field in ("show_render", "show_viewport"):
        drive(mod, field, controls, name, ".36 < p < 1")

    def node(kind, x, y, operation=None):
        n = group.nodes.new(kind)
        n.location = x, y
        if operation:
            n.operation = operation
        return n

    link = group.links.new
    source = node("NodeGroupInput", -1510, 490)
    normals = node("GeometryNodeInputNormal", -1510, 310)
    capture = node("GeometryNodeCaptureAttribute", -1250, 490)
    capture.domain = "POINT"
    capture.capture_items.new("VECTOR", "Original")
    link(source.outputs[0], capture.inputs["Geometry"])
    link(normals.outputs[0], capture.inputs["Original"])
    split = node("GeometryNodeSeparateGeometry", -780, 340)
    split.domain = "FACE"
    link(capture.outputs["Geometry"], split.inputs["Geometry"])
    pos = node("GeometryNodeInputPosition", -1490, 0)
    local = node("ShaderNodeVectorMath", -1270, 0, "SUBTRACT")
    link(pos.outputs[0], local.inputs[0])
    local.inputs[1].default_value = anchor.location
    distance = node("ShaderNodeVectorMath", -1060, 70, "LENGTH")
    link(local.outputs[0], distance.inputs[0])
    near = node("ShaderNodeMath", -850, 70, "LESS_THAN")
    link(distance.outputs["Value"], near.inputs[0])
    near.inputs[1].default_value = 1.35
    link(near.outputs[0], split.inputs["Selection"])
    refine = node("GeometryNodeSubdivideMesh", -480, 340)
    link(split.outputs["Selection"], refine.inputs["Mesh"])
    refine.inputs["Level"].default_value = 5

    # Project onto the tangent plane. Fit the stem at 18%, 50% and 80% of
    # its length, rounding the transition between the inner wall and the lip.
    align = node("ShaderNodeVectorRotate", -1060, -180)
    align.rotation_type = "EULER_XYZ"
    align.invert = True
    link(local.outputs[0], align.inputs["Vector"])
    align.inputs["Rotation"].default_value = anchor.rotation_euler
    ellipse = node("ShaderNodeVectorMath", -850, -180, "MULTIPLY")
    link(align.outputs[0], ellipse.inputs[0])
    ellipse.inputs[1].default_value = (1, 1/.91, 0)
    radial = node("ShaderNodeVectorMath", -640, -180, "LENGTH")
    link(ellipse.outputs[0], radial.inputs[0])
    # Echo the slight three-lobed asymmetry of the cap at the entrance.
    xy = node("ShaderNodeSeparateXYZ", -660, -740)
    link(ellipse.outputs[0], xy.inputs[0])
    angle = node("ShaderNodeMath", -440, -740, "ARCTAN2")
    link(xy.outputs["Y"], angle.inputs[0])
    link(xy.outputs["X"], angle.inputs[1])
    phase = node("ShaderNodeMath", -220, -740, "MULTIPLY_ADD")
    phase.inputs[1].default_value = 3.
    phase.inputs[2].default_value = anchor["pore_id"] * 2.3
    link(angle.outputs[0], phase.inputs[0])
    wave = node("ShaderNodeMath", 0, -740, "SINE")
    link(phase.outputs[0], wave.inputs[0])
    width = node("ShaderNodeMath", 220, -740, "MULTIPLY_ADD")
    link(wave.outputs[0], width.inputs[0])
    width.inputs[1].default_value = .038
    width.inputs[2].default_value = 1.
    size = node("ShaderNodeMath", -390, -180, "DIVIDE")
    link(radial.outputs["Value"], size.inputs[0])
    drive(size.inputs[1], "default_value", controls, name, f"{radius*.965}*(1-.52*{SETTLE})")
    organic = node("ShaderNodeMath", 455, -180, "DIVIDE")
    link(size.outputs[0], organic.inputs[0])
    link(width.outputs[0], organic.inputs[1])
    # Normalised radius -> depth below the lip. Horizontal extension keeps
    # the surrounding skin at zero and the rounded root follows the plug.
    profile = node("ShaderNodeFloatCurve", 820, -180)
    profile.label = "Inner wall · radius to depth"
    profile.mapping.initialize()
    profile.mapping.extend = "HORIZONTAL"
    points = profile.mapping.curves[0].points
    points[0].location = (0., 1.)
    points[-1].location = (1., 0.)
    for r, z in ((.14, .988), (.32, .922), (.515, .79), (.665, .675),
                 (.76, .60), (.837, .48), (.935, .145), (.983, .022)):
        points.new(r, z)
    profile.mapping.update()
    link(organic.outputs[0], profile.inputs["Value"])
    depth = node("ShaderNodeMath", 1295, -180, "MULTIPLY")
    link(profile.outputs[0], depth.inputs[0])
    drive(depth.inputs[1], "default_value", controls, name,
          f"{length*.955}*{OPEN}*(1-{SETTLE})**2")
    offset = node("ShaderNodeVectorMath", 1510, -180, "SCALE")
    offset.inputs[0].default_value = -normal
    link(depth.outputs[0], offset.inputs["Scale"])
    wall = node("GeometryNodeStoreNamedAttribute", 1510, 340)
    wall.data_type = "FLOAT"
    wall.domain = "POINT"
    wall.inputs["Name"].default_value = "WallDepth"
    link(refine.outputs[0], wall.inputs["Geometry"])
    link(depth.outputs[0], wall.inputs["Value"])
    move = node("GeometryNodeSetPosition", 1730, 340)
    link(wall.outputs[0], move.inputs["Geometry"])
    link(offset.outputs[0], move.inputs["Offset"])
    join = node("GeometryNodeJoinGeometry", 1950, 340)
    link(split.outputs["Inverted"], join.inputs[0])
    link(move.outputs[0], join.inputs[0])
    # Keep the original interpolated surface normals across the patch boundary.
    # Only the inside of the pocket needs normals from the new geometry.
    mask = node("ShaderNodeMapRange", 1950, -150)
    mask.inputs["From Max"].default_value = .012
    link(depth.outputs[0], mask.inputs["Value"])
    mix = node("ShaderNodeMix", 2170, -20)
    mix.data_type = "VECTOR"
    link(mask.outputs[0], mix.inputs[0])
    link(capture.outputs["Original"], mix.inputs[4])
    link(normals.outputs[0], mix.inputs[5])
    smooth = node("GeometryNodeSetMeshNormal", 2390, 340)
    smooth.mode = "FREE"
    smooth.domain = "POINT"
    link(join.outputs[0], smooth.inputs["Mesh"])
    link(mix.outputs[1], smooth.inputs["Custom Normal"])
    link(smooth.outputs[0], node("NodeGroupOutput", 2610, 340).inputs[0])


def inner_wall(tree, mask, source, value, label, x, y):
    blend = tree.nodes.new("ShaderNodeMix")
    blend.data_type = "FLOAT"
    blend.label = label
    blend.location = x, y
    tree.links.new(mask, blend.inputs[0])
    tree.links.new(source, blend.inputs[2])
    blend.inputs[3].default_value = value
    return blend.outputs[0]


def pore_rims(material, controls, anchors):
    """Local relief, sheen and colour. Nothing is painted into the maps."""
    tree = material.node_tree
    bump = next(n for n in tree.nodes if n.label == "Background pores")
    height = bump.inputs["Height"].links[0].from_socket
    shader = next(n for n in tree.nodes if n.label == "Clean skin")
    base = shader.inputs["Base Color"]
    color = base.links[0].from_socket
    rough = shader.inputs["Roughness"].links[0].from_socket
    for i, (anchor, radius) in enumerate(anchors):
        y = -1100 - 1110*i
        coords = tree.nodes.new("ShaderNodeTexCoord")
        coords.location = -2180, y
        coords.object = anchor
        dist = tree.nodes.new("ShaderNodeVectorMath")
        dist.operation = "LENGTH"
        dist.location = -1970, y
        tree.links.new(coords.outputs["Object"], dist.inputs[0])
        size = tree.nodes.new("ShaderNodeMath")
        size.name = "Size." + anchor.name
        size.operation = "DIVIDE"
        size.location = -1760, y
        drive(size.inputs[1], "default_value", controls, anchor.name,
              f"{radius}*(1-.52*{SETTLE})")
        tree.links.new(dist.outputs["Value"], size.inputs[0])
        # Map two radii onto each ramp. The outer edge is neutral in both.
        scale = tree.nodes.new("ShaderNodeMath")
        scale.operation = "MULTIPLY"
        scale.location = -1540, y
        scale.inputs[1].default_value = .5
        tree.links.new(size.outputs[0], scale.inputs[0])
        # Fade out the background micro-pores and the wet highlight on the
        # exposed inner wall. Outside this pore the shared maps pass through.
        wall = tree.nodes.new("ShaderNodeMapRange")
        wall.interpolation_type = "SMOOTHSTEP"
        wall.location = -1310, y-690
        tree.links.new(scale.outputs[0], wall.inputs["Value"])
        wall.inputs["From Min"].default_value = .14
        wall.inputs["From Max"].default_value = .58
        drive(wall.inputs["To Min"], "default_value", controls, anchor.name, f".93*{OPEN}")
        wall.inputs["To Max"].default_value = 0
        height = inner_wall(tree, wall.outputs[0], height, .5, anchor.name + " · height", -1060, y-690)
        rough = inner_wall(tree, wall.outputs[0], rough, .68, anchor.name + " · roughness", -740, y-690)
        # A shallow basin, a raised lip and a smooth return to the original height.
        ramp = tree.nodes.new("ShaderNodeValToRGB")
        ramp.location = -1060, y
        ramp.label = anchor.name + " · rim"
        ramp.color_ramp.interpolation = "B_SPLINE"
        for r, h in ((.76, 0), (1.1, .84), (1.36, .65), (1.89, .5)):
            ramp.color_ramp.elements.new(.5*r).color = (h, h, h, 1)
        ramp.color_ramp.elements[-1].color = (.5, .5, .5, 1)
        tree.links.new(scale.outputs[0], ramp.inputs[0])
        offset = tree.nodes.new("ShaderNodeMath")
        offset.operation = "SUBTRACT"
        offset.inputs[1].default_value = .5
        offset.location = -740, y
        tree.links.new(ramp.outputs[0], offset.inputs[0])
        add = tree.nodes.new("ShaderNodeMath")
        add.operation = "MULTIPLY_ADD"
        add.location = -510, y
        add.name = "Rim." + anchor.name
        drive(add.inputs[1], "default_value", controls, anchor.name,
              f"2.3+{OPEN}*(.9-2*{SETTLE})")
        tree.links.new(offset.outputs[0], add.inputs[0])
        tree.links.new(height, add.inputs[2])
        height = add.outputs[0]
        # A warm inner wall and a transient blush fade back into the base map.
        tint = tree.nodes.new("ShaderNodeValToRGB")
        tint.location = -1060, y-350
        tint.color_ramp.interpolation = "EASE"
        tint.color_ramp.elements[0].color = (.43, .22, .17, 1)
        for r, rgb in ((.29, (.68, .39, .31)), (.47, (1., .74, .66)), (.68, (1., .91, .86))):
            tint.color_ramp.elements.new(r).color = (*rgb, 1.)
        tree.links.new(scale.outputs[0], tint.inputs[0])
        flush = tree.nodes.new("ShaderNodeMixRGB")
        flush.name = "Flush." + anchor.name
        flush.blend_type = "MULTIPLY"
        flush.location = -510, y-350
        drive(flush.inputs[0], "default_value", controls, anchor.name,
              f".85*{OPEN}*(1-{SETTLE})")
        tree.links.new(color, flush.inputs[1])
        tree.links.new(tint.outputs[0], flush.inputs[2])
        color = flush.outputs[0]
    # UV detail would stretch into streaks on the steep walls. Soften it and
    # approximate the warm light scattered into the pocket by surrounding skin.
    depth = tree.nodes.new("ShaderNodeAttribute")
    depth.attribute_name = "WallDepth"
    depth.location = -1270, -4600
    mask = tree.nodes.new("ShaderNodeMapRange")
    mask.location = -1020, -4600
    mask.inputs["From Max"].default_value = .075
    mask.inputs["To Min"].default_value = bump.inputs["Strength"].default_value
    mask.inputs["To Max"].default_value = 0.
    tree.links.new(depth.outputs["Fac"], mask.inputs["Value"])
    tree.links.new(mask.outputs[0], bump.inputs["Strength"])
    bounce = tree.nodes.new("ShaderNodeValToRGB")
    bounce.location = -720, -4950
    bounce.color_ramp.elements[0].color = (0, 0, 0, 1)
    bounce.color_ramp.elements.new(.23).color = (.084, .028, .018, 1)
    bounce.color_ramp.elements[-1].color = (.042, .013, .008, 1)
    tree.links.new(depth.outputs["Fac"], bounce.inputs[0])
    tree.links.new(bounce.outputs[0], shader.inputs["Emission Color"])
    shader.inputs["Emission Strength"].default_value = 1.
    material.cycles.emission_sampling = 'NONE'
    tree.links.new(height, bump.inputs["Height"])
    tree.links.new(color, base)
    tree.links.new(rough, shader.inputs["Roughness"])


def wax_material():
    material = bpy.data.materials.new("Sebum")
    tree = material.node_tree
    bsdf = tree.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = .49
    bsdf.inputs["Specular IOR Level"].default_value = .32
    bsdf.inputs["IOR"].default_value = 1.42
    bsdf.inputs["Subsurface Weight"].default_value = .15
    bsdf.inputs["Subsurface Scale"].default_value = .12
    color = tree.nodes.new("ShaderNodeVertexColor")
    color.layer_name = "Pigment"
    color.location = -440, 300
    tree.links.new(color.outputs["Color"], bsdf.inputs["Base Color"])
    noise = tree.nodes.new("ShaderNodeTexNoise")
    noise.location = -700, -20
    noise.inputs["Scale"].default_value = 15
    bump = tree.nodes.new("ShaderNodeBump")
    bump.location = -380, -20
    bump.inputs["Strength"].default_value = .5
    bump.inputs["Distance"].default_value = .024
    tree.links.new(noise.outputs["Fac"], bump.inputs["Height"])
    tree.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    return material


def plug_mesh(anchor, radius, length):
    # From a tapered root to a blunt oxidised cap. Pigment travels with the mesh.
    phase = anchor["pore_id"] * 2.3
    rings = 32
    points, colors, faces = [], [], []
    wax = Vector((.75, .51, .28))
    tip = Vector((.046, .021, .011))
    profile = ((-1, 0, 0), (-.97, .23, 0), (-.91, .39, 0), (-.82, .5, 0),
               (-.72, .56, 0), (-.61, .77, .01), (-.52, .82, .03), (-.42, .85, .05),
               (-.32, .89, .1), (-.22, .83, .21), (-.15, .95, .48), (-.09, 1., .83),
               (-.04, 1., .97), (0, .93, 1), (.017, .8, 1), (.026, .49, 1), (.033, 0, 1))
    for j, (h, width, dark) in enumerate(profile):
        start = len(points)
        for k in range(rings if width else 1):
            t = k*tau/rings
            r = width*radius*(1 + .048*sin(3*t+phase+3*h) + .035*cos(5*t-phase+7*h))
            x = r*cos(t) + .13*radius*sin(8*h)
            y = .91*r*sin(t) + .1*radius*sin(7*h+phase)
            z = length*h + .028*width*sin(2*t+phase)
            points.append(Vector((x, y, z)))
            colors.append((*((1+.12*cos(5*t+phase))*wax.lerp(tip, dark)), 1.))
        if j:
            for k in range(rings):
                m = (k+1) % rings
                if j == 1:
                    faces.append((0, start+m, start+k))
                elif not width:
                    faces.append((start-rings+k, start-rings+m, start))
                else:
                    faces.append((start-rings+k, start-rings+m, start+m, start+k))
    mesh = bpy.data.meshes.new("Plug." + anchor.name)
    mesh.from_pydata(points, [], faces)
    mesh.shade_smooth()
    mesh.update()
    pigment = mesh.color_attributes.new("Pigment", "FLOAT_COLOR", "POINT")
    for entry, color in zip(pigment.data, colors):
        entry.color = color
    return mesh


def make_plug(collection, anchor, radius, length, material, controls):
    mesh = plug_mesh(anchor, radius, length)
    plug = bpy.data.objects.new(mesh.name, mesh)
    collection.objects.link(plug)
    plug.parent = anchor
    mesh.materials.append(material)
    plug.shape_key_add(name="Basis")
    emerge = plug.shape_key_add(name="Emerge", from_mix=False)
    seat = plug.shape_key_add(name="SeatedRoot", from_mix=False)
    clear = plug.shape_key_add(name="ClearLip", from_mix=False)
    release = plug.shape_key_add(name="Release", from_mix=False)
    for vertex in mesh.vertices:
        # Keep the narrow end seated until release, curve the exposed end.
        t = 1 + vertex.co.z/length
        bend = min(1., max(0., t))**2
        lean = -.31*length*t*bend
        # Tilt the end cross sections as the soft stem bends out of the pore.
        x, y, z = vertex.co
        lift = .94*length - .21*bend + (.66*x - .21*y)*bend
        emerge.data[vertex.index].co = vertex.co + Vector((lean - .25*x*bend, .31*bend, lift))
        # The soft root trails along the lower wall while the upper rim
        # separates. Its motion dies away toward the exposed cap.
        root = (1 - min(1., max(0., t)))**2
        seat.data[vertex.index].co = vertex.co + root * Vector((0, -.49*radius, -.15*length))
        clear.data[vertex.index].co = vertex.co + Vector((0, 0, .34*length))
        release.data[vertex.index].co = vertex.co + Vector((-5, 5, 3.8-.34*length))
    name = anchor.name
    drive(emerge, "value", controls, name, "smoothstep(.15,.74,p)")
    drive(seat, "value", controls, name, "smoothstep(.50,.625,p)*(1-smoothstep(.64,.765,p))")
    drive(clear, "value", controls, name, LIFT)
    drive(release, "value", controls, name, RELEASE)
    for field in ("hide_render", "hide_viewport"):
        drive(plug, field, controls, name, "p >= .82")


def make_pores(scene, skin):
    collection = bpy.data.collections.new("Pores")
    scene.collection.children.link(collection)
    controls = bpy.data.objects.new("Pores", None)
    collection.objects.link(controls)
    controls.empty_display_size = .25
    material = wax_material()
    skin.shape_key_add(name="Basis")
    # ray_cast evaluates the dependency graph. Define every property before
    # the first lookup so later drivers also see their targets at creation.
    for name in PORES:
        controls[name] = 0.
        controls.id_properties_ui(name).update(min=0., max=1., default=0., precision=3,
            description="0 — покой, 0.5 — давление, 0.7 — выход корня, 0.85 — пустая пора, 1 — после сужения")
    controls.update_tag()
    anchors = []
    for name, (identifier, x, z, radius, depth) in PORES.items():
        anchor, normal = anchor_on_skin(collection, skin, name, identifier, x, z)
        anchors.append((anchor, radius))
        pressure(skin, anchor, normal, controls, radius)
        cavity(skin, anchor, normal, controls, radius, depth)
        make_plug(collection, anchor, radius, depth, material, controls)
    pore_rims(skin.active_material, controls, anchors)
    bpy.ops.object.select_all(action="DESELECT")
    controls.select_set(True)
    bpy.context.view_layer.objects.active = controls
    bpy.context.view_layer.update()
    return controls
