"""Rebuild the offline dock examples from the actual confirmation and dispatch API."""
import json
import os
import tempfile
from pathlib import Path
from unittest.mock import patch

from fastapi.testclient import TestClient

from app.main import app


def manifest(client, training, full):
    data = client.get("/api/v2/gantry-sample?count=500&seed=17").json()
    if full:
        sample = [
            next(b for b in data["boxes"] if b["length"] == n and b["grams"] <= 6000)
            for n in (490, 480, 430)
        ]
        data["boxes"] = [
            dict(sample[i // 60], code=f"D{i:03}", stop=3 - i // 60) for i in range(180)
        ]
    elif training:
        data["boxes"] = [
            b for b in data["boxes"] if b["grams"] <= 6000
        ][:32]
    return data


def fixture(training=False, full=False):
    with tempfile.TemporaryDirectory() as folder, patch.dict(
        os.environ, ZHIZAI_DB=str(Path(folder) / "fixture.sqlite")
    ):
        client = TestClient(app)
        data = manifest(client, training, full)
        confirmed = client.post("/api/v2/confirm", json=data)
        confirmed.raise_for_status()
        key = confirmed.json()["id"]
        queue = client.get(f"/api/v2/plans/{key}/gantry")
        queue.raise_for_status()
        order = queue.json()
        for job in order["jobs"]:
            job.pop("paths")  # already encoded by moves
        return order


if __name__ == "__main__":
    target = Path("unity/Assets/Resources")
    for name in ("DockPractice", "DockFleet", "Dock180"):
        doc = fixture(name == "DockPractice", name == "Dock180")
        (target / f"{name}.json").write_text(
            json.dumps(doc, ensure_ascii=False, separators=(",", ":")) + "\n",
            encoding="utf-8",
            newline="\n",
        )
        print(name, doc["count"], len(doc["jobs"]), doc["strategy"], doc["id"])
