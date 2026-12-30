"""Cross-check a real Unity bay report against fresh server-side order data."""

import json
import os
import sys
import tempfile
from pathlib import Path
from unittest.mock import patch

from fastapi.testclient import TestClient

from app.main import app
from checks.dock_sample import manifest


def check(file):
    report = json.loads(Path(file).read_text(encoding="utf-8-sig"))
    assert report["scenario"] == 3
    with tempfile.TemporaryDirectory() as folder, patch.dict(
        os.environ, ZHIZAI_DB=str(Path(folder) / "trial.sqlite")
    ), TestClient(app) as client:
        order = manifest(client, False, True)
        key = client.post("/api/v2/confirm", json=order).json()["id"]
        url = f"/api/v2/plans/{key}"
        result = client.post(url + "/direct", json=report)
        assert result.status_code == 200, result.text
        summary = result.json()
        assert summary["count"] == 180 and summary["layers"] == 3 and summary["columns"] == 4
        assert not summary["remaining"] and not summary["modified"]
        assert client.post(url + "/direct", json=report).json() == summary
        progress = client.get(url + "/progress").json()
        assert progress["direct"] == summary and progress["verified"] == 0
        print("DIRECT_HTTP_OK", summary)


if __name__ == "__main__":
    check(sys.argv[1])
