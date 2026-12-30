"""Independent geometry audit for the mobile R6 simulator, in millimetres."""

from typing import Literal

from pydantic import Field

from app.planning import StrictModel


class Placement(StrictModel):
    code: str = Field(pattern=r"^[A-Za-z0-9][A-Za-z0-9_-]{0,19}$")
    slot: int = Field(ge=0)
    bottom: int = Field(ge=0)
    length: int = Field(ge=160, le=550)
    width: int = Field(ge=160, le=480)
    height: int = Field(ge=80, le=340)
    grams: int = Field(gt=0, le=6000)
    limit: int = Field(ge=0, le=100000000)
    stop: int = Field(ge=1, le=99)


class Trial(StrictModel):
    truck: int = Field(ge=1)
    scenario: Literal[0, 1, 3]
    items: list[Placement] = Field(min_length=1, max_length=500)


def audit(order, result, report, done):
    v = order.vehicle
    lanes, rows = v.width // 600, (v.length - 620) // 600 + 1
    trays = [p for p in result["pallets"] if p["truck"] == report.truck and p["id"] not in done]
    if not trays or not lanes:
        raise ValueError("车次或车宽无效")
    expected = {b["code"] for p in trays for b in p["items"]}
    source = {b.code: b for b in order.boxes}
    seen, stacks, front = set(), {}, {}
    mass = modified = 0
    for a in report.items:
        if a.code in seen or a.slot >= lanes * rows or (report.scenario == 1 and a.slot == 0):
            raise ValueError("箱号重复或落点无效")
        seen.add(a.code)
        if a.code in source:
            original = source[a.code]
            if a.code not in expected or not original.vacuum:
                raise ValueError("该货箱不属于本车未完成任务")
            modified += any(
                getattr(a, field) != getattr(original, field)
                for field in ("length", "width", "height", "grams", "limit", "stop")
            )
        else:
            modified += 1
        mass += a.grams
        row, col = divmod(a.slot, lanes)
        if col in front and (row < front[col].slot // lanes or a.stop > front[col].stop):
            raise ValueError("装卸顺序冲突")
        front[col] = a
        stack = stacks.setdefault(a.slot, [])
        if a.bottom != sum(b.height for b in stack) or len(stack) >= 3:
            raise ValueError("悬空、重叠或超过层数")
        if a.bottom + a.height > min(1360, v.height - 380) or mass > v.capacity:
            raise ValueError("超高或超载")
        load = a.grams
        for b in reversed(stack):
            if b.limit < load or b.grams < a.grams or b.width < a.width or b.length < a.length:
                raise ValueError("支撑面或承压不足")
            load += b.grams
        stack.append(a)
    return {
        "truck": report.truck,
        "count": len(seen),
        "layers": max(map(len, stacks.values())),
        "columns": len(front),
        "grams": mass,
        "modified": modified,
        "remaining": len(expected - seen),
    }
