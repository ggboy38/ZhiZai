import json
from concurrent.futures import ThreadPoolExecutor

import pytest
from fastapi.testclient import TestClient

from app.main import app
from app.robotics.contract import RESOURCES
from checks.six_box_fixture import six_box_plan

root = "/api/robotics"
tasks = root + "/tasks"


@pytest.fixture()
def client(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "robot.sqlite"))
    return TestClient(app)


def make(client, layout="plain"):
    plan = client.post(root + "/sample").json()["id"]
    return client.post(tasks, json={"plan_id": plan, "layout": layout}).json()


def partial(task):
    result = {
        "id": "1" * 32,
        "plan_id": task["plan_id"],
        "layout": "plain",
        "version": "cell-1",
        "mode": "test",
        "ticks": 1,
        "success": False,
        "reason": "STOPPED",
        "path_m": 0,
        "placed": 0,
        "takeovers": 0,
        "blocks": 0,
    }
    pose = [0, 0.395, 0.46, 0, 0, 0, 1]
    frame = {
        "tick": 0,
        "owner": "test",
        "op": "hold",
        "command": pose,
        "tcp": pose,
        "q": [0, 1.373985768, -1.722761363, 0.348775596, 0, 0],
        "fault": "",
        "held": "",
        "cargo": [x for t in task["targets"] if t["feed"] for x in t["feed"] + [0, 0, 0, 1]],
    }
    return {"result": result, "frames": [frame]}


def test_cell_plan(client):
    t = make(client)
    assert t["status"] == "READY" and t["targets"][0]["goal"] == [0.22, 0.06, 0.4]
    assert t["targets"][1]["goal"] == [0.46, 0.06, 0.4]
    sample = json.loads((RESOURCES / "CellPlan.json").read_text(encoding="utf8"))
    assert sample.pop("id") == t["plan_id"]
    assert sample == client.get("/api/plans/" + t["plan_id"]).json()
    assert make(client) == t
    assert make(client, "guard")["barrier"]["center"] == [0, 0.12, 0.4]
    assert client.get(tasks + "?limit=1&offset=1").json() == [t]
    assert client.get(tasks + "?status=READY&plan_id=" + t["plan_id"]).status_code == 200


def test_rejected(client):
    key = client.post("/api/plans", json={"order": six_box_plan()["order"], "choice": 2}).json()[
        "id"
    ]
    t = client.post(tasks, json={"plan_id": key}).json()
    assert t["status"] == "UNREACHABLE_TARGET"
    assert client.get("/api/plans/" + key).json() == six_box_plan()
    assert (
        client.post(tasks + "/" + t["task_id"] + "/runs", json=partial(t)["result"]).status_code
        == 409
    )
    for data in [
        {"plan_id": "bad"},
        {"plan_id": key, "extra": 4},
        {"plan_id": key, "layout": "missing"},
    ]:
        assert client.post(tasks, json=data).status_code == 422
    assert client.post(tasks, json={"plan_id": "f" * 64}).status_code == 404
    assert client.get(tasks + "/bad").status_code == 404
    assert client.post(tasks, content=b" " * 8193).status_code == 413


def test_durable(client):
    t = make(client)
    path = tasks + "/" + t["task_id"]
    clip = partial(t)

    def post(_):
        return client.post(path + "/demonstrations", json=clip).status_code

    with ThreadPoolExecutor(max_workers=3) as pool:
        assert list(pool.map(post, range(4))) == [200] * 4
    fresh = TestClient(app)
    assert fresh.get(root + "/demonstrations/" + "1" * 32).json() == clip
    assert len(fresh.get(path + "/runs").json()) == 1
    assert len(fresh.get(path + "/demonstrations").json()) == 1
    assert fresh.get(path).json() == t
    clip["result"]["reason"] = "new"
    assert post(0) == 409
    assert client.post(path + "/runs", json=dict(clip["result"], id="2" * 32)).status_code == 200
    assert len(fresh.get(path + "/runs").json()) == 2


@pytest.mark.parametrize(
    "field,bad",
    [
        ("q", [0] * 5),
        ("q", [3] * 6),
        ("q", [0.01, 1.373985768, -1.722761363, 0.348775596, 0, 0]),
        ("tcp", [0, 0.396, 0.46, 0, 0, 0, 1]),
        ("tick", 1),
        ("held", "UNKNOWN"),
        ("tcp", [0] * 7),
        ("command", [0, 1, 2, 3, 4, 5, 6]),
        ("cargo", [0] * 7),
        ("op", "close"),
    ],
)
def test_invalid_clip(client, field, bad):
    t = make(client)
    path = tasks + "/" + t["task_id"] + "/demonstrations"
    clip = partial(t)
    clip["frames"][0][field] = bad
    assert client.post(path, json=clip).status_code == 422
    assert client.get(path).json() == []


def test_schema_limits(client):
    t = make(client)
    p = tasks + "/" + t["task_id"]
    for change in [
        {"success": True, "reason": ""},
        {"ticks": 5401},
        {"version": "x"},
        {"layout": "guard"},
    ]:
        assert client.post(p + "/runs", json={**partial(t)["result"], **change}).status_code == 422
    assert client.post(p + "/demonstrations", content=b" " * 6000001).status_code == 413
    clip = partial(t)
    clip["frames"][0]["q"][0] = float("nan")
    assert (
        client.post(
            p + "/demonstrations",
            headers={"content-type": "application/json"},
            content=json.dumps(clip),
        ).status_code
        == 422
    )
