from fastapi.testclient import TestClient

from app.main import app
from app.packing.gantry import trace


def test_apply_swaps_and_resume(monkeypatch, tmp_path):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "lab.sqlite"))
    with TestClient(app) as c:
        payload = c.get("/api/v2/gantry-sample?count=500&seed=17").json()
        payload["boxes"] = [b for b in payload["boxes"] if b["grams"] <= 6000][:32]
        root = "/api/v2/plans/"
        key = c.post("/api/v2/confirm", json=payload).json()["id"]
        old = root + key
        jobs = c.get(old + "/gantry").json()["jobs"]

        def req(a, b):
            return {"swaps": [{"first": a, "second": b}]}

        def ack(prefix, job):
            return c.post(
                prefix + "/gantry/" + job["pallet"],
                json={"version": "portal-1", "values": trace(job)},
            )

        first = req("T001", "T002")
        preview = c.post(old + "/revisions/preview", json=first).json()
        assert round(preview["lateral"]["after"]["max"], 1) == 147.4
        assert round(preview["lateral"]["before"]["max"], 1) == 349.6
        assert c.post(old + "/revisions", json=req("T001", "T003")).status_code == 409
        assert c.post(old + "/revisions", json=req("T001", "T001")).status_code == 409
        assert c.post(old + "/revisions", json={"swaps": first["swaps"] * 2}).status_code == 409
        answer = c.post(old + "/revisions", json=first).json()
        child = root + answer["id"]
        assert c.post(old + "/revisions", json=first).json()["id"] == answer["id"]
        assert c.post(old + "/revisions", json=req("T003", "T004")).status_code == 409
        assert c.get(old + "/progress").json()["successor"] == answer["id"]
        assert (
            c.get(old).json()["result"]["pallets"][0]["y"]
            != c.get(child).json()["result"]["pallets"][0]["y"]
        )
        result = c.get(child).json()["result"]
        selected = next(row for row in result["comparison"] if row["strategy"] == result["strategy"])
        assert selected["score"][4] == answer["lateral"]["after"]["max"]
        revised = c.get(child + "/gantry").json()["jobs"]
        assert c.get(old + "/gantry").json()["id"] == answer["id"]
        assert revised[0]["dy"] == jobs[1]["dy"] and revised[0]["dy"] != jobs[0]["dy"]
        assert ack(old, jobs[0]).status_code == 409
        assert ack(child, jobs[0]).status_code == 422
        assert ack(child, revised[0]).status_code == 200
        assert c.post(child + "/revisions", json=first).status_code == 409
        following = req("T003", "T004")
        next_id = c.post(child + "/revisions", json=following).json()["id"]
        current = c.get(old + "/gantry").json()
        assert current["id"] == next_id and current["jobs"][0]["done"]
        assert not current["jobs"][1]["done"]
        for job in current["jobs"][1:]:
            assert ack(root + next_id, job).status_code == 200
        assert c.get(root + next_id + "/progress").json()["verified"] == 32
