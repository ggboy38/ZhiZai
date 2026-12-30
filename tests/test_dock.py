import json
from pathlib import Path

import pytest

from checks.dock_sample import fixture


@pytest.mark.parametrize(
    "resource,total,trays", [("DockPractice", 32, 8), ("DockFleet", 500, 55), ("Dock180", 180, 11)]
)
def test_planner_matches_dock(resource, total, trays):
    reference = json.loads(
        Path(f"unity/Assets/Resources/{resource}.json").read_text(encoding="utf8")
    )
    assert fixture(resource == "DockPractice", resource == "Dock180") == reference
    assert reference["count"] == total
    jobs = reference["jobs"]
    assert len(jobs) == trays and len({j["pallet"] for j in jobs}) == trays
    assert min(j["dx"] for j in jobs) == -9380
    assert all(j["stop"] > 0 and not j["done"] for j in jobs)
    if total == 500:
        assert len(reference["routes"]) == 4
        assert len({j["dy"] for j in jobs}) == 2
        assert max(j["dx"] for j in jobs) == -1820
    assert all(a["limit"] >= 0 and a["vacuum"] for j in jobs for a in j["items"])
    assert len({a["code"] for j in jobs for a in j["items"]}) == total
