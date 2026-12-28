import pytest
from fastapi.testclient import TestClient

from app.main import app
from app.packing import distribution, solve, verify
from app.packing.gantry import make_job, trace


@pytest.fixture
def customer(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "reach.sqlite"))
    return TestClient(app)


def order():
    data = distribution(1, 17).model_dump()
    data["gantry"] = True
    data["boxes"][0].update(
        length=250, width=600, height=200, grams=4500, rotate=True, vacuum=True
    )
    data["barriers"] = [{"left": 1480, "right": 1660, "low": -900, "high": 1180}]
    return data


def test_turn_before_packing_and_dispatch(customer):
    from app.packing import Order

    model = Order(**order())
    plan = solve(model)
    verify(model, plan)
    job = make_job(model, plan, 0)
    assert job["items"][0]["rotated"] and trace(job)
    assert job["paths"][0]["points"][-1] == (300, 125)
    assert customer.post("/api/v2/confirm", json=order()).status_code == 200


def test_no_unsafe_rotation_or_dispatch(customer):
    data = order()
    data["boxes"][0]["rotate"] = False
    response = customer.post("/api/v2/preview", json=data)
    assert response.status_code == 200
    assert "通道" in response.json()["missing"][0]["reason"]
    assert customer.post("/api/v2/confirm", json=data).status_code == 409


def test_feed_cell_bound_to_order(customer):
    data = order()
    data["boxes"][0].update(length=490, width=380, height=190, grams=6000)
    data["feed_lane"] = 3
    preview = customer.post("/api/v2/preview", json=data).json()
    assert "六轴" in preview["missing"][0]["reason"]
    assert customer.post("/api/v2/confirm", json=data).status_code == 409
    ids = set()
    for lane in [0, 1, 2]:
        data["feed_lane"] = lane
        key = customer.post("/api/v2/confirm", json=data).json()["id"]
        work = customer.get(f"/api/v2/plans/{key}/gantry").json()
        assert work.get("feed_lane", 0) == lane
        assert customer.get(f"/api/v2/plans/{key}/progress").json()["feed_lane"] == lane
        ids.add(key)
    assert len(ids) == 3
    data["feed_lane"] = 4
    assert customer.post("/api/v2/confirm", json=data).status_code == 422
