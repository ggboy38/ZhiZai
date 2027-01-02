"""Blender 5.2. Run from the repository via --background --factory-startup --python.
Design dimensions below are mm in a Z-up frame. The export is in metres.
"""

import struct
import sys
from math import acos, atan2, cos, pi, radians, sin
from pathlib import Path

import bmesh
import bpy
from mathutils import Quaternion, Vector

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "local-data" / "industrial"
OUTPUT.mkdir(parents=True, exist_ok=True)
RES = ROOT / "unity/Assets/Resources"
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "MILLIMETERS"
materials = {}
channels = {}
groups = {}
axes = {}


def linear(v):
    return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4


def surface(name, hexcode, metal=0.0, rough=0.43, glow=0.0):
    rgb = bytes.fromhex(hexcode)
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    color = tuple(linear(v / 255) for v in rgb) + (1,)
    m.diffuse_color = color
    bs = m.node_tree.nodes.get("Principled BSDF")
    bs.inputs["Base Color"].default_value = color
    bs.inputs["Metallic"].default_value = metal
    bs.inputs["Roughness"].default_value = rough
    if glow:
        bs.inputs["Emission Color"].default_value = color
        bs.inputs["Emission Strength"].default_value = glow
    if name in ("craft", "tape", "slab", "orange", "martensite", "paint"):
        nodes = m.node_tree.nodes
        noise = nodes.new("ShaderNodeTexNoise")
        noise.inputs["Scale"].default_value = 90 if name != "slab" else 14
        bump = nodes.new("ShaderNodeBump")
        bump.inputs["Strength"].default_value = 0.13 if name == "craft" else 0.07
        bump.inputs["Distance"].default_value = 0.00045
        m.node_tree.links.new(noise.outputs["Fac"], bump.inputs["Height"])
        m.node_tree.links.new(bump.outputs["Normal"], bs.inputs["Normal"])
    materials[name] = m
    channels[name] = tuple(rgb) + (
        round(metal * 255),
        round(rough * 255),
        round(min(1, glow) * 255),
    )


for spec in [
    ("orange", "F66B12", 0.21, 0.26),
    ("lip", "FFAB29", 0.24, 0.32),
    ("ochre", "B5430B", 0.35, 0.3),
    ("carbon", "182331", 0.4, 0.33),
    ("boot", "10171D", 0.06, 0.69),
    ("rubber", "25323E", 0.12, 0.57),
    ("frame", "384957", 0.58, 0.31),
    ("iron", "576B7C", 0.76, 0.29),
    ("martensite", "91A6B2", 0.83, 0.27),
    ("nickel", "CBD5D9", 0.88, 0.19),
    ("paint", "D9E4E7", 0.27, 0.33),
    ("white", "F9FAF7", 0.05, 0.36),
    ("sign", "FBB32E", 0.05, 0.5),
    ("red", "DF332A", 0.12, 0.24),
    ("copper", "CF8445", 0.55, 0.32),
    ("screen", "0B1A23", 0.16, 0.26),
    ("aqua", "37F4DA", 0.1, 0.21, 1.6),
    ("blue", "1377BF", 0.18, 0.31),
    ("teal", "087873", 0.3, 0.32),
    ("pad", "25434B", 0.24, 0.47),
    ("craft", "CE9056", 0.04, 0.81),
    ("tape", "D9AB73", 0.06, 0.27),
    ("ink", "422A21", 0, 0.8),
    ("label", "FFF6DE", 0, 0.57),
    ("slab", "606E79", 0.19, 0.6),
    ("wall", "93A2AF", 0.18, 0.49),
    ("shed", "354959", 0.27, 0.43),
    ("frost", "DAEFFF", 0, 0.49, 1.4),
    ("led", "FFB434", 0.2, 0.35, 1.3),
]:
    surface(*spec)


def start(name):
    global group
    group = bpy.data.collections.new(name)
    scene.collection.children.link(group)
    parent = bpy.data.objects.new(name, None)
    parent.empty_display_size = 0.04
    group.objects.link(parent)
    axes[name] = parent
    groups[name] = []


def add(name, data, mat, center, rot=(0, 0, 0), bevel=0, segments=2):
    o = bpy.data.objects.new(name, data)
    group.objects.link(o)
    o.parent = axes[group.name]
    o.location = Vector(center) * 0.001
    o.rotation_euler = rot
    o.data.materials.append(materials[mat])
    groups[group.name].append(o)
    if bevel:
        m = o.modifiers.new("Edge radius", "BEVEL")
        m.width = bevel * 0.001
        m.limit_method = "ANGLE"
        m.angle_limit = 0.59
        m.segments = segments
        m.harden_normals = True
    return o


