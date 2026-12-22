from copy import deepcopy

import pytest
from fastapi.testclient import TestClient

from app.main import app
from app.packing import Order, distribution, sample, solve, verify


def test_reference():
    order = sample(100, 0)
    p = solve(order)
    assert len(p["pallets"]) == 20
    assert [r["grams"] for r in p["routes"][0]["steps"]] == [
        240000,
        192000,
        144000,
        96000,
        48000,
        0,
    ]
    assert [r["center"][0] if r["center"] else None for r in p["routes"][0]["steps"]] == [
        1487.5,
        1187.5,
        887.5,
        587.5,
        287.5,
        None,
    ]
    assert all(x["robot"] for x in p["pallets"])
    assert not p["missing"]


def test_multitruck_and_tampering():
    order = sample(500, 17)
    result = solve(order)
    assert not result["missing"] and len(result["routes"]) > 1
    for field, value in [("z", 1), ("x", -1), ("code", "FAKE"), ("support", "GHOST")]:
        bad = deepcopy(result)
        bad["pallets"][0]["items"][0][field] = value
        with pytest.raises(ValueError):
            verify(order, bad)
    bad = deepcopy(result)
    bad["pallets"][1]["x"] = bad["pallets"][0]["x"]
    bad["pallets"][1]["y"] = bad["pallets"][0]["y"]
    with pytest.raises(ValueError):
        verify(order, bad)


def test_no_hidden_drop():
    order = sample(100, 0)
    order.boxes[0].length = 600
    p = solve(order)
    assert order.boxes[0].code in {b["code"] for b in p["missing"]}
    order = sample(100, 0)
    order.vehicle.capacity = 120000
    order.vehicle.count = 1
    p = solve(order)
    assert p["missing"] and p["routes"][0]["steps"][0]["grams"] <= 120000


def test_api(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "test.sqlite"))
    client = TestClient(app)
    order = sample(100, 0).model_dump()
    plan = client.post("/api/v2/confirm", json=order).json()
    assert plan["id"] == client.post("/api/v2/confirm", json=order).json()["id"]
    path = "/api/v2/plans/" + plan["id"]
    q = client.get(path + "/queue").json()
    assert len(q["batches"]) == 20 and sum(len(t["batch"]["targets"]) for t in q["batches"]) == 100
    assert len(client.get(path + "/manifest.csv").text.splitlines()) == 101
    order["boxes"][0]["length"] = 9999
    assert client.post("/api/v2/confirm", json=order).status_code == 409
    order["boxes"][0]["code"] = order["boxes"][1]["code"]
    assert client.post("/api/v2/preview", json=order).status_code == 422


def test_rotated_floor_and_support():
    o = sample(100, 0).model_dump()
    o["boxes"] = o["boxes"][:3]
    o["pallet"].update(length=160, width=180, fixture=False)
    for b in o["boxes"]:
        b.update(length=180, width=160, rotate=True, limit=0)
    p = solve(Order(**o))
    assert len(p["pallets"]) == 3
    assert all(pal["items"][0]["rotated"] for pal in p["pallets"])


def test_distribution_plan_has_meaningful_alternatives(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "trial.sqlite"))
    client = TestClient(app)
    o = distribution(500, 17)
    assert len({(b.length, b.width, b.height) for b in o.boxes}) == 32
    plan = solve(o)
    assert not plan["missing"] and len(plan["routes"]) == 4
    assert max(r["score"][1] for r in plan["comparison"]) > len(plan["routes"])
    assert any(a["rotated"] for t in plan["pallets"] for a in t["items"])
    assert max(a["layer"] for t in plan["pallets"] for a in t["items"]) == 5
    key = client.post("/api/v2/confirm", json=o.model_dump()).json()["id"]
    status = client.get("/api/v2/plans/" + key + "/progress").json()
    assert status["verified"] == 0 and not status["pending"]
    assert len(status["manual"]) == len(plan["pallets"]) == 55


def test_ancestor_load_and_door_revalidated():
    o = sample(100)
    plan = solve(o)
    bottom = plan["pallets"][0]["items"][0]["code"]
    # 2 kg directly above, plus a further 1 kg on top.
    next(b for b in o.boxes if b.code == bottom).limit = 2500
    with pytest.raises(ValueError):
        verify(o, plan)
    o = sample(100)
    o.vehicle.door_height = 90
    assert len(solve(o)["missing"]) == 100
    o.vehicle.door_height = None
    o.vehicle.door_width = 459
    assert len(solve(o)["missing"]) == 100


def test_vacuum_permission_and_invalid_mass():
    o = sample(100)
    o.boxes[0].vacuum = False
    plan = solve(o)
    assert [p["id"] for p in plan["pallets"] if not p["robot"]] == ["T017"]
    o.boxes[0].vacuum = True
    o.boxes[0].grams = 2999
    plan = solve(o)
    assert not next(
        p["robot"] for p in plan["pallets"] if any(a["code"] == o.boxes[0].code for a in p["items"])
    )
