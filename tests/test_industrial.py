"""Validate the actual runtime geometry without requiring a Blender or Unity install."""

import io
import math
import struct
from pathlib import Path

import pytest

MODEL = Path(__file__).resolve().parents[1] / "unity/Assets/Resources/Industrial.bytes"
VERTEX = struct.Struct("<3f3b6B")


def read_meshes(model=MODEL, parts=10):
    data = io.BytesIO(model.read_bytes())
    assert data.read(8) == struct.pack("<4sI", b"ZZM1", parts)
    for _ in range(parts):
        name = data.read(data.read(1)[0]).decode("ascii")
        n, count = struct.unpack("<ii", data.read(8))
        assert 3 <= n <= 65535 and 3 <= count <= 300000 and count % 3 == 0
        points = list(VERTEX.iter_unpack(data.read(n * VERTEX.size)))
        assert len(points) == n
        indices = struct.unpack(f"<{count}H", data.read(count * 2))
        assert max(indices) < n
        yield name, points, indices
    assert not data.read()


def test_direct_workshop_geometry():
    meshes = list(read_meshes(MODEL.with_name("VrDock.bytes"), 2))
    assert [name for name, _, _ in meshes] == ["Liner", "Workshop"]
    assert sum(len(idx) // 3 for _, _, idx in meshes) < 18000
    assert all(math.isfinite(x) for _, pts, _ in meshes for v in pts for x in v[:3])


def test_cell_units_and_limits():
    bounds = {}
    triangles = 0
    for name, vertices, indices in read_meshes():
        assert name not in bounds
        assert all(math.isfinite(x) for v in vertices for x in v[:3])
        triangles += len(indices) // 3
        bounds[name] = [(min(c), max(c)) for c in list(zip(*vertices, strict=True))[:3]]
    assert set(bounds) == {"J1", "J2", "J3", "J4", "J5", "J6", "Cell", "Carton", "Barrier", "Room"}
    assert triangles < 80000
    assert MODEL.stat().st_size < 2 * 1024**2
    assert bounds["J1"][1] == pytest.approx((0, 0.218), abs=0.002)
    # Joint housings cover the last few millimetres of the links.
    for key, length in [("J2", 0.43), ("J3", 0.4)]:
        assert length - 0.03 <= bounds[key][2][1] <= length
    assert bounds["J6"][1][0] == pytest.approx(-0.12, abs=0.0001)
    for key, size in [("Carton", (0.16, 0.12, 0.20)), ("Barrier", (0.04, 0.24, 0.20))]:
        assert [hi - lo for lo, hi in bounds[key]] == pytest.approx(size, abs=0.001)


def test_face_orientation():
    # The Blender Z-up to Unity Y-up swap reflects the basis. A missing
    # index reversal leaves hollow shells even when the normals look correct.
    for name, vertices, indices in read_meshes():
        visible = reversed_faces = 0
        for i in range(0, len(indices), 3):
            a, b, c = (vertices[k] for k in indices[i : i + 3])
            x, y, z = (b[j] - a[j] for j in range(3))
            u, v, w = (c[j] - a[j] for j in range(3))
            cross = (y * w - z * v, z * u - x * w, x * v - y * u)
            dot = sum(cross[j] * (a[j + 3] + b[j + 3] + c[j + 3]) for j in range(3))
            visible += dot > 0
            reversed_faces += dot < -1e-10
        assert visible > 0.98 * len(indices) / 3, name
        assert reversed_faces == 0, name