def mesh(name, bm, mat, p, rot, b, s=2):
    m = bpy.data.meshes.new(name)
    bm.to_mesh(m)
    bm.free()
    return add(name, m, mat, p, rot, b, s)


def box(p, dim, mat, b=0, rot=(0, 0, 0), name="Panel", segs=2):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1)
    for v in bm.verts:
        for i in range(3):
            v.co[i] *= dim[i] * 0.001
    return mesh(name, bm, mat, p, rot, b, segs)


def cyl(p, r, h, mat, axis="z", b=0, n=24, top=None, name="Turned part"):
    bm = bmesh.new()
    bmesh.ops.create_cone(
        bm,
        cap_ends=True,
        cap_tris=False,
        segments=n,
        radius1=r * 0.001,
        radius2=(top if top is not None else r) * 0.001,
        depth=h * 0.001,
    )
    bm.normal_update()
    for f in bm.faces:
        f.smooth = abs(f.normal.z) < 0.98 and n > 10
    return mesh(
        name, bm, mat, p, {"x": (0, pi / 2, 0), "y": (pi / 2, 0, 0), "z": (0, 0, 0)}[axis], b
    )


def tube(points, r, mat):
    cr = bpy.data.curves.new("Service line", "CURVE")
    cr.dimensions = "3D"
    cr.bevel_depth = r * 0.001
    cr.bevel_resolution = 1
    cr.resolution_u = 5
    sp = cr.splines.new("BEZIER")
    sp.bezier_points.add(len(points) - 1)
    for point, pos in zip(sp.bezier_points, points):
        point.co = Vector(pos) * 0.001
        point.handle_left_type = point.handle_right_type = "AUTO"
    return add("Hose", cr, mat, (0, 0, 0))


def text(p, value, size, mat="white", rot=(pi / 2, 0, 0), center=True):
    data = bpy.data.curves.new("Lettering", "FONT")
    data.body = value
    data.align_x = "CENTER" if center else "LEFT"
    data.align_y = "CENTER"
    data.size = size * 0.001
    data.resolution_u = 3
    return add(value, data, mat, p, rot)


def screw(p, r=3, axis="z", sign=1):
    d = {"z": (0, 0, 1), "y": (0, 1, 0), "x": (1, 0, 0)}[axis]
    cyl(p, r, r * 0.28, "nickel", axis, n=10)
    cyl(Vector(p) + Vector(d) * (r * 0.16 * sign), r * 0.54, r * 0.09, "carbon", axis, n=6)


def rot_y(a):
    return (0, radians(a), 0)


