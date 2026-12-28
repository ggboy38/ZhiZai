"""Two-stage pallet and trailer planning. All dimensions in mm, masses in g."""

from random import Random
from typing import Annotated

from pydantic import Field, model_validator

from app.planning import StrictModel

Dim = Annotated[int, Field(gt=0, le=30000)]
Mass = Annotated[int, Field(gt=0, le=100000000)]


class Box(StrictModel):
    code: str = Field(pattern=r"^[A-Za-z0-9][A-Za-z0-9_-]{0,19}$")
    stop: int = Field(ge=1, le=99)
    length: Dim
    width: Dim
    height: Dim
    grams: Mass
    limit: int = Field(default=0, ge=0, le=100000000)
    rotate: bool = False
    vacuum: bool = False


class Pallet(StrictModel):
    length: Dim = 240
    width: Dim = 460
    deck: Dim = 20
    tare: Mass = 1000
    payload: Mass = 12000
    max_height: Dim = 350
    layers: int = Field(default=3, ge=1, le=20)
    fixture: bool = True


class Vehicle(StrictModel):
    length: Dim = 3000
    width: Dim = 1000
    height: Dim = 600
    capacity: Mass = 300000
    count: int = Field(default=1, ge=1, le=50)
    door_width: Dim | None = None
    door_height: Dim | None = None
    gap_x: int = Field(default=60, ge=0, le=1000)
    gap_y: int = Field(default=40, ge=0, le=1000)


class Barrier(StrictModel):
    left: int = Field(ge=1300, le=1900)
    right: int = Field(ge=1300, le=1900)
    low: int = Field(ge=-900, le=1900)
    high: int = Field(ge=-900, le=1900)

    @model_validator(mode="after")
    def valid(self):
        if self.left >= self.right or self.low >= self.high:
            raise ValueError("障碍物边界无效")
        return self


class Order(StrictModel):
    gantry: bool = False
    feed_lane: int = Field(default=0, ge=0, le=3)
    barriers: list[Barrier] = Field(
        default_factory=lambda: [Barrier(left=1480, right=1660, low=220, high=780)], max_length=6
    )
    reference: str = Field(default="trial-1", pattern=r"^[A-Za-z0-9_-]{1,42}$")
    vehicle: Vehicle = Field(default_factory=Vehicle)
    pallet: Pallet = Field(default_factory=Pallet)
    boxes: list[Box] = Field(min_length=1, max_length=500)

    @model_validator(mode="after")
    def valid(self):
        if len({b.code for b in self.boxes}) != len(self.boxes):
            raise ValueError("箱号重复")
        p = self.pallet
        if p.fixture and (p.length, p.width, p.deck) != (240, 460, 20):
            raise ValueError("工位托盘固定为 240 × 460 × 20 mm，请切换通用模式")
        if self.feed_lane and not self.gantry:
            raise ValueError("六轴通道只适用于龙门联机订单")
        if self.gantry:
            from app.packing.gantry import qualify

            qualify(self)
        return self


