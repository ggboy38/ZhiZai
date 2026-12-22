"""30 constructed feasible orders. Time in-process preview with validation + JSON."""

import math
import platform
import random
import time

from fastapi.testclient import TestClient

from app.main import app
from app.packing import sample, verify


def main():
    times = []
    successes = 0
    with TestClient(app) as client:
        for seed in range(1, 31):
            order = sample(100, seed)
            random.Random(700 + seed).shuffle(order.boxes)
            sizes = len({(b.length, b.width, b.height) for b in order.boxes})
            assert sizes >= 10
            payload = order.model_dump()
            start = time.perf_counter()
            response = client.post("/api/v2/preview", json=payload)
            result = response.raise_for_status().json()
            times.append(1000 * (time.perf_counter() - start))
            verify(order, result)
            successes += not result["missing"]
            print(seed, sizes, len(result["pallets"]), len(result["missing"]), round(times[-1], 2))
    p95 = sorted(times)[math.ceil(len(times) * 0.95) - 1]
    print(platform.python_version(), platform.system(), successes, "/30", "P95 ms", round(p95, 2))
    assert successes >= 29 and p95 <= 30000


if __name__ == "__main__":
    main()