def arm():
    start("J1")
    for z, r, h, mat, top in [
        (8, 64, 16, "carbon", 64),
        (17, 59, 5, "nickel", 59),
        (23, 57, 7, "boot", 57),
        (31, 59, 9, "orange", 59),
        (55, 57, 40, "orange", 48),
        (77, 48, 5, "ochre", 48),
        (82, 49, 6, "nickel", 49),
        (89, 48, 9, "carbon", 48),
        (96, 48, 6, "aqua", 48),
        (108, 48, 18, "carbon", 45),
        (138, 45, 44, "orange", 39),
    ]:
        cyl((0, 0, z), r, h, mat, b=1, n=40, top=top)
    box((0, 0, 175), (70, 66, 85), "orange", 12, name="Azimuth yoke", segs=4)
    for i in range(8):
        a = (i + 0.5) * pi / 4
        screw((60 * cos(a), 60 * sin(a), 16), 3)
    box((0, -35, 164), (44, 3, 40), "carbon", 1)
    for i in range(4):
        box((0, -37, 151 + 6 * i), (32, 1.5, 2), "iron")
    for x in (-19, 19):
        cyl((x, -44, 117), 7, 9, "nickel", "y", 1, 12)
        tube([(x, -47, 117), (x, -49, 106), (x, -53, 64), (x * 0.7, -50, 48)], 3.1, "boot")
    for j, L in [(2, 430), (3, 400)]:
        start("J" + str(j))
        # Side cover, rotor, retaining ring, hub, fasteners.
        cyl((0, 0, 0), 37, 49, "orange", "x", 2, 40, name="Reducer")
        for d in (-1, 1):
            for x, r, w, m in [
                (24, 28, 4, "ochre"),
                (26, 26, 3, "carbon"),
                (28, 23, 2, "nickel"),
                (29, 20, 2, "frame"),
                (30, 14, 3, "carbon"),
                (32, 10, 2, "orange"),
            ]:
                cyl((x * d, 0, 0), r, w, m, "x", 0.46, 28)
            for i in range(6):
                a = (i + 0.5) * pi / 3
                screw((30.4 * d, 16.7 * cos(a), 16.7 * sin(a)), 1.8, "x", d)
        box((0, L * 0.49, 0), (43, L - 42, 49), "orange", 12, name="Cast link " + str(j), segs=5)
        box((0, 55, 0), (48, 72, 54), "orange", 10, segs=4)
        box((0, L - 46, 0), (46, 54, 50), "orange", 10, segs=4)
        for side in (-1, 1):
            box((side * 21.4, L * 0.51, 0), (2, L - 156, 23), "ochre", 0.95)
            box((side * 22, L * 0.51, 0), (2, L - 163, 20), "carbon", 0.95)
            box((side * 23, L * 0.49, 0), (1.4, L - 218, 9), "iron", 0.63)
            for y in (98, L - 94):
                screw((24 * side, y, 0), 2.2, "x", side)
            for k in range(4):
                box((24 * side, 43 + 9 * k, 0), (1, 3, 22), "ochre", 0.4)
        box((0, L * 0.53, 24.6), (30, 125, 1.3), "carbon", 0.6)
        text((0, L * 0.53, 25.4), "ZHI ZAI    /    R6", 11.8, "white", (0, 0, pi / 2))
        for y in (89, L - 77):
            box((0, y, -22), (30, 14, 18), "carbon", 3)
        for x, t in ((-8, "boot"), (0, "blue"), (8, "boot")):
            tube(
                [(x, 46, -21), (x, 89, -28), (x, L * 0.5, -28), (x, L - 76, -28), (x, L - 35, -20)],
                3.1,
                t,
            )
        for y in (124, L - 110):
            box((0, y, -28), (28, 6, 9), "iron", 2)
    start("J4")
    cyl((0, 0, 0), 31, 40, "orange", "x", 2, 32)
    for d in (-1, 1):
        cyl((20 * d, 0, 0), 23, 6, "nickel", "x", 0.7)
        cyl((24 * d, 0, 0), 18, 3, "carbon", "x", 0.6)
        cyl((26 * d, 0, 0), 10, 2, "orange", "x", 0.5)
    start("J5")
    cyl((0, 0, -24), 22, 17, "carbon", b=1)
    cyl((0, 0, -34), 19, 5, "nickel", b=1)
    start("J6")
    for z, r, h, m, t in [
        (39, 18, 7, "boot", 18),
        (46, 17, 8, "orange", 17),
        (53, 15, 7, "iron", 15),
        (62, 11, 13, "nickel", 11),
        (73, 10, 13, "carbon", 10),
        (83, 9, 12, "nickel", 9),
        (91, 12, 6, "copper", 12),
        (98, 14, 8, "teal", 10),
        (105, 17, 7, "carbon", 12),
        (112, 20, 7, "teal", 14),
        (116, 24, 4, "boot", 19),
        (119, 27, 2, "teal", 27),
    ]:
        cyl((0, 0, -z), r, h, m, b=0.42, top=t)
    for z in range(60, 85, 4):
        cyl((0, 0, -z), 12.2, 1.7, "nickel", n=18)
    cyl((10, 0, -88), 4.6, 9, "copper", "x", n=8)
    tube([(14, 0, -88), (17, 0, -84), (17, 0, -62), (16, 0, -46)], 2, "blue")

    # Wrist camera bracket and optical housing, relative to flange.
    box((27, 0, -41), (34, 15, 5), "iron", 1)
    box((45, 0, -48), (23, 35, 18), "boot", 2)
    cyl((45, 0, -59), 9, 5, "nickel", b=0.4)
    cyl((45, 0, -62), 7, 2, "screen", b=0.3)
    tube([(47, 12, -43), (42, 24, -32), (30, 24, -9), (14, 10, -4)], 2, "carbon")


