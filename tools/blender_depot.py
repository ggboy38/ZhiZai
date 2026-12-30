"""Blender 5.2. Metric dock shell, pallet racks and two adjacent bays. X, depth, up."""

import math
import struct
import sys
from pathlib import Path

import bpy

root = Path(__file__).resolve().parents[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
palette = [
    "e3edf2",
    "122943",
    "3565a0",
    "e79933",
    "946345",
    "c48b53",
    "75a9bd",
    "f1ffff",
    "64798a",
    "286c70",
    "d4b48c",
    "26394d",
]
materials = []
for i, c in enumerate(palette):
    mat = bpy.data.materials.new("Finish " + str(i))
    mat.diffuse_color = tuple((v / 255) ** 2.2 for v in bytes.fromhex(c)) + (1,)
    materials.append(mat)

points, faces, colors = [], [], []


def block(x, y, z, a, b, c, m, roll=0):
    k = len(points)
    for i, j, h in [
        (-1, -1, -1),
        (1, -1, -1),
        (1, 1, -1),
        (-1, 1, -1),
        (-1, -1, 1),
        (1, -1, 1),
        (1, 1, 1),
        (-1, 1, 1),
    ]:
        u, v = j * b / 2, h * c / 2
        points.append(
            (
                x + i * a / 2,
                y + u * math.cos(roll) - v * math.sin(roll),
                z + v * math.cos(roll) + u * math.sin(roll),
            )
        )
    for f in [(3, 2, 1, 0), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]:
        faces.append(tuple(k + q for q in f))
        colors.append(m)


def finish(name):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(points, [], faces)
    for m in materials:
        mesh.materials.append(m)
    for f, i in zip(mesh.polygons, colors):
        f.material_index = i
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    points.clear()
    faces.clear()
    colors.clear()


# Steel portals, clerestory, strip lights, roof bracing.
block(-3, 0, 8.64, 34, 24, 0.18, 0)
for s in [-1, 1]:
    block(-3, s * 11.8, 3.7, 34, 0.22, 9.6, 0)
    block(-3, s * 11.63, 1.05, 34, 0.16, 4.3, 2)
    block(-3, s * 11.58, 5.3, 34, 0.08, 2.6, 6)
    block(-3, s * 11.52, 5.35, 34, 0.1, 0.07, 0)
    for x in range(-19, 14, 2):
        block(x, s * 11.52, 5.3, 0.1, 0.15, 2.8, 0)
    block(-3 + s * 17, 0, 3.7, 0.16, 24, 9.6, 8)
for x in range(-19, 14, 4):
    for s in [-1, 1]:
        block(x, s * 11.3, 3.7, 0.34, 0.35, 9.6, 1)
        block(x, s * 11.3, 0.5, 0.4, 0.42, 1.12, 3)
    for h in [7.25, 8.25]:
        block(x, 0, h, 0.21, 23, 0.17, 1)
    for j in range(14):
        block(x, (j - 6.5) * 1.6, 7.75, 0.13, 1.89, 0.11, 8, (-1) ** j * 0.5586)
    for y in [-8, -4, 0, 4, 8]:
        block(x, y, 7.01, 2.86, 0.42, 0.16, 11)
        block(x, y, 6.91, 2.76, 0.34, 0.05, 7)
        for s in [-1, 1]:
            block(x + s, y, 7.56, 0.025, 0.025, 1.18, 8)
for y in [-9.5, -5.5, -1.5, 2.5, 6.5, 10.5]:
    block(-3, y, 7.09, 33, 0.1, 0.13, 2)
for s in [-1, 1]:
    block(-0.36, 6 * s, 0.39, 0.15, 8, 0.97, 1)
    for j in range(16):
        block(-0.46, s * (2.25 + j * 0.49), 0.68, 0.09, 0.22, 0.24, 3)
    for x in [4.35, 8.15, 11]:
        block(x, s * 5.3, -0.069, 0.065, 10, 0.008, 3)
    for j in range(21):
        block(0.12 + j * 0.195, s * 2.36, -0.067, 0.11, 0.12, 0.014, 3)
finish("Hall")
# Storage and picking aisles with two load heights, straps and stock labels.
for y in [4.85, 8.15, -9.2]:
    for n in range(4):
        x = 1.55 + n * 2.73
        for side in [-1, 1]:
            for sign in [-1, 1]:
                block(x + side * 1.3, y + sign * 0.57, 2.29, 0.083, 0.085, 4.72, 2)
                block(x + side * 1.3, y + sign * 0.57, 0.16, 0.13, 0.13, 0.43, 3)
        for h in [0.09, 1.55, 3.02]:
            for sign in [-1, 1]:
                block(x, y + sign * 0.56, h, 2.62, 0.105, 0.14, 3)
                block(x - 0.94, y + sign * 0.62, h, 0.32, 0.017, 0.092, 7)
            for lane in [-1, 1]:
                if (n + lane + int(y)) % 5 == 0 and h > 2:
                    continue
                cx = x + lane * 0.62
                block(cx, y, h + 0.136, 1.16, 1.04, 0.13, 4)
                for row in range(2):
                    for col in [-1, 1]:
                        z = h + 0.47 + row * 0.54
                        block(cx + col * 0.28, y, z, 0.55, 0.96, 0.526, 5 if (row + n) % 3 else 10)
                        block(cx + col * 0.28, y, z, 0.048, 0.98, 0.542, 4)
                        block(cx + col * 0.28 + 0.134, y - 0.487, z + 0.074, 0.15, 0.012, 0.108, 0)
for i in range(2):
    y = 3.18 + i * 0.62
    for x in [3.4, 6.5, 9.5]:
        block(x, y, 0.29, 0.094, 0.11, 0.72, 1)
    block(6.55, y, 0.68, 6.5, 0.095, 0.168, 2)
for i in range(45):
    block(3.4 + i * 0.142, 3.49, 0.692, 0.123, 0.54, 0.09, 8)
for i in range(5):
    x = 4.2 + i * 1.09
    block(x, 3.5, 0.96, 0.54, 0.42, 0.424, 5)
    block(x, 3.5, 0.96, 0.048, 0.425, 0.43, 10)
finish("Racks")
# Parked vehicles are visual context outside the active shuttle envelope.
for y, length, paint in [(6.4, 6.2, 2), (-9, 4.45, 9)]:
    x = -0.65 - length / 2
    block(x, y, -0.12, length, 2.42, 0.24, 1)
    block(x, y, 1.14, length, 2.36, 2.27, 0)
    for s in [-1, 1]:
        block(x, y + s * 1.194, 0.54, length, 0.055, 0.28, paint)
        block(x, y + s * 1.195, 2.21, length, 0.056, 0.08, 8)
        for j in range(10):
            block(x + (j - 4.5) * length / 10, y + s * 1.192, 1.4, 0.03, 0.034, 1.44, 8)
    x -= length / 2 + 1.02
    block(x, y, 0.28, 1.92, 2.14, 1.7, paint)
    block(x, y, 1.17, 1.82, 2.08, 0.76, 1)
    block(x, y, 1.64, 1.94, 2.18, 0.18, paint)
    for s in [-1, 1]:
        for axle in [x, -1.6, -2.49]:
            bpy.ops.mesh.primitive_cylinder_add(
                vertices=20,
                radius=0.46,
                depth=0.25,
                location=(axle, y + s * 1.05, -0.63),
                rotation=(math.pi / 2, 0, 0),
            )
            bpy.context.object.data.materials.append(materials[11])
            bpy.ops.mesh.primitive_cylinder_add(
                vertices=16,
                radius=0.24,
                depth=0.04,
                location=(axle, y + s * 1.19, -0.63),
                rotation=(math.pi / 2, 0, 0),
            )
            bpy.context.object.data.materials.append(materials[8])
finish("Bays")
stem, parts = "Depot", ["Hall", "Racks", "Bays"]
if "--direct" in sys.argv:
    sys.path.insert(0, str(root / "tools"))
    from vr_dock import build

    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    build(block, finish)
    stem, parts = "VrDock", ["Liner", "Workshop"]
target = root / "local-data" / (stem + ".blend")
target.parent.mkdir(exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=str(target))
bpy.context.view_layer.update()
with (root / f"unity/Assets/Resources/{stem}.bytes").open("wb") as fp:
    fp.write(struct.pack("<II", 0x314D5A5A, len(parts)))
    for name in parts:
        vertices = bytearray()
        indices = []
        for obj in bpy.context.scene.objects:
            if obj.name != name and not (name == "Bays" and obj.name.startswith("Cylinder")):
                continue
            mesh = obj.data
            for f in mesh.polygons:
                rgb = bytes.fromhex(palette[materials.index(mesh.materials[f.material_index])])
                n = obj.matrix_world.to_3x3() @ f.normal
                start = len(vertices) // 21
                for ix in f.vertices:
                    p = obj.matrix_world @ mesh.vertices[ix].co
                    vertices.extend(
                        struct.pack(
                            "<fffbbb3sBBB",
                            p.x,
                            p.z,
                            p.y,
                            round(n.x * 127),
                            round(n.z * 127),
                            round(n.y * 127),
                            rgb,
                            36,
                            177,
                            255 if f.material_index == 7 else 0,
                        )
                    )
                for j in range(1, len(f.vertices) - 1):
                    indices.extend((start, start + j + 1, start + j))
        count = len(vertices) // 21
        assert 0 < count < 65536
        fp.write(
            bytes([len(name)]) + name.encode() + struct.pack("<ii", count, len(indices)) + vertices
        )
        fp.write(struct.pack("<" + "H" * len(indices), *indices))
        print(name, count, len(indices) // 3)
