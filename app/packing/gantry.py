"""Portal-1. Coordinates in mm, joint trace quantised to 0.5 mm / 0.5 degree."""

from heapq import heappop, heappush
from itertools import product
from typing import Literal

from pydantic import Field

from app.planning import StrictModel

VERSION = "portal-1"
HOME = (2450, 500, 260, 0, 0, 0)
LIMITS = ((50, 2750), (-430, 1430), (100, 2300), (0, 90), (-800, 800), (-13000, 0))


class Receipt(StrictModel):
    version: Literal["portal-1"]
    values: list[int] = Field(min_length=1, max_length=100000)


def route(start, goal, walls):
    """Rectilinear A* on obstacle boundaries in payload configuration space."""
    xs = {start[0], goal[0]}
    ys = {start[1], goal[1]}
    for l, b, r, t in walls:
        xs.update((l, r))
        ys.update((b, t))

    def blocked(p, q):
        return any(
            min(p[0], q[0]) < r
            and max(p[0], q[0]) > l
            and min(p[1], q[1]) < t
            and max(p[1], q[1]) > b
            for l, b, r, t in walls
        )

    nodes = {
        p
        for p in product(xs, ys)
        if 50 <= p[0] <= 2750 and -430 <= p[1] <= 1430 and not blocked(p, p)
    }

    def dist(a, b):
        return abs(a[0] - b[0]) + abs(a[1] - b[1])

    queue = [(dist(start, goal), 0, start)]
    cost = {start: 0}
    prev = {}
    while queue:
        _, g, p = heappop(queue)
        if g != cost[p] or p not in nodes:
            continue
        if p == goal:
            path = []
            while p != start:
                path.append(p)
                p = prev[p]
            return path[::-1]
        for n in nodes:
            if (n[0] != p[0] and n[1] != p[1]) or blocked(n, p):
                continue
            new = g + dist(n, p)
            if new < cost.get(n, float("inf")):
                cost[n] = new
                prev[n] = p
                heappush(queue, (new + dist(n, goal), new, n))
    raise ValueError("载货路径封闭，禁止下发")


def expanded_walls(o, length, width):
    x, y = length / 2 + 30, width / 2 + 30
    return [(b.left - x, b.low - y, b.right + x, b.high + y) for b in o.barriers]


def reachable(o, length, width):
    # Every wall starts at x >= 1300. The whole 1200 mm pallet is on its clear side.
    try:
        route((2450, 500), (600, 500), expanded_walls(o, length, width))
    except ValueError:
        return False
    return True


def uses_rail(b):
    return b.grams <= 6000 and b.length <= 550 and b.width <= 480 and b.height <= 340


def deck_limit(o):
    """Maximum laden pallet height in mm. The clearance applies only to the opening."""
    vehicle = o.vehicle
    aperture = min(vehicle.height, vehicle.door_height or vehicle.height)
    return min(o.pallet.max_height, 1600, aperture - 30)


def qualify(o):
    p, v = o.pallet, o.vehicle
    if p.fixture or (p.length, p.width, p.deck) != (1200, 1000, 140):
        raise ValueError("龙门工位要求 1200 × 1000 × 140 mm 通用托盘")
    if v.length > 12000 or v.width > 2600 or v.gap_x < 40 or v.gap_y < 40:
        raise ValueError("车体超出移载行程或托位间隙不足 40 mm")
    for b in o.boxes:
        if (
            not b.vacuum
            or b.grams > 25000
            or not (160 <= b.length <= 700 and 160 <= b.width <= 700 and 80 <= b.height <= 450)
        ):
            raise ValueError(
                b.code + " 未获吸取许可或超过 25 kg、160–700 mm 底面、80–450 mm 箱高限制"
            )


def make_job(o, result, index):
    t = result["pallets"][index]
    v = o.vehicle
    dx = t["x"] - v.length - 400
    dy = t["y"] + 500 - v.width / 2
    if t["grams"] > 925000 or t["height"] > deck_limit(o):
        raise ValueError("整托超过移载限高或额定质量")
    if abs(dy) + 520 > min(v.width, v.door_width or v.width) / 2 or dx + 1200 > -400 or t["x"] < 20:
        raise ValueError("整托超出车厢或门框")
    for before in result["pallets"][:index]:
        if (
            before["truck"] == t["truck"]
            and abs(before["y"] - t["y"]) < 1040
            and before["x"] + 1240 > t["x"]
        ):
            raise ValueError("移载路径与在车托盘冲突")
    moves = []
    joints = list(HOME)

    def move(axis, end, op="move"):
        if not LIMITS[axis][0] <= end <= LIMITS[axis][1] or 2 * end != int(2 * end):
            raise ValueError("关节超程或目标精度不支持")
        if joints[axis] != end or op != "move":
            moves.append(
                {
                    "axis": axis,
                    "end": int(end * 2),
                    "target": int(2 * (2400 - end if axis == 2 else end)),
                    "op": op,
                }
            )
            joints[axis] = end

    items = sorted(t["items"], key=lambda a: (a["layer"], a["column"]))
    top = 140
    detours = 0
    paths = []
    for a in items:
        h, l, w = a["height"], a["length"], a["width"]
        gx, gy = a["x"] + l / 2, a["y"] + w / 2
        # Rotation only above the feed table. Its swept radius is below 495 mm.
        move(2, 2400 - 400 - h)
        move(2, joints[2], "grip")
        level = max(400, top) + 50 + h
        move(2, 2400 - level)
        if a["rotated"]:
            move(3, 90)
        walls = expanded_walls(o, l, w)
        path = route((2450, 500), (gx, gy), walls)
        detours += int(len(path) > 2)
        paths.append({"code": a["code"], "height": level, "points": [(2450, 500), *path]})
        for x, y in path:
            move(0, x)
            move(1, y)
        move(2, 2400 - a["z"] - h)
        move(2, joints[2], "release")
        top = max(top, a["z"] + h)
        move(2, HOME[2])
        move(3, 0)
        move(0, HOME[0])
        move(1, HOME[1])
    move(4, dy)
    move(5, dx, "dock")
    return {
        "version": VERSION,
        "pallet": t["id"],
        "truck": t["truck"],
        "items": items,
        "moves": moves,
        "detours": detours,
        "paths": paths,
        "dx": dx,
        "dy": dy,
    }


def trace(job):
    """Expected encoder readings for the single moving axis, including vacuum dwell."""
    q = [a * 2 for a in HOME]
    values = []
    for m in job["moves"]:
        k = m["axis"]
        target = m["end"]
        if m["op"] in ("grip", "release"):
            values.extend([q[k]] * 9)
            continue
        speed = 0
        limit, increment = (6, 1) if k == 3 else (80, 8)
        while q[k] != target:
            d = target - q[k]
            speed = min(speed + increment, limit)
            while speed > increment and speed * (speed + increment) // (2 * increment) > abs(d):
                speed -= increment
            q[k] += (1 if d > 0 else -1) * min(abs(d), speed)
            values.append(q[k])
    if len(values) > 100000:
        raise ValueError("单托轨迹过长")
    return values
