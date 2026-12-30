from fastapi.testclient import TestClient

from app.main import app


def test_independent_bay_audit(monkeypatch, tmp_path):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "bay.sqlite"))
    with TestClient(app) as c:
        order = c.get("/api/v2/gantry-sample?count=500&seed=17").json()
        a = next(b for b in order["boxes"] if b["length"] == 490 and b["grams"] == 6000)
        order["boxes"] = [dict(a, code=f"B{i}", stop=2, limit=6000) for i in range(3)]
        key = c.post("/api/v2/confirm", json=order).json()["id"]
        prefix = "/api/v2/plans/" + key
        path = prefix + "/direct"

        def line(i, slot, bottom):
            return {
                "code": f"B{i}",
                "slot": slot,
                "bottom": bottom,
                "stop": 2,
                "length": a["length"],
                "width": a["width"],
                "height": a["height"],
                "grams": 6000,
                "limit": 6000,
            }

        report = {
            "truck": 1,
            "scenario": 0,
            "items": [line(0, 0, 0), line(1, 0, 190), line(2, 1, 0)],
        }
        for bad in (line(2, 0, 380), line(2, 1, 10), line(1, 1, 0), line(2, 60, 0)):
            invalid = dict(report, items=[*report["items"][:2], bad])
            assert c.post(path, json=invalid).status_code == 422
        result = c.post(path, json=report)
        assert result.status_code == 200, result.text
        assert c.post(path, json=report).json() == result.json()
        p = c.get(prefix + "/progress").json()
        assert p["direct"]["layers"] == 2 and p["direct"]["count"] == 3
        assert p["direct"]["modified"] == 0 and p["verified"] == 0 and not p["done"]
        modified = dict(report, items=[*report["items"][:2], dict(line(2, 1, 0), stop=1)])
        assert c.post(path, json=modified).json()["modified"] == 1
