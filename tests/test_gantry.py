import pytest
from fastapi.testclient import TestClient

from app.main import app
from app.packing import distribution, solve
from app.packing.gantry import make_job, route, trace


def trial(count=100):
    order = distribution(count, 17)
    order.gantry = True
    for box in order.boxes:
        box.vacuum = True
    return order


def test_path_clear_blocked_and_closed():
    assert route((2300, 500), (300, 500), []) == [(300, 500)]
    wall = (1450, 100, 1900, 900)
    path = route((2300, 500), (300, 500), [wall])
    assert min(y for _, y in path) <= 100 or max(y for _, y in path) >= 900
    with pytest.raises(ValueError):
        route((2300, 500), (300, 500), [(1450, -600, 1900, 1600)])


def test_all_mixed_jobs():
    order = trial(500)
    data = solve(order)
    assert len(data["pallets"]) == 55
    jobs = [make_job(order, data, i) for i in range(55)]
    assert sum(len(j["items"]) for j in jobs) == 500
    assert sum(a["rotated"] for j in jobs for a in j["items"]) == 88
    assert all(j["moves"][-1]["op"] == "dock" for j in jobs)
    assert all(j["detours"] for j in jobs)
    assert min(j["moves"][-1]["end"] for j in jobs) < -16000
    # Substituting an already occupied slot cannot generate a valid transport.
    data["pallets"][1].update(x=data["pallets"][0]["x"], y=data["pallets"][0]["y"])
    with pytest.raises(ValueError):
        make_job(order, data, 1)


def test_guard_and_resume(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "gantry.sqlite"))
    c = TestClient(app)
    order = trial(20)
    order.boxes[0].vacuum = False
    assert c.post("/api/v2/confirm", json=order.model_dump()).status_code == 422
    order.boxes[0].vacuum = True
    key = c.post("/api/v2/confirm", json=order.model_dump()).json()["id"]
    prefix = "/api/v2/plans/" + key
    jobs = c.get(prefix + "/gantry").json()["jobs"]

    def post(job, values):
        return c.post(
            prefix + "/gantry/" + job["pallet"], json={"values": values, "version": job["version"]}
        )

    assert post(jobs[1], trace(jobs[1])).status_code == 409
    values = trace(jobs[0])
    assert post(jobs[0], values[:-1]).status_code == 422
    assert post(jobs[0], [values[0] + 1, *values[1:]]).status_code == 422
    for _ in range(2):
        assert post(jobs[0], values).status_code == 200
    q = c.get(prefix + "/progress").json()
    assert q["done"] == ["T001"] and q["verified"] == len(jobs[0]["items"])
    assert not q["manual"]
    assert c.get(prefix + "/gantry").json()["jobs"][0]["done"]


def test_limits_and_isolation(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "jobs.sqlite"))
    c = TestClient(app)
    o = trial(10).model_dump()
    o["boxes"][0]["grams"] = 25001
    assert c.post("/api/v2/preview", json=o).status_code == 422
    o = trial(10).model_dump()
    o["barriers"] = [{"left": 1470, "right": 1590, "low": -900, "high": 1900}]
    assert c.post("/api/v2/confirm", json=o).status_code == 409
    o["barriers"][0]["high"] = 780
    key = c.post("/api/v2/confirm", json=o).json()["id"]
    plan = c.get("/api/v2/plans/" + key).json()
    assert all(
        max(p[1] for p in r["points"]) > 780 for t in plan["result"]["pallets"] for r in t["paths"]
    )
    assert c.get("/api/v2/plans/" + key + "/queue").status_code == 409
    o["gantry"] = False
    other = c.post("/api/v2/confirm", json=o).json()["id"]
    assert other != key and c.get("/api/v2/plans/" + other + "/gantry").status_code == 409


def test_rotated_payload_extents_and_encoder_profile():
    o = trial(100)
    plan = solve(o)
    for i in range(len(plan["pallets"])):
        j = make_job(o, plan, i)
        for a, p in zip(j["items"], j["paths"], strict=True):
            assert p["points"][-1] == (a["x"] + a["length"] / 2, a["y"] + a["width"] / 2)
            for (x, y), (u, v) in zip(p["points"], p["points"][1:]):
                assert x == u or y == v
                for b in o.barriers:
                    assert (
                        max(x, u) + a["length"] / 2 + 30 <= b.left
                        or min(x, u) - a["length"] / 2 - 30 >= b.right
                        or max(y, v) + a["width"] / 2 + 30 <= b.low
                        or min(y, v) - a["width"] / 2 - 30 >= b.high
                    )
        assert sum(m["op"] == "grip" for m in j["moves"]) == len(j["items"])
        assert trace(j)[-1] == 2 * j["dx"]

def test_door_replanned_before_dispatch():
    order = trial(500)
    order.vehicle.door_height = 1500
    result = solve(order)
    assert not result["missing"]
    assert result["pallets"][8]["height"] == 1160
    assert max(t["height"] for t in result["pallets"]) <= 1470
    assert len(result["pallets"]) == 55
    for i in range(55):
        assert trace(make_job(order, result, i))


def test_clearance_applies_once_and_only_to_portal():
    order = trial(1)
    top = order.boxes[0].height + order.pallet.deck
    order.pallet.max_height = top
    order.vehicle.door_height = top + 30
    assert solve(order)["pallets"][0]["height"] == top
    order.vehicle.door_height -= 1
    assert len(solve(order)["missing"]) == 1
    order.gantry = False
    assert not solve(order)["missing"]
