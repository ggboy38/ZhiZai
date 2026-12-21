"""Cross-client contract, rejection and physical constraints of the small pallet cell."""

import json
from copy import deepcopy

import pytest
from fastapi.testclient import TestClient

from app.main import app
from app.robotics.contract import RESOURCES
from app.robotics.stack import audit_load, solve


def fixture(name):
    return json.loads((RESOURCES / (name + ".json")).read_text(encoding="utf-8"))


@pytest.fixture
def client(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "pallet.sqlite"))
    return TestClient(app)


def test_online_matches_bundled_offline(client):
    key = client.post("/api/robotics/batch-sample").json()["id"]
    assert {"id": key, **client.get("/api/plans/" + key).json()} == fixture("BatchPlan")
    data = {"plan_id": key, "layout": "stack"}
    path = "/api/robotics/tasks"
    actual = client.post(path, json=data).json()
    assert actual == fixture("BatchTask")
    assert client.post(path, json=data).json() == actual
    assert client.get(path + "/" + actual["task_id"]).json() == actual
    assert actual["imbalance_kg"] == 0 and actual["peak_mm"] == 290
    assert actual["estimated_mm"] == 13191
    assert (
        client.post(path, json={**data, "layout": "plain"}).json()["status"] == "UNREACHABLE_TARGET"
    )
    summary = dict(
        id="a" * 32,
        version=actual["version"],
        mode="auto",
        success=True,
        ticks=2268,
        blocks=0,
        takeovers=0,
        placed=6,
        path_m=13.19,
        reason="",
        **data,
    )
    root = path + "/" + actual["task_id"]
    response = client.post(root + "/runs", json=summary)
    assert response.status_code == 422 and "完整轨迹" in response.json()["detail"]
    assert client.get(root + "/runs").json() == []


@pytest.mark.parametrize("count", [3, 4, 5, 6])
def test_assignment_and_clearance(count):
    boxes = fixture("BatchPlan")["plan"]["boxes"][:count]
    result, error = solve(boxes)
    assert not error
    assert sorted(b["source"] for b in result["targets"]) == list(range(count))
    columns = [[], []]
    for b in result["targets"]:
        stack = columns[b["column"]]
        assert b["code"] == boxes[b["source"]]["code"]
        assert b["layer"] == len(stack) + 1 <= 3
        assert b["support"] == (stack[-1]["code"] if stack else "")
        if stack:
            assert stack[-1]["stop"] >= b["stop"]
            assert stack[-1]["kg"] >= b["kg"]
            assert all(stack[-1]["size"][i] >= b["size"][i] for i in (0, 2))
        top = max(0.24, *(sum(t["size"][1] for t in col) for col in columns))
        assert b["travel_mm"] / 1000 - b["size"][1] >= top + 0.029999
        assert b["goal"][1] == pytest.approx(sum(t["size"][1] for t in stack) + b["size"][1] / 2)
        stack.append(b)
        assert sum(t["kg"] for t in stack) <= 6
        assert sum(t["kg"] for t in stack[1:]) <= 4


@pytest.mark.parametrize("key,bad", [("width", 17), ("length", 19), ("height", 12), ("kg", 4)])
def test_limits(key, bad):
    boxes = fixture("BatchPlan")["plan"]["boxes"]
    boxes[2][key] = bad
    assert solve(boxes) == (None, "BOX_LIMIT:C03")


def test_reject_incompatible_layers_and_excess_load():
    boxes = fixture("BatchPlan")["plan"]["boxes"]
    assert solve(boxes[:2])[1] == "COUNT_OUT_OF_RANGE"
    assert solve(boxes + boxes[:1])[1] == "COUNT_OUT_OF_RANGE"
    assert solve([{**b, "kg": 3} for b in boxes])[1] == "NO_STABLE_STACK"
    # No pair has the smaller footprint on an earlier or equal stop.
    bad = [dict(boxes[i], width=11 + i, stop=3 - i, kg=1, length=14) for i in range(3)]
    assert solve(bad)[1] == "NO_STABLE_STACK"


def test_collision_and_support_rejections():
    items = fixture("BatchTask")["targets"]
    start = [b["feed"] + [0, 0, 0, 1] for b in items]
    with pytest.raises(ValueError, match="挡板"):
        audit_load(items, start, 0, [0, 0.19, 0.4, 0, 0, 0, 1], release=False)
    with pytest.raises(ValueError, match="重叠"):
        hit = start[1].copy()
        hit[1] = start[0][1]
        audit_load(items, start, 0, hit, release=False)
    settled = deepcopy(start)
    for i, item in enumerate(items):
        target = item["goal"] + [0, 0, 0, 1]
        if item["layer"] > 1:
            with pytest.raises(ValueError, match="支撑面积不足"):
                audit_load(items, start, i, target, release=True)
        audit_load(items, settled, i, target, release=True)
        settled[i] = target
        raised = target.copy()
        raised[1] += 0.0007
        with pytest.raises(ValueError, match="接触"):
            audit_load(items, settled, i, raised, release=True)
