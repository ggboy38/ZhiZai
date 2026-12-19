import json

from fastapi.testclient import TestClient

from app.main import app
from checks.six_box_fixture import FIXTURE, six_box_plan


def test_offline_and_live_six_box_snapshots_are_identical(tmp_path, monkeypatch):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "snapshots.sqlite"))
    client = TestClient(app)
    offline = json.loads(FIXTURE.read_text(encoding="utf-8"))
    assert offline == six_box_plan()
    response = client.post("/api/plans", json={"order": offline["order"], "choice": 2})
    assert response.status_code == 200
    live = client.get(f"/api/plans/{response.json()['id']}")
    assert live.status_code == 200
    assert live.json() == offline


def test_v01_snapshot_is_still_readable(tmp_path, monkeypatch):
    from app.main import database

    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "snapshots.sqlite"))
    snapshot = six_box_plan()
    snapshot["version"] = "0.1.0"
    plan_id = "a" * 64
    db = database()
    try:
        with db:
            db.execute("INSERT INTO plans VALUES (?, ?)", (plan_id, json.dumps(snapshot)))
    finally:
        db.close()
    client = TestClient(app)
    response = client.get(f"/api/plans/{plan_id}")
    assert response.status_code == 200
    assert response.json() == snapshot
    assert client.get(f"/api/plans/{plan_id}/manifest.csv").status_code == 200
