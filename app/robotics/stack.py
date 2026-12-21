"""Bounded palletizing search, using integer millimetres and kilograms.

A staging pallet is independent of the truck layout. Slot indices refer to
the confirmed manifest, never to the order chosen by the search.
"""

from math import hypot

from app.robotics.audit import rotate

VERSION = "stack-1"
LIMITS = {
    "layers": 3,
    "column_kg": 6,
    "top_load_kg": 4,
    "clearance_mm": 30,
    "max_height_mm": 330,
    "max_box_kg": 3,
    "feed_slots": 6,
}
BARRIER = {"center": [0, 0.12, 0.4], "size": [0.04, 0.24, 0.2]}
# Centres of the physical roller bed and pallet fixtures.
FEED = [(-520 + 180 * i, z) for z in (295, 495) for i in range(3)]
BAYS = [(220, 400), (460, 400)]


def fits(base, upper):
    return all(base[key] >= upper[key] for key in ("kg", "width", "length", "stop"))


def solve(boxes):
    """Exhaustive branch-and-bound over slot order and column assignment.

    Minimize peak height, mass imbalance, then predicted lift/transfer length.
    A prefix height exceeding the incumbent cannot improve on it.
    """
    if not 3 <= len(boxes) <= 6:
        return None, "COUNT_OUT_OF_RANGE"
    for b in boxes:
        if not (
            1 <= b["kg"] <= 3
            and 10 <= b["width"] <= 16
            and 10 <= b["length"] <= 18
            and 8 <= b["height"] <= 11
        ):
            return None, "BOX_LIMIT:" + b["code"]

    stacks = [[], []]
    heights = [0, 0]
    masses = [0, 0]
    path = []
    best = None
    solution = None
    states = 0

    def visit(remaining, last, cost):
        nonlocal best, solution, states
        states += 1
        if best is not None and max(heights) > best[0]:
            return
        if not remaining:
            score = (max(heights), abs(masses[0] - masses[1]), round(cost))
            if best is None or score < best:
                best = score
                solution = path.copy()
            return
        for index in remaining:
            b = boxes[index]
            h = 10 * b["height"]
            x, z = FEED[index]
            # Clearance is above the tallest settled box, the fence and
            # the target support, including the suspended box itself.
            travel = max(240, *heights) + h + LIMITS["clearance_mm"]
            for slot, stack in enumerate(stacks):
                if len(stack) >= 3 or masses[slot] + b["kg"] > 6:
                    continue
                if stack and (
                    not fits(stack[-1], b) or masses[slot] - stack[0]["kg"] + b["kg"] > 4
                ):
                    continue
                gx, gz = BAYS[slot]
                top = heights[slot] + h
                # Cartesian waypoint path, including empty return and retreat.
                dx, dy, dz = last
                length = (
                    hypot(x - dx, z - dz, travel - dy) + 2 * (travel - h) + hypot(gx - x, gz - z)
                )
                length += (travel - top) * 2
                path.append(
                    {
                        "code": b["code"],
                        "kg": b["kg"],
                        "stop": b["stop"],
                        "source": index,
                        "column": slot,
                        "layer": len(stack) + 1,
                        "support": stack[-1]["code"] if stack else "",
                        "travel_mm": travel,
                        "size": [b["width"] / 100, h / 1000, b["length"] / 100],
                        "feed": [x / 1000, h / 2000, z / 1000],
                        "goal": [gx / 1000, (top - h / 2) / 1000, gz / 1000],
                    }
                )
                stack.append(b)
                heights[slot] += h
                masses[slot] += b["kg"]
                visit(tuple(k for k in remaining if k != index), (gx, travel, gz), cost + length)
                masses[slot] -= b["kg"]
                heights[slot] -= h
                stack.pop()
                path.pop()

    visit(tuple(range(len(boxes))), (0, 395, 460), 0)
    if not solution:
        return None, "NO_STABLE_STACK"
    return {
        "targets": solution,
        "states": states,
        "peak_mm": best[0],
        "imbalance_kg": best[1],
        "estimated_mm": best[2],
    }, ""


def describe_stack(request, snapshot):
    result, error = solve(snapshot["plan"]["boxes"])
    return dict(
        **request.model_dump(),
        task_id=request.key,
        version=VERSION,
        status="READY" if result else "UNREACHABLE_TARGET",
        reason=error,
        barrier=BARRIER,
        limits=LIMITS,
        **(result or {"targets": []}),
    )


def audit_load(items, positions, index, p, *, release):
    """Check the held box against the physical scene at reported ticks."""
    item = items[index]
    axes = [rotate(p[3:], v) for v in ((1, 0, 0), (0, 1, 0), (0, 0, 1))]
    half = [
        sum(abs(axis[j]) * d for axis, d in zip(axes, item["size"], strict=True)) / 2
        for j in range(3)
    ]

    def overlaps(center, size):
        return all(abs(p[j] - center[j]) < half[j] + size[j] / 2 - 0.0001 for j in range(3))

    if (
        p[1] - half[1] < -0.0001
        or overlaps(BARRIER["center"], BARRIER["size"])
        or overlaps([0, 0.115, 0], [0.13, 0.23, 0.13])
    ):
        raise ValueError("载荷侵入工作台、底座或挡板")
    for j, b in enumerate(items):
        if j != index and overlaps(positions[j], b["size"]):
            raise ValueError("货箱重叠")
    if not release:
        return
    if max(abs(p[j] - item["goal"][j]) for j in range(3)) > 0.001 or max(map(abs, p[3:6])) > 0.0003:
        raise ValueError("堆叠落位偏差超限")
    top = 0
    if item["support"]:
        k = next(k for k, b in enumerate(items) if b["code"] == item["support"])
        if k >= index:
            raise ValueError("支撑箱尚未落位")
        base = items[k]["size"]
        top = positions[k][1] + base[1] / 2
        if any(abs(p[j] - positions[k][j]) + half[j] > base[j] / 2 + 0.00015 for j in (0, 2)):
            raise ValueError("支撑面积不足")
    if abs(p[1] - half[1] - top) > 0.00015:
        raise ValueError("货箱未接触支撑面")
