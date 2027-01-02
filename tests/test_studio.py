import json

import pytest
from fastapi.testclient import TestClient

from app import main


@pytest.fixture
def api(tmp_path, monkeypatch):
    monkeypatch.setattr(main, "ROOT", tmp_path)
    return TestClient(main.app)


def test_task(api):
    result = api.post("/api/v2/tasks", json={"kind": "orient", "x": -0.32, "z": 0.4, "yaw": 25})
    assert result.status_code == 200
    assert api.get("/api/v2/tasks/current").json() == result.json()
    assert (
        api.post("/api/v2/tasks", json={"kind": "orient", "x": 3, "z": 0.4, "yaw": 25}).status_code
        == 422
    )


def test_missing_conflict(api):
    url = "/api/v2/episodes/" + "a" * 32
    assert api.put(url + "/parts/0", content=b"bad").is_success
    assert api.put(url + "/parts/0", content=b"bad").is_success
    assert api.put(url + "/parts/0", content=b"changed").status_code == 409
    assert api.put(url + "/finalize", content=b"2").status_code == 409
    assert api.put(url + "/finalize", content=b"1").status_code == 422


def test_workflow(api):
    clip = json.loads((main.BASE / "tests/correction.json").read_text())
    url = "/api/v2/episodes/" + clip["id"]
    for _ in range(2):
        assert api.put(url + "/parts/0", content=json.dumps(clip)).is_success
        assert api.put(url + "/finalize", content=b"1").is_success
    assert api.get("/api/v2/episodes").json()["total"] == 1
    assert api.get("/api/v2/episodes").json()["qualified"] == 0
    data = {"reviewer": "qa", "decision": "return", "reason": "test", "revision": 0}
    assert api.post(url + "/reviews", json=data).is_success
    assert api.post(url + "/reviews", json=data).status_code == 409
    data.update(revision=1, decision="isolate", start=90, end=91)
    assert api.post(url + "/reviews", json=data).is_success
    reviews = api.get(url + "/reviews").json()
    assert [r["decision"] for r in reviews] == ["isolate", "return"]
    assert reviews[0]["start"] == 90 and reviews[0]["revision"] == 2
    data.update(revision=2, end=90)
    assert api.post(url + "/reviews", json=data).status_code == 422
    clip["frames"][1]["step"] = 0
    with pytest.raises(ValueError):
        main.Clip.model_validate(clip)


def test_history_101(api):
    with main.db() as db:
        for i in range(101):
            key = f"{i:032x}"
            summary = {
                "id": key,
                "kind": "correct",
                "source": "script",
                "outcome": "corrected",
                "actor": "qa",
            }
            db.execute("INSERT INTO clips VALUES(?,?,?)", (key, b"{}", json.dumps(summary)))
    a = api.get("/api/v2/episodes?kind=correct&limit=100").json()
    b = api.get("/api/v2/episodes?kind=correct&offset=100").json()
    assert a["total"] == 101 and len(a["items"]) == 100 and len(b["items"]) == 1
    assert len({r["id"] for r in a["items"] + b["items"]}) == 101
    assert b["items"][0]["id"] == "0" * 32


def test_frames_and_quarantine(api):
    raw = (main.BASE / "tests/correction.json").read_bytes()
    clip = json.loads(raw)
    key = clip["id"]
    base = f"/api/v2/episodes/{key}"
    for index in (1, 0, 1):
        data = raw[:10000] if index == 0 else raw[10000:]
        assert api.put(base + f"/parts/{index}", content=data).is_success
    assert api.put(base + "/finalize", content=b"2").is_success
    assert (
        api.post(
            base + "/reviews",
            json={"reviewer": "a", "decision": "pass", "reason": "missing views", "revision": 0},
        ).status_code
        == 409
    )
    assert api.post("/api/v2/jobs", json={"action": "export"}).status_code == 409
    assert api.get(base, headers={"Origin": "https://example.org"}).status_code == 403
    clip["events"].insert(0, {"name": "tracking_lost", "step": 0, "time": 0})
    assert main.Clip.model_validate(clip).issues() == ["INTERRUPTED"]
    clip["frames"][90]["after"]["held"] = True
    with pytest.raises(ValueError):
        main.Clip.model_validate(clip)


def test_rejected_action_retained():
    from app.export import pairs

    clip = main.Clip.model_validate_json((main.BASE / "tests/correction.json").read_bytes())
    rows = list(pairs(clip))
    assert rows[90][0][-1] == 0 and rows[90][1][-1] == 1 and rows[91][0][-1] == 0
    assert rows[100][0][-1] == 0 and rows[100][1][-1] == 1 and rows[101][0][-1] == 1


def test_mismatched_task_and_payload(api):
    raw = json.loads((main.BASE / "tests/correction.json").read_bytes())
    raw["task"]["mass"] = 2
    with pytest.raises(main.HTTPException) as error:
        main.store(json.dumps(raw).encode(), raw["id"])
    assert error.value.status_code == 409
    raw["frames"][1]["after"]["cargo"][2] = 0.7
    with pytest.raises(ValueError):
        main.Clip.model_validate(raw)


def test_pose_corruption():
    raw = json.loads((main.BASE / "tests/correction.json").read_bytes())
    raw["frames"][140]["after"]["cargo"][0] += 0.04
    with pytest.raises(ValueError):
        main.Clip.model_validate(raw)
    raw = json.loads((main.BASE / "tests/correction.json").read_bytes())
    raw["frames"][42]["after"]["tcp"][2] += 0.04
    with pytest.raises(ValueError):
        main.Clip.model_validate(raw)


def test_script_cannot_pass_as_pico(api):
    raw = json.loads((main.BASE / "tests/correction.json").read_bytes())
    raw.update(source="pico", mode="formal", operator_id="local")
    main.store(json.dumps(raw).encode(), raw["id"])
    folder = main.ROOT / "media" / raw["id"]
    folder.mkdir(parents=True)
    (folder / "verified.json").write_text("{}")
    row = api.get("/api/v2/episodes").json()["items"][0]
    assert {"NON_MANUAL", "UNASSIGNED_OPERATOR", "TRACKING", "INPUT_ORDER"} <= set(row["issues"])
    assert not main.exportable(row, "accepted")
    data = {"reviewer": "qa", "decision": "pass", "reason": "invalid source", "revision": 0}
    assert api.post(f"/api/v2/episodes/{raw['id']}/reviews", json=data).status_code == 409


def test_export_category_separation(api):
    row = {
        "id": "0" * 32,
        "source": "pico",
        "mode": "formal",
        "manual": True,
        "issues": [],
        "outcome": "failed",
    }
    folder = main.ROOT / "media" / row["id"]
    folder.mkdir(parents=True)
    assert not main.exportable(row, "failed")
    (folder / "verified.json").write_text("{}")
    assert main.exportable(row, "failed")
    assert not main.exportable(row, "accepted")
    row.update(outcome="corrected")
    assert main.exportable(row, "accepted")
    assert not main.exportable(row, "success")
    row.update(mode="practice")
    assert not main.exportable(row, "accepted")
