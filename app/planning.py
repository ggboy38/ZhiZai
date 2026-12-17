"""Evaluate rear-door removal for independent lanes of single-layer cargo."""

from itertools import groupby, permutations
from math import factorial

from pydantic import BaseModel, ConfigDict, Field, model_validator


class StrictModel(BaseModel):
    model_config = ConfigDict(extra="forbid", strict=True)


class Box(StrictModel):
    code: str = Field(pattern=r"^[A-Za-z0-9][A-Za-z0-9_-]{0,19}$")
    stop: int = Field(ge=1, le=99)
    kg: int = Field(ge=1, le=50000)
    length: int = Field(ge=1, le=2000)
    width: int = Field(ge=1, le=400)
    height: int = Field(ge=1, le=500)
    lane: int = Field(ge=1, le=3)


class Order(StrictModel):
    length: int = Field(ge=1, le=2000)
    width: int = Field(ge=1, le=400)
    height: int = Field(ge=1, le=500)
    capacity: int = Field(ge=1, le=100000)
    lanes: int = Field(ge=1, le=3)
    boxes: list[Box] = Field(min_length=1, max_length=60)

    @model_validator(mode="after")
    def validate_load(self):
        used = [0] * self.lanes
        codes = set()
        for box in self.boxes:
            if box.code in codes:
                raise ValueError(f"箱号 {box.code} 重复")
            codes.add(box.code)
            if box.lane > self.lanes:
                raise ValueError(f"{box.code} 所在通道超出车厢设置")
            if box.width * self.lanes > self.width or box.height > self.height:
                raise ValueError(f"{box.code} 超过通道宽度或车厢高度")
            used[box.lane - 1] += box.length
            if used[box.lane - 1] > self.length:
                raise ValueError(
                    f"通道 {box.lane} 放入 {box.code} 后超长 {used[box.lane - 1] - self.length} cm"
                )
        mass = sum(b.kg for b in self.boxes)
        if mass > self.capacity:
            raise ValueError(f"超出额定载重 {mass - self.capacity} kg")
        return self


def evaluate(order: Order, sequence):
    mass = sum(b.kg for b in sequence)
    volume = sum(b.length * b.width * b.height for b in sequence)
    positions = []
    stops = sorted({b.stop for b in sequence})
    timeline = {s: [] for s in stops}
    moment2 = 0
    for lane, group in groupby(sorted(sequence, key=lambda b: b.lane), key=lambda b: b.lane):
        row = list(group)
        cursor = 0
        for box in row:
            positions.append({**box.model_dump(), "x": cursor})
            moment2 += box.kg * (2 * cursor + box.length)
            cursor += box.length
        for stop in stops:
            remaining = sum(box.stop == stop for box in row)
            parked = []
            while remaining:
                box = row.pop()
                if box.stop == stop:
                    action = "卸货"
                    remaining -= 1
                else:
                    action = "暂移"
                    parked.append(box)
                timeline[stop].append({"lane": lane, "code": box.code, "action": action})
            # Reinsert in reverse removal order, at the original marked positions.
            for box in reversed(parked):
                row.append(box)
                timeline[stop].append({"lane": lane, "code": box.code, "action": "放回"})
    events = [{"stop": s, **event} for s, group in timeline.items() for event in group]
    return {
        "boxes": positions,
        "events": events,
        "kg": mass,
        "utilization": round(100 * volume / (order.length * order.width * order.height), 2),
        "center": round(moment2 / (2 * mass), 3),
        "offset": round(abs(moment2 - order.length * mass) / (2 * mass), 3),
        "moves": sum(e["action"] == "暂移" for e in events),
    }


def analyze(order: Order):
    initial = evaluate(order, order.boxes)
    if order.lanes == 1 and len(order.boxes) <= 8:
        # Integer moments keep the dominance test independent of display rounding.
        best = {}
        mass = initial["kg"]
        for seq in permutations(order.boxes):
            seen = set()
            moves = cursor = moment2 = 0
            for box in seq:
                moves += sum(s < box.stop for s in seen)
                seen.add(box.stop)
                moment2 += (2 * cursor + box.length) * box.kg
                cursor += box.length
            delta = abs(moment2 - mass * order.length)
            if moves not in best or delta < best[moves][0]:
                best[moves] = (delta, seq)
        options = []
        min_delta = float("inf")
        for _, (delta, seq) in sorted(best.items()):
            if delta < min_delta:
                options.append(evaluate(order, seq))
                min_delta = delta
        return {"initial": initial, "options": options, "examined": factorial(len(order.boxes))}
    sorted_load = sorted(order.boxes, key=lambda b: (b.lane, -b.stop))
    return {"initial": initial, "options": [evaluate(order, sorted_load)], "examined": 0}
