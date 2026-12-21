"""#4 箱位与逐站回放的业务规则反例回归。

覆盖多通道独立试卸、非连续站号和同箱跨站反复暂移三类反例。
每只箱子的暂移次数用独立计数公式核对，事件顺序按「队尾弹出、站外暂存、逆序装回」核对，
不依赖被测实现自身的中间结果。
"""

from app.planning import Order, evaluate


def box(code, stop, kg, length, lane=1, width=40, height=40):
    return {
        "code": code,
        "stop": stop,
        "kg": kg,
        "length": length,
        "width": width,
        "height": height,
        "lane": lane,
    }


def expected_moves_per_code(order, keep_zeros=False):
    """每只箱子为其前方出现的每个更早站次各暂移一次，按通道独立计算。"""
    lanes = {}
    for b in order["boxes"]:
        lanes.setdefault(b["lane"], []).append(b)
    counts = {}
    for row in lanes.values():
        for i, item in enumerate(row):
            earlier = {b["stop"] for b in row[:i] if b["stop"] < item["stop"]}
            counts[item["code"]] = len(earlier)
    if keep_zeros:
        return counts
    return {k: v for k, v in counts.items() if v}


def actual_moves_per_code(plan):
    counts = {}
    for e in plan["events"]:
        if e["action"] == "暂移":
            counts[e["code"]] = counts.get(e["code"], 0) + 1
    return counts


def plan_of(order):
    parsed = Order(**order)
    return evaluate(parsed, parsed.boxes)


def test_multi_lane_independent_unloading():
    order = {
        "length": 300,
        "width": 120,
        "height": 80,
        "capacity": 900,
        "lanes": 3,
        "boxes": [
            box("A1", 1, 40, 60, lane=1),
            box("A2", 3, 40, 60, lane=1),
            box("B1", 2, 40, 60, lane=2),
            box("B2", 1, 40, 60, lane=2),
            box("C1", 3, 40, 60, lane=3),
            box("C2", 2, 40, 60, lane=3),
        ],
    }
    plan = plan_of(order)
    assert actual_moves_per_code(plan) == expected_moves_per_code(order) == {"A2": 1}
    assert plan["moves"] == 1
    assert [(e["stop"], e["lane"], e["code"], e["action"]) for e in plan["events"]] == [
        (1, 1, "A2", "暂移"),
        (1, 1, "A1", "卸货"),
        (1, 1, "A2", "放回"),
        (1, 2, "B2", "卸货"),
        (2, 2, "B1", "卸货"),
        (2, 3, "C2", "卸货"),
        (3, 1, "A2", "卸货"),
        (3, 3, "C1", "卸货"),
    ]
    # 通道之间互不影响：卸货事件只作用于本通道的箱子。
    for e in plan["events"]:
        assert e["lane"] in (1, 2, 3)
    assert sum(e["action"] == "卸货" for e in plan["events"]) == 6


def test_non_contiguous_stops():
    order = {
        "length": 400,
        "width": 80,
        "height": 80,
        "capacity": 500,
        "lanes": 1,
        "boxes": [
            box("P", 1, 30, 50),
            box("Q", 7, 30, 50),
            box("R", 3, 30, 50),
            box("S", 9, 30, 50),
        ],
    }
    plan = plan_of(order)
    assert sorted({e["stop"] for e in plan["events"]}) == [1, 3, 7, 9]
    assert actual_moves_per_code(plan) == expected_moves_per_code(order)
    assert plan["moves"] == 5
    at3 = [(e["code"], e["action"]) for e in plan["events"] if e["stop"] == 3]
    assert at3 == [("S", "暂移"), ("R", "卸货"), ("S", "放回")]
    at7 = [(e["code"], e["action"]) for e in plan["events"] if e["stop"] == 7]
    assert at7 == [("S", "暂移"), ("Q", "卸货"), ("S", "放回")]


def test_shared_stop_does_not_double_count_a_blocker():
    order = {
        "length": 300,
        "width": 80,
        "height": 80,
        "capacity": 500,
        "lanes": 1,
        "boxes": [
            box("A", 1, 20, 40),
            box("B", 2, 20, 40),
            box("C", 1, 20, 40),
            box("D", 3, 20, 40),
        ],
    }
    plan = plan_of(order)
    assert actual_moves_per_code(plan) == expected_moves_per_code(order) == {"B": 1, "D": 2}
    assert [(e["code"], e["action"]) for e in plan["events"] if e["stop"] == 1] == [
        ("D", "暂移"),
        ("C", "卸货"),
        ("B", "暂移"),
        ("A", "卸货"),
        ("B", "放回"),
        ("D", "放回"),
    ]


def test_same_box_moved_at_several_stops():
    order = {
        "length": 400,
        "width": 80,
        "height": 80,
        "capacity": 600,
        "lanes": 1,
        "boxes": [
            box("S1", 1, 30, 50),
            box("S2", 2, 30, 50),
            box("S3", 3, 30, 50),
            box("LATE", 9, 30, 50),
        ],
    }
    plan = plan_of(order)
    moved = [e["stop"] for e in plan["events"] if e["code"] == "LATE" and e["action"] == "暂移"]
    assert moved == [1, 2, 3]
    assert (
        actual_moves_per_code(plan)
        == expected_moves_per_code(order)
        == {"LATE": 3, "S3": 2, "S2": 1}
    )
    assert expected_moves_per_code(order, keep_zeros=True)["S1"] == 0
    assert plan["moves"] == 6
    # 放回顺序与移出顺序相反，箱子回到原标记位置。
    at1 = [(e["code"], e["action"]) for e in plan["events"] if e["stop"] == 1]
    assert at1 == [
        ("LATE", "暂移"),
        ("S3", "暂移"),
        ("S2", "暂移"),
        ("S1", "卸货"),
        ("S2", "放回"),
        ("S3", "放回"),
        ("LATE", "放回"),
    ]
    assert [b["code"] for b in plan["boxes"]] == ["S1", "S2", "S3", "LATE"]


def test_moves_match_independent_count_per_lane():
    order = {
        "length": 500,
        "width": 160,
        "height": 80,
        "capacity": 2000,
        "lanes": 2,
        "boxes": [
            box("A", 1, 20, 40, lane=1),
            box("B", 4, 20, 40, lane=1),
            box("C", 2, 20, 40, lane=1),
            box("D", 3, 20, 40, lane=2),
            box("E", 1, 20, 40, lane=2),
            box("F", 5, 20, 40, lane=2),
        ],
    }
    plan = plan_of(order)
    assert actual_moves_per_code(plan) == expected_moves_per_code(order)
    assert plan["moves"] == sum(expected_moves_per_code(order).values())


def test_positions_are_lane_local_and_monotonic():
    order = {
        "length": 300,
        "width": 160,
        "height": 80,
        "capacity": 900,
        "lanes": 2,
        "boxes": [
            box("A", 1, 30, 50, lane=1),
            box("B", 2, 30, 70, lane=1),
            box("C", 1, 30, 40, lane=2),
            box("D", 2, 30, 60, lane=2),
        ],
    }
    plan = plan_of(order)
    for lane in (1, 2):
        xs = [b["x"] for b in plan["boxes"] if b["lane"] == lane]
        assert xs == sorted(xs)
        assert xs[0] == 0
    assert {b["code"]: b["x"] for b in plan["boxes"]} == {"A": 0, "B": 50, "C": 0, "D": 40}