def workpieces():
    for name, w, d, h, body, cap in [
        ("Pack", 140, 180, 78, "blue", "white"),
        ("Lid", 160, 140, 65, "teal", "paint"),
        ("Plate", 180, 140, 12, "iron", "nickel"),
    ]:
        start(name)
        top = h / 2
        lip = 2 if name == "Plate" else 9
        box((0, 0, -lip / 2), (w - 2, d - 2, h - lip), body, min(3, lip / 2))
        box((0, 0, top - lip / 2), (w, d, lip), cap, min(2, lip / 3))
        if name == "Plate":
            for x in (-w / 2 + 11, w / 2 - 11):
                for y in (-d / 2 + 11, d / 2 - 11):
                    cyl((x, y, top), 4, 0.12, "boot")
                    cyl((x, y, top + 0.06), 2, 0.12, "iron")
        else:
            box((0, -d / 2 + 0.8, -4), (w * 0.65, 0.5, 26), "white")
            text((0, -d / 2 + 0.45, -3), "STUDIO   /   " + name.upper(), 7, "carbon")
            for x in (-44, 44):
                box((x, -d / 2 + 0.2, top - lip), (20, 0.5, 12), "sign", 0.2)
        box((0, d / 2 - 9, top + 0.05), (w * 0.66, 9, 0.1), "blue")
        for j in range(3):
            box((-w / 2 + 10 + j * 4, -d / 2 + 14, top + 0.05), (2, 11, 0.1), "ink")


def package():
    start("Carton")
    box((0, 0, 0), (159.4, 199.4, 119.2), "craft", 1.7, name="Kraft carton")
    for d in (-1, 1):
        box((d * 40, 0, 59.43), (79.4, 199.3, 0.75), "craft", 0.32)
        box((0, d * 99.73, 44), (29, 0.5, 31), "tape")
        box((d * 79.8, 20, 10), (0.24, 83, 44), "label")
        for i in range(15):
            box((d * 79.99, 4 + 3 * i, 10), (0.1, 1 + (i % 3) * 0.5, 29), "ink")
    box((0, 0, 59.88), (29, 200, 0.21), "tape")
    box((0, 0, 60), (1, 199, 0.06), "craft")
    box((-31, -99.8, 1), (69, 0.35, 48), "label")
    text((-31, -100.04, 16), "ZZ   |   PRIORITY", 6.7, "ink")
    for i in range(23):
        box((-59 + 2.52 * i, -100.02, -8), (1.8 if i % 5 in (0, 3) else 0.8, 0.06, 16), "ink")
    for x in (28, 45):
        box((x, -99.83, -9), (3, 0.32, 26), "ink")
        for d in (-1, 1):
            box((x + 3 * d, -99.83, 1), (2, 0.32, 11), "ink", rot=rot_y(-d * 38))
    box((36, -99.83, -23), (34, 0.32, 2), "ink")
    box((39, -62, 59.87), (37, 46, 0.24), "label")
    for i in range(9):
        box((28 + i * 2.6, -63, 60.02), (1.15, 0.1 + 28, 0.05), "ink")


def guard():
    start("Barrier")
    box((0, 0, 120), (32, 194, 238), "red", 4, name="Transfer barrier")
    for d in (-1, 1):
        box((d * 16, 0, 118), (3, 181, 204), "ochre", 1)
        box((d * 17.3, 0, 118), (2, 175, 196), "red", 0.8)
        box((d * 18.5, 0, 125), (1, 140, 52), "carbon")
        for i in range(6):
            box((d * 19, -53 + 21 * i, 125), (1.3, 11, 46), "sign", rot=(0.36, 0, 0))
        for y in (-79, 79):
            for z in (32, 205):
                screw((d * 18.4, y, z), 3, "x", d)
    box((0, 0, 235), (37, 199, 10), "sign", 2)
    for y in (-94, 94):
        box((0, y, 113), (39, 12, 226), "carbon", 2)
    for z in range(20, 214, 26):
        box((0, -100, z), (33, 1, 13), "sign", rot=rot_y(-24))


