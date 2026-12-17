import csv
import io
from concurrent.futures import ThreadPoolExecutor
from itertools import permutations

import pytest
from fastapi.testclient import TestClient

from app.main import ROOT, app
from app.planning import Order, evaluate

client = TestClient(app)


def load(name):
    with (ROOT / "web" / name).open(encoding="utf-8-sig") as f:
        data = csv.reader(f)
        next(data)
        return [
            dict(
                zip(
                    ("code", "stop", "kg", "length", "width", "height", "lane"),
                    [code, *map(int, fields)],
                )
            )
            for code, *fields in data
        ]


@pytest.fixture
def six(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "test.sqlite"))
    return {
        "length": 300,
        "width": 80,
        "height": 80,
        "capacity": 100,
        "lanes": 1,
        "boxes": load("six.csv"),
    }


def test_pages():
    for path in ("/", "/desk.js", "/scene.js", "/route.csv", "/docs"):
        assert client.get(path).status_code == 200
    assert client.get("/plans.sqlite").status_code == 404


def test_known_front(six):
    result = client.post("/api/analyze", json=six).json()
    assert result["examined"] == 720
    assert [(p["moves"], p["offset"]) for p in result["options"]] == [(0, 30), (1, 17.5), (2, 0)]
    assert result["initial"]["utilization"] == 100
    assert result["initial"]["center"] == 180
    assert [b["code"] for b in result["options"][1]["boxes"]] == list("ECDFAB")
    events = result["options"][1]["events"]
    assert [(e["code"], e["action"]) for e in events if e["stop"] == 2] == [
        ("F", "暂移"),
        ("D", "卸货"),
        ("C", "卸货"),
        ("F", "放回"),
    ]


def test_all_permutations_against_independent_count(six):
    order = Order(**six)
    for seq in permutations(order.boxes):
        expected = sum(
            len({b.stop for b in seq[:i] if b.stop < box.stop}) for i, box in enumerate(seq)
        )
        plan = evaluate(order, seq)
        assert plan["moves"] == expected
        assert len(plan["events"]) == 6 + 2 * expected
        assert sorted(e["code"] for e in plan["events"] if e["action"] == "卸货") == list("ABCDEF")


def test_independent_lanes():
    order = {
        "length": 420,
        "width": 220,
        "height": 145,
        "lanes": 2,
        "capacity": 1800,
        "boxes": load("route.csv"),
    }
    result = client.post("/api/analyze", json=order).json()
    assert result["examined"] == 0
    assert result["initial"]["moves"] == 2
    assert result["initial"]["kg"] == 1184
    assert result["options"][0]["moves"] == 0
    assert result["initial"]["utilization"] == 66.08


@pytest.mark.parametrize(
    "field,value",
    [("capacity", 99), ("length", 299), ("boxes", []), ("lanes", 0), ("height", 79), ("extra", 1)],
)
def test_invalid_order(six, field, value):
    six[field] = value
    assert client.post("/api/analyze", json=six).status_code == 422


@pytest.mark.parametrize(
    "field,value",
    [
        ("kg", 0),
        ("kg", True),
        ("kg", 1.1),
        ("width", 81),
        ("code", "F"),
        ("code", "=cmd"),
        ("stop", 0),
        ("lane", 2),
    ],
)
def test_invalid_box(six, field, value):
    six["boxes"][0][field] = value
    assert client.post("/api/analyze", json=six).status_code == 422


def test_confirm_csv_and_retry(six):
    req = {"order": six, "choice": 2}

    def submit(_):
        return client.post("/api/plans", json=req).json()["id"]

    with ThreadPoolExecutor(max_workers=4) as pool:
        ids = list(pool.map(submit, range(4)))
    assert len(set(ids)) == 1
    path = "/api/plans/" + ids[0]
    assert client.get(path).json()["plan"]["moves"] == 1
    table = list(
        csv.reader(io.StringIO(client.get(path + "/manifest.csv").content.decode("utf-8-sig")))
    )
    assert len(table) == 7
    assert [row[3] for row in table[1:]] == list("ECDFAB")
    assert [int(row[6]) for row in table[1:]] == list(range(0, 300, 50))


def test_unknown_plan(six):
    assert client.get("/api/plans/missing").status_code == 404
    assert client.post("/api/plans", json={"order": six, "choice": 99}).status_code == 422


def test_large_order_boundary(six):
    six.update(capacity=500, length=500)
    six["boxes"].extend([{**six["boxes"][0], "code": k} for k in "GHI"])
    assert client.post("/api/analyze", json=six).json()["examined"] == 0
    six["boxes"] = six["boxes"] * 7
    assert client.post("/api/analyze", json=six).status_code == 422
