"""Rebuild the offline dock examples from the actual confirmation and dispatch API."""
import json
import os
import tempfile
from pathlib import Path
from unittest.mock import patch

from fastapi.testclient import TestClient

from app.main import app


def fixture(training=False):
    with tempfile.TemporaryDirectory() as folder, patch.dict(
        os.environ, ZHIZAI_DB=str(Path(folder) / "fixture.sqlite")
    ):
        client = TestClient(app)
        data = client.get("/api/v2/gantry-sample?count=500&seed=17").json()
        if training:
            data["boxes"] = [
                b for b in data["boxes"] if b["grams"] <= 6000
            ][:32]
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
    for name in ("DockPractice", "DockFleet"):
        doc = fixture(name == "DockPractice")
        (target / f"{name}.json").write_text(
            json.dumps(doc, ensure_ascii=False, separators=(",", ":")) + "\n",
            encoding="utf-8",
            newline="\n",
        )
        print(name, doc["count"], len(doc["jobs"]), doc["strategy"], doc["id"])