def sample(count, seed=0):
    rng = Random(seed)
    boxes = []
    for i in range(count):
        slot = i % 20
        tier = 0 if slot < 8 else 1 if slot < 16 else 2
        length, width, height = (180 - 10 * tier, 160 - 10 * tier, [110, 100, 80][tier])
        if seed:
            length, width, height = rng.choice(
                [
                    [(180, 160, 110), (180, 160, 100), (180, 150, 110), (170, 160, 110)],
                    [(170, 150, 100), (160, 150, 100), (170, 140, 100), (170, 150, 90)],
                    [(160, 140, 80), (150, 140, 80), (160, 130, 80), (150, 130, 90)],
                ][tier]
            )
        boxes.append(
            Box(
                code=f"S{1 + i // 20 % 5}-{i + 1:04}",
                stop=1 + i // 20 % 5,
                length=length,
                width=width,
                height=height,
                grams=3000 - 1000 * tier,
                limit=[3000, 1000, 0][tier],
                vacuum=True,
            )
        )
    return Order(boxes=boxes, vehicle=Vehicle(count=(count + 99) // 100))


def distribution(count, seed):
    """Synthetic outbound mix. No ordering or nesting guarantees across SKUs."""
    rng = Random(seed)
    catalog = []
    for i in range(32):
        length = rng.randrange(28, 71) * 10
        width = rng.randrange(21, 50) * 10
        h = rng.randrange(16, 43) * 10
        mass = rng.randrange(16, 97) * 250
        catalog.append((length, width, h, mass, rng.choice([0, 15000, 30000, 45000]), i % 4 != 0))
    boxes = []
    for i in range(count):
        sku = rng.randrange(len(catalog))
        l, w, h, g, limit, turn = catalog[sku]
        boxes.append(
            Box(
                code=f"K{sku + 1:02}-{i + 1:04}",
                stop=rng.randint(1, 7),
                length=l,
                width=w,
                height=h,
                grams=g,
                limit=limit,
                rotate=turn,
            )
        )
    return Order(
        boxes=boxes,
        pallet=Pallet(
            fixture=False,
            length=1200,
            width=1000,
            deck=140,
            tare=25000,
            payload=900000,
            max_height=1600,
            layers=5,
        ),
        vehicle=Vehicle(length=9200, width=2440, height=2450, capacity=9000000, count=10),
    )


def grid(v, p):
    # Identical pallet footprints, full longitudinal aisles through a centred door.
    dx, dy = p.length + v.gap_x, p.width + v.gap_y
    return v.length // dx, min(v.width, v.door_width or v.width) // dy, dx, dy


def pack_stop(boxes, p, height, max_load, priority, allowed):
    """Guillotine-free corner candidates for the floor, centred support chains above it."""
    todo = sorted(boxes, key=lambda b: (-priority(b), -b.grams, -b.length * b.width, b.code))
    while todo:
        items = []
        corners = {(0, 0)}
        mass = 0
        floors = []
        while todo:
            chosen = None
            for b in todo:
                if b.grams + mass > max_load or b.height > height:
                    continue
                if p.fixture:
                    if len(floors) == 2:
                        break
                    x = (p.length - b.length) / 2
                    y = 110 + 240 * len(floors) - b.width / 2
                    chosen = (b, x, y, b.length, b.width, False)
                else:
                    for x, y in sorted(corners, key=lambda pt: (pt[1], pt[0]))[:128]:
                        for l, w, r in allowed[b.code]:
                            if x + l > p.length or y + w > p.width:
                                continue
                            if all(
                                x + l <= a or a + u <= x or y + w <= c or c + v <= y
                                for a, c, u, v in floors
                            ):
                                chosen = (b, x, y, l, w, r)
                                break
                        if chosen:
                            break
                if chosen:
                    break
            if chosen is None:
                break
            b, x, y, l, w, r = chosen
            floors.append((x, y, l, w))
            corners.discard((x, y))
            corners.update([(x + l, y), (x, y + w)])
            z = p.deck
            parent = ""
            headroom = max_load - mass
            column = len(floors) - 1
            layers = min(p.layers, 3) if p.fixture else p.layers
            for layer in range(1, layers + 1):
                todo.remove(b)
                items.append(
                    {
                        "code": b.code,
                        "x": x,
                        "y": y,
                        "z": z,
                        "length": l,
                        "width": w,
                        "height": b.height,
                        "grams": b.grams,
                        "rotated": r,
                        "support": parent,
                        "layer": layer,
                        "column": column,
                    }
                )
                mass += b.grams
                z += b.height
                parent = b.code
                headroom = min(headroom - b.grams, b.limit)
                if layer == layers or headroom <= 0:
                    break
                choices = []
                for c in todo:
                    if c.grams > headroom or c.height + z > height + p.deck:
                        continue
                    if p.fixture and c.grams > b.grams:
                        continue
                    for ll, ww, turn in allowed[c.code]:
                        if ll <= l and ww <= w:
                            choices.append(
                                (
                                    (c.grams >= b.grams, -c.grams, -ll * ww, turn, c.code),
                                    c,
                                    ll,
                                    ww,
                                    turn,
                                )
                            )
                if not choices:
                    break
                _, b, ll, ww, r = min(choices, key=lambda a: a[0])
                x += (l - ll) / 2
                y += (w - ww) / 2
                l, w = ll, ww
        if not items:
            raise ValueError("无法生成有效托盘")
        yield {
            "stop": boxes[0].stop,
            "items": items,
            "grams": mass + p.tare,
            "height": max(a["z"] + a["height"] for a in items),
        }


def rotations(b):
    yield b.length, b.width, False
    if b.rotate and b.length != b.width:
        yield b.width, b.length, True


def eligible(p, items, by_code):
    if not p.fixture or not 3 <= len(items) <= 6:
        return False
    for k in range(2):
        col = [a for a in items if a["column"] == k]
        if sum(a["grams"] for a in col) > 6000 or sum(a["grams"] for a in col[1:]) > 4000:
            return False
    return all(
        by_code[a["code"]].vacuum
        and not a["rotated"]
        and 100 <= a["width"] <= 160
        and 100 <= a["length"] <= 180
        and 80 <= a["height"] <= 110
        and 1000 <= a["grams"] <= 3000
        and a["grams"] % 1000 == 0
        and all(a[d] % 10 == 0 for d in ("width", "length", "height"))
        for a in items
    )


def summary(pallets, p):
    grams = sum(t["grams"] for t in pallets)
    center = None
    if grams:
        moments = [0.0, 0.0, 0.0]
        for t in pallets:
            for i, (delta, span) in enumerate(zip(["x", "y", "z"], ["length", "width", "height"])):
                start = t.get(delta, 0)
                moments[i] += p.tare * (start + [p.length, p.width, p.deck][i] / 2)
                moments[i] += sum(b["grams"] * (start + b[delta] + b[span] / 2) for b in t["items"])
        center = [round(m / grams, 3) for m in moments]
    return {
        "grams": grams,
        "center": center,
        "boxes": sum(len(t["items"]) for t in pallets),
        "pallets": len(pallets),
    }


def timeline(loaded, p):
    left = loaded.copy()
    steps = [dict(stop=0, unload=[], **summary(left, p))]
    for stop in sorted({t["stop"] for t in loaded}):
        unload = []
        for t in reversed(loaded):
            if t["stop"] != stop:
                continue
            if any(u["x"] > t["x"] and abs(u["y"] - t["y"]) < p.width for u in left):
                raise ValueError("尾门路径被遮挡")
            unload.append(t["id"])
            left.remove(t)
        steps.append(dict(stop=stop, unload=unload, **summary(left, p)))
    return steps


def layout(o, priority, allowed):
    v, p = o.vehicle, o.pallet
    rows, cols, dx, dy = grid(v, p)
    if o.gantry:
        from app.packing.gantry import deck_limit, uses_rail

        height = deck_limit(o) - p.deck
    else:
        height = min(p.max_height, v.height, v.door_height or v.height) - p.deck
    max_load = min(p.payload, v.capacity - p.tare)
    groups = {}
    missing = []
    by_code = {b.code: b for b in o.boxes}
    for b in o.boxes:
        why = ""
        if not rows * cols:
            why = "托盘、间隙或门宽超限"
        elif b.grams > max_load:
            why = "单箱超载"
        elif b.height > height:
            why = "含托超过可用高度（已预留 30 mm）" if o.gantry else "托板加货高超过限高"
        elif p.fixture and (b.length > p.length or b.width > 220):
            why = "超过双列工位尺寸"
        elif o.gantry and o.feed_lane == 3 and uses_rail(b):
            why = "六轴交接通道封闭，禁止派发"
        elif not allowed[b.code]:
            why = "龙门通道受阻，允许的纸箱朝向均无法通过"
        elif not any(l <= p.length and w <= p.width for l, w, _ in allowed[b.code]):
            why = "底面超界"
        if why:
            missing.append({"code": b.code, "reason": why})
        else:
            groups.setdefault(b.stop, []).append(b)
    pallets = []
    fleet = []
    for stop in sorted(groups, reverse=True):
        formed = list(pack_stop(groups[stop], p, height, max_load, priority, allowed))
        for t in sorted(formed, key=lambda a: -a["grams"]):
            for truck in fleet:
                if (
                    len(truck) < rows * cols
                    and sum(a["grams"] for a in truck) + t["grams"] <= v.capacity
                ):
                    break
            else:
                if len(fleet) >= v.count:
                    missing.extend(
                        {"code": b["code"], "reason": "现有车次无剩余承载或托位"}
                        for b in t["items"]
                    )
                    continue
                truck = []
                fleet.append(truck)
            row, col = divmod(len(truck), cols)
            t.update(
                x=(v.length - rows * dx + v.gap_x) / 2 + row * dx,
                y=(v.width - cols * dy + v.gap_y) / 2 + col * dy,
                truck=len(fleet) if not truck else truck[0]["truck"],
                id=f"T{len(pallets) + 1:03}",
                robot=eligible(p, t["items"], by_code),
            )
            truck.append(t)
            pallets.append(t)
    routes = [{"truck": i + 1, "steps": timeline(t, p)} for i, t in enumerate(fleet)]
    return {"pallets": pallets, "missing": missing, "routes": routes}


def solve(o):
    scores = []
    allowed = {b.code: list(rotations(b)) for b in o.boxes}
    if o.gantry:
        from app.packing.gantry import reachable

        sizes = {(l, w) for choices in allowed.values() for l, w, _ in choices}
        valid = {(l, w) for l, w in sizes if reachable(o, l, w)}
        for code, choices in allowed.items():
            allowed[code] = [choice for choice in choices if choice[:2] in valid]

    def score(plan):
        return (
            len(plan["missing"]),
            len(plan["routes"]),
            len(plan["pallets"]),
            sum(len(t["items"]) for t in plan["pallets"] if not t["robot"] and not o.gantry),
            max(
                (
                    abs(s["center"][1] - o.vehicle.width / 2)
                    for r in plan["routes"]
                    for s in r["steps"]
                    if s["center"]
                ),
                default=0,
            ),
        )

    for name, fn in [
        ("重件优先", lambda b: b.grams),
        ("底面优先", lambda b: b.length * b.width),
        ("承载优先", lambda b: b.limit),
    ]:
        candidate = layout(o, fn, allowed)
        candidate["strategy"] = name
        scores.append(candidate)
    best = min(scores, key=score)
    best["comparison"] = [{"strategy": r["strategy"], "score": score(r)} for r in scores]
    verify(o, best)
    return best


def verify(o, result):
    """Rebuild constraints from the emitted geometry, without using the packer's free spaces."""
    from app.packing.audit import validate

    validate(o, result)