def table():
    start("Cell")
    # Modular frame with levelling pads, side covers and recessed doors.
    for x in (-669, 669):
        for y in (-113, 793):
            cyl((x, y, -862), 39, 33, "boot", b=3)
            cyl((x, y, -829), 16, 42, "nickel", n=16)
            box((x, y, -433), (78, 78, 740), "martensite", 4)
            for u in (-16, 16):
                box((x + u, y - 39, -433), (8, 2, 710), "frame")
                box((x + (39 if x > 0 else -39), y + u, -433), (2, 8, 710), "frame")
            for z in (-111, -778):
                box((x, y, z), (81, 81, 52), "carbon", 3)
                screw((x, y - 41, z), 7, "y", -1)
        box((x, 340, -462), (44, 820, 650), "frame", 5)
        box((x * 1.025, 340, -467), (23, 759, 545), "paint", 6)
        for i in range(8):
            box((x * 1.044, 340, -584 + i * 23), (6, 393, 9), "carbon", 2)
    box((0, 340, -453), (1280, 881, 667), "carbon", 6)
    box((0, -125, -491), (1250, 60, 539), "frame", 8)
    for d in (-1, 1):
        box((310 * d, -155, -495), (607, 28, 502), "paint", 6)
        box((d * 66, -173, -436), (37, 14, 150), "iron", 6)
        box((d * 66, -182, -436), (21, 12, 112), "carbon", 5)
        for z in (-677, -322):
            box((d * 586, -174, z), (26, 14, 56), "iron", 3)
        for i in range(6):
            box((d * 355, -169, -667 + i * 14), (240, 3, 5), "frame")
    text((-350, -169.5, -391), "ZHI ZAI", 58, "carbon")
    text((-350, -169.5, -442), "ROBOTICS     /     R6", 22, "iron")
    box((349, -169, -379), (258, 1, 120), "frame")
    text((349, -170, -360), "CELL    01", 36)
    text((349, -170, -410), "LOAD HANDLING   /   SIM", 14, "paint")
    box((0, 340, -48), (1476, 1040, 75), "carbon", 9)
    box((0, 340, -26), (1478, 1042, 13), "nickel", 3)
    # Leave a 560 x 530 mm opening. The infeed rollers sit below deck level.
    box((0, -20, -11), (1470, 320, 19), "martensite", 3)
    box((0, 765, -11), (1470, 190, 19), "martensite", 3)
    box((-677.5, 405, -11), (115, 530, 19), "martensite", 3)
    box((337.5, 405, -11), (795, 530, 19), "martensite", 3)
    for d in (-1, 1):
        for y in (-134, 121, 630, 810):
            screw((d * 701, y, -1), 6)
        for x in (170, 427, 612):
            screw((x * d, -131, -1), 5)
    for x in range(-600, 601, 25):
        box((x, 100, -0.91), (1.4, 22 if x % 100 == 0 else 10, 1.3), "frame")
    # Conveyor rollers are recessed to the feeding plane.
    box((-340, 405, -42), (560, 531, 14), "carbon", 3)
    for y in (160, 650):
        box((-340, y, -8), (562, 30, 15), "iron", 3)
        box((-340, y, -2), (541, 2, 2), "nickel")
        for x in (-595, -85):
            screw((x, y, -1), 4)
    for i in range(14):
        x = -587 + 38 * i
        cyl((x, 405, -17.1), 17, 449, "martensite", "y", 0.6, 16)
        # Thin top highlight reads as a brushed bearing in the headset.
        for y in (186, 624):
            cyl((x, y, -17.1), 17, 10, "frame", "y", n=16)
    for x in (-610, -71):
        box((x, 405, -11), (12, 462, 20), "carbon", 1)
    box((340, 405, -16), (560, 531, 29), "carbon", 7)
    box((340, 405, -5), (518, 503, 9), "pad", 4)
    for i in range(9):
        box((340, 205 + i * 49, -0.4), (496, 1, 0.5), "iron")
    for x in (78, 602):
        for y in (170, 389, 642):
            screw((x, y, -1.5), 5)
    for x in (-343, 343):
        box((x, 73, -0.87), (244, 36, 1.7), "carbon")
        text(
            (x, 73, 0.15),
            "01    /    INFEED" if x < 0 else "02    /    LOAD BAY",
            19,
            "white" if x < 0 else "aqua",
            (0, 0, 0),
        )
    # A physical bezel and a screen mesh. Unity supplies the live readouts.
    for x in (295, 645):
        cyl((x, 809, 220), 17, 440, "iron", b=2)
        cyl((x, 809, 16), 31, 32, "carbon", b=3)
        cyl((x, 809, 35), 20, 6, "nickel")
    box((475, 802, 610), (666, 48, 337), "carbon", 14, segs=3)
    box((475, 776, 610), (646, 10, 319), "iron", 4)
    box((475, 769, 610), (632, 9, 307), "screen", 4)
    box((208, 763, 728), (43, 2, 8), "aqua")
    text((250, 762, 728), "ZHI ZAI     /     CELL  01", 24, "paint", center=False)
    for i in range(4):
        box((674 + i * 15, 762, 728), (8, 1, 7 + i * 5), "aqua")
    box((475, 762, 702), (565, 1, 1), "frame")
    for d in (-1, 1):
        for z in (467, 753):
            screw((475 + 317 * d, 771, z), 4, "y", -1)
    # Stack light and local operator console.
    cyl((-660, 785, 174), 13, 350, "iron")
    for z, r, h, t in [
        (16, 34, 32, "carbon"),
        (39, 17, 16, "nickel"),
        (333, 27, 47, "carbon"),
        (383, 26, 50, "teal"),
        (412, 27, 6, "boot"),
        (439, 26, 47, "sign"),
        (466, 27, 6, "boot"),
        (495, 26, 50, "red"),
        (526, 27, 12, "carbon"),
    ]:
        cyl((-660, 785, z), r, h, t, b=1.6)
    for i in range(5):
        cyl((-660, 785, 363 + 9 * i), 26.5, 3, "aqua")
    box((0, -181, -105), (1466, 70, 215), "frame", 10)
    box((0, -212, -105), (1444, 15, 194), "carbon", 6)
    for d in (-1, 1):
        for i in range(2):
            screw((d * 696, -219, -34 - 143 * i), 4, "y", -1)
    for x in (-660, 660):
        for z in (-52, -151):
            cyl((x, -222, z), 24, 9, "iron", "y", b=1)
            cyl((x, -229, z), 19, 10, "teal" if x < 0 else "carbon", "y", b=1)
        for i in range(3):
            box((x, -224, -91 - i * 9), (38, 4, 3), "martensite")
    for y in (746,):
        for x in (-485, -265, 0, 265, 485):
            box((x, y, -1), (105, 4, 1), "frame")
    for i in range(10):
        x = (i % 5 - 2) * 245
        z = -61 - (i // 5) * 86
        box((x, -221, z), (237, 12, 83), "iron", 4)
        box((x, -229, z), (229, 12, 75), "boot", 5)
        box((x, -236, z), (218, 10, 65), "teal" if i in (0, 2) else "frame", 4)
        box((x - 92, -242, z), (4, 2, 26), "aqua" if i in (0, 2) else "nickel")


def workshop():
    start("Room")
    box((0, 0, -915), (12000, 11000, 67), "slab")
    for i in range(-4, 5):
        box((i * 1200, 0, -881), (3, 10700, 1), "frame")
        box((0, i * 1200, -881), (11700, 3, 1), "frame")
    for d in (-1, 1):
        box((d * 1150, 351, -880), (55, 2220, 2), "sign")
        box((0, 351 + d * 1085, -880), (2300, 55, 2), "sign")
        box((d * 3750, 0, 1060), (140, 8800, 4100), "shed")
        for i in range(-3, 4):
            box((d * 3650, i * 950, 1120), (60, 940, 3920), "frame")
            box((d * 3610, i * 950, 940), (40, 905, 1575), "wall")
            box((d * 3580, i * 950, 326), (28, 920, 50), "orange")
            box((d * 3550, i * 950, 2036), (96, 740, 78), "frost")
    for i in range(-5, 6):
        x = i * 800
        box((x, 3150, 1030), (796, 50, 4100), "shed")
        box((x, 3110, -317), (795, 41, 1110), "frame")
        box((x, 3080, 202), (794, 19, 43), "orange")
        box((x, 3080, 1457), (775, 23, 614), "martensite")
        for j in range(3):
            box((x + 248 * (j - 1), 3060, 1457), (232, 32, 571), "frost")
        box((x + 400, 3052, 1050), (38, 190, 4060), "carbon")
    for x in (-2400, -800, 800, 2400):
        box((x, 2960, 930), (116, 200, 3650), "iron")
        box((x, 2920, -419), (143, 200, 917), "sign")
        for j in range(4):
            box((x, 2816, -746 + 187 * j), (126, 5, 67), "carbon", rot=rot_y(25))
    for z in (1975, 2470):
        box((0, 2900, z), (7640, 250, 191), "frame")
        box((0, 2764, z), (7600, 25, 112), "iron")
    for x in (-2380, 0, 2380):
        for y in (-1900, 200, 2220):
            box((x, y, 2534), (1880, 288, 103), "iron")
            box((x, y, 2470), (1798, 244, 40), "frost")
    text((-1560, 3070, 738), "01", 537, "wall")
    text((0, 3068, 718), "ASSEMBLY   /   01", 86, "wall")
    for d in (-1, 1):
        x = d * 2280
        y = 1575
        box((x, y, -490), (1300, 628, 741), "carbon", 11)
        box((x, y, -93), (1330, 675, 67), "martensite", 6)
        for z in range(-780, -166, 152):
            box((x, 1258, z), (1234, 28, 142), "iron", 3)
            box((x, 1236, z + 40), (1169, 26, 18), "nickel", 3)
        for i in range(3):
            box((x + (i - 1) * 365, y, 28), (320, 461, 171), "frame", 10)
            box((x + (i - 1) * 365, y, 111), (336, 476, 31), "martensite", 3)
            box((x + (i - 1) * 365, y - 232, 25), (123, 4, 49), "paint")


def preview():
    start("DisplayOnly")
    for i, key in enumerate(
        ["AUTO", "TAKE", "TEACH", "STOP", "PLAY", "RESET", "PAUSE", "SCENE", "SYNC", "BACK"]
    ):
        text(((i % 5 - 2) * 245, -242, -61 - (i // 5) * 86), key, 26)
    for z, s, col, size in [
        (660, "TRANSFER   /   P01", "white", 39),
        (595, "06   AXES        02   PARCELS", "aqua", 24),
        (520, "ROBOT LAB      +      SIMULATION", "paint", 18),
    ]:
        text((199, 763, z), s, size, col, center=False)
    for x in (220, 460):
        for d in (-1, 1):
            box((x + 80 * d, 400, 0.5), (4, 200, 1), "aqua")
            box((x, 400 + 100 * d, 0.5), (160, 4, 1), "aqua")


def export():
    # Each assembly has one origin. Combine by component and pack RGB,
    # metalness, roughness and indicator intensity per split vertex.
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    out = bytearray(b"ZZM1")
    names = [n for n in groups if n != "DisplayOnly"]
    out += struct.pack("<i", len(names))
    tris = 0
    for name in names:
        vmap = {}
        idx = []
        for obj in groups[name]:
            ev = obj.evaluated_get(deps)
            m = ev.to_mesh()
            m.calc_loop_triangles()
            tm = ev.matrix_local.copy()
            channels8 = channels[obj.data.materials[0].name]
            nmat = tm.to_3x3()
            verts = [tm @ v.co for v in m.vertices]
            normals = [nmat @ n.vector for n in m.corner_normals]
            for face in m.loop_triangles:
                # Swapping Y and Z reflects the basis. Reverse the triangle
                # so the geometric normal still points out of the housing.
                for k in reversed(face.loops):
                    p = verts[m.loops[k].vertex_index]
                    n = normals[k]
                    # Swap Y/Z, including normals. Unity front faces use CW winding.
                    key = struct.pack(
                        "<3f3b6B",
                        p.x,
                        p.z,
                        p.y,
                        *(max(-127, min(127, round(c * 127))) for c in (n.x, n.z, n.y)),
                        *channels8,
                    )
                    idx.append(vmap.setdefault(key, len(vmap)))
            ev.to_mesh_clear()
        assert len(vmap) < 65535
        out += struct.pack("<B", len(name)) + name.encode("ascii")
        out += struct.pack("<ii", len(vmap), len(idx)) + b"".join(vmap)
        out += struct.pack(f"<{len(idx)}H", *idx)
        print(name, len(vmap), "vertices", len(idx) // 3, "triangles")
        tris += len(idx) // 3
    print("CELL_MESH", tris, len(out))
    dest = RES / "Industrial.bytes"
    dest.write_bytes(out)


def frame():
    # Pose on the first transfer after clearing the barrier.
    x, y, z = 0.169, 0.400, 0.410
    yaw = atan2(x, y)
    h = z + 0.12 - 0.23
    d = (x * x + y * y) ** 0.5
    elbow = -acos((d * d + h * h - 0.43**2 - 0.4**2) / (2 * 0.43 * 0.4))
    shoulder = atan2(h, d) - atan2(0.4 * sin(elbow), 0.43 + 0.4 * cos(elbow))
    q = [yaw, shoulder, elbow, -shoulder - elbow, -yaw, 0]
    dirs = [(0, 0, -1), (1, 0, 0), (1, 0, 0), (1, 0, 0), (0, 0, -1), (0, -1, 0)]
    offsets = [(0, 0, 0), (0, 0, 0.23), (0, 0.43, 0), (0, 0.4, 0), (0, 0, 0), (0, 0, 0)]
    for i in range(6):
        a = axes["J" + str(i + 1)]
        if i:
            a.parent = axes["J" + str(i)]
        a.location = offsets[i]
        a.rotation_mode = "QUATERNION"
        a.rotation_quaternion = Quaternion(dirs[i], q[i])
    for name, px, pz in [("Pack", -0.46, 0.039), ("Lid", -0.25, 0.0325), ("Plate", 0.47, 0.006)]:
        axes[name].location = (px, 0.55, pz)
    axes["Barrier"].location = (0, 0.4, 0)
    axes["Carton"].location = (x, y, z - 0.06)
    other = axes["Carton"].copy()
    group = bpy.data.collections.new("P02")
    scene.collection.children.link(group)
    group.objects.link(other)
    other.location = (-0.22, 0.4, 0.06)
    for obj in groups["Carton"]:
        instance = obj.copy()
        instance.parent = other
        group.objects.link(instance)
    bpy.context.view_layer.update()
    tcp = axes["J6"].matrix_world @ Vector((0, 0, -0.12))
    assert (tcp - Vector((x, y, z))).length < 0.0001, tuple(tcp)


def setup():
    world = bpy.data.worlds.new("Studio")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.29, 0.36, 0.46, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.34

    def point(o, target):
        o.rotation_euler = (Vector(target) - o.location).to_track_quat("-Z", "Y").to_euler()

    def area(name, pos, power, w, h, c, target=(0, 0.3, 0.2)):
        light = bpy.data.lights.new(name, "AREA")
        light.energy = power
        light.color = c
        light.shape = "RECTANGLE"
        light.size = w
        light.size_y = h
        o = bpy.data.objects.new(name, light)
        scene.collection.objects.link(o)
        o.location = pos
        point(o, target)

    area("Ceiling diffuser", (-1.45, -0.94, 2.22), 130, 1.55, 1.1, (1, 0.92, 0.82))
    area("Overhead strip", (0.21, 1.52, 1.78), 118, 2.12, 0.26, (0.7, 0.84, 1))
    area("Port rim", (-1.46, 0.82, 0.9), 45, 0.28, 1.82, (0.58, 0.77, 1))
    area("Cabinet bounce", (1.64, -1.32, 0.85), 66, 1.12, 1.5, (0.85, 0.91, 1))
    area("Area lighting", (0, 1.85, 2.4), 90, 3, 1.8, (0.69, 0.82, 1), (0, 2.8, -0.61))
    area("Soft fill", (0, -1.9, 0), 30, 2, 0.9, (0.78, 0.91, 1))
    bpy.ops.object.camera_add(location=(1.79, -2.65, 1.44))
    camera = bpy.context.object
    scene.camera = camera
    camera.data.lens = 54
    point(camera, (0, 0.32, 0.18))
    camera.data.dof.use_dof = True
    camera.data.dof.focus_distance = (camera.location - Vector((0, 0.22, 0.19))).length
    camera.data.dof.aperture_fstop = 5
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 32
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 5
    scene.render.resolution_percentage = 100
    scene.render.resolution_x = 1800
    scene.render.resolution_y = 1150
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = -0.15
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            area.spaces.active.region_3d.view_perspective = "CAMERA"
            area.spaces.active.overlay.show_overlays = False


def render():
    pref = bpy.context.preferences.addons["cycles"].preferences
    try:
        pref.compute_device_type = "OPTIX"
        pref.get_devices()
        for dev in pref.devices:
            dev.use = dev.type == "OPTIX"
        if any(d.use for d in pref.devices):
            scene.cycles.device = "GPU"
    except TypeError:
        pass
    scene.render.filepath = str(OUTPUT / "Station.png")
    bpy.ops.render.render(write_still=True)


arm()
package()
workpieces()
guard()
table()
workshop()
preview()
export()
frame()
setup()
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT / "ZhiZai-R6.blend"), compress=True)
if "--render-still" in sys.argv:
    render()
