"""Revise a confirmed gantry plan by swapping unfinished tray slots."""

from copy import deepcopy

from app.packing import timeline
from app.packing.audit import validate


def lateral(order, result):
    """Lateral centre-of-gravity offset at every non-empty route step, in mm."""
    half = order.vehicle.width / 2
    points = []
    for route in result["routes"]:
        for step in route["steps"]:
            if step["center"] is not None:
                points.append(
                    {
                        "truck": route["truck"],
                        "stop": step["stop"],
                        "offset": round(abs(step["center"][1] - half), 3),
                    }
                )
    return {"points": points, "max": max((p["offset"] for p in points), default=0.0)}


def revise(order, result, swaps, frozen):
    """Swap same-row unfinished trays, rebuild routes and re-verify every movement."""
    from app.packing.gantry import make_job, trace

    updated = deepcopy(result)
    pallets = updated["pallets"]
    ids = {p["id"]: i for i, p in enumerate(pallets)}
    changes = []
    for first, second in swaps:
        if first not in ids or second not in ids:
            raise ValueError("未知托号")
        if first == second:
            raise ValueError("不能与自身交换")
        if first in frozen or second in frozen:
            raise ValueError("已完成托盘不可调整")
        a, b = ids[first], ids[second]
        pa, pb = pallets[a], pallets[b]
        if pa["truck"] != pb["truck"]:
            raise ValueError("只能在同一车内交换托位")
        if abs(pa["x"] - pb["x"]) > 1e-6:
            raise ValueError("首版只允许同一排左右互换")
        from_a, from_b = [pa["x"], pa["y"]], [pb["x"], pb["y"]]
        pa["x"], pa["y"], pb["x"], pb["y"] = pb["x"], pb["y"], pa["x"], pa["y"]
        changes.append(
            {
                "first": first,
                "second": second,
                "from": [from_a, from_b],
                "to": [[pa["x"], pa["y"]], [pb["x"], pb["y"]]],
            }
        )
    if all(a["y"] == b["y"] for a, b in zip(pallets, result["pallets"], strict=True)):
        raise ValueError("托位没有变化")
    for route in updated["routes"]:
        fleet = [p for p in pallets if p["truck"] == route["truck"]]
        route["steps"] = timeline(fleet, order.pallet)
    selected = next(row for row in updated["comparison"] if row["strategy"] == updated["strategy"])
    selected["score"] = [*selected["score"][:4], lateral(order, updated)["max"]]
    validate(order, updated)
    if order.gantry:
        for i, pallet in enumerate(pallets):
            job = make_job(order, updated, i)
            trace(job)
            pallet["paths"] = job["paths"]
    return updated, changes
