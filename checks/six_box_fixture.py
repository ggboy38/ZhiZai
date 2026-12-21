"""Build the offline fixture from the same first-phase six-box CSV and service rules."""

import csv
import json
from pathlib import Path

from app.main import PLAN_VERSION, ROOT
from app.planning import Order, analyze

FIXTURE = ROOT / "unity" / "Assets" / "Resources" / "SixBox.json"


def six_box_plan():
    with (ROOT / "web" / "six.csv").open(encoding="utf-8-sig", newline="") as f:
        rows = csv.reader(f)
        next(rows)
        boxes = [
            dict(
                zip(
                    ("code", "stop", "kg", "length", "width", "height", "lane"),
                    [code, *map(int, numbers)],
                )
            )
            for code, *numbers in rows
        ]
    order = Order(length=300, width=80, height=80, capacity=200, lanes=1, boxes=boxes)
    return {
        "version": PLAN_VERSION,
        "order": order.model_dump(),
        "choice": 2,
        "plan": analyze(order)["options"][1],
    }


if __name__ == "__main__":
    Path(FIXTURE).parent.mkdir(parents=True, exist_ok=True)
    FIXTURE.write_text(
        json.dumps(six_box_plan(), ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
