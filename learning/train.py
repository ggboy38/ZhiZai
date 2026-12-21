"""CPU behaviour cloning from complete RobotLab clips. The west scene stays unseen."""

import argparse
import itertools
import json
import math
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def angular(before, after):
    # Quaternion delta after * inverse(before), expressed in base coordinates.
    x, y, z, w = before
    a, b, c, d = after
    vec = [
        a * w - d * x - b * z + c * y,
        b * w - d * y - c * x + a * z,
        c * w - d * z - a * y + b * x,
    ]
    real = d * w + a * x + b * y + c * z
    norm = math.hypot(*vec)
    factor = 2 * math.atan2(norm, abs(real)) / max(norm, 1e-12) * (-1 if real < 0 else 1)
    return [v * factor / 0.025 for v in vec]


def examples(clip, sample_id, layout):
    r = clip["result"]
    frames = clip["frames"]
    if (
        not r["success"]
        or r["plan_id"] != sample_id
        or r["layout"] != layout
        or r["mode"] in {"policy", "replay"}
        or r["version"] != "cell-1"
        or r["ticks"] != len(frames)
        or any(f["tick"] != i for i, f in enumerate(frames))
    ):
        raise ValueError("Expected a complete successful cell-1 source clip in the assigned split")
    # Only the two fixed slots of the bundled teaching order are supported.
    index = 0
    for prev, f in itertools.pairwise(frames):
        if prev["op"] == "open" and not prev["fault"]:
            index += 1
        if f["fault"] or f["op"] == "hold" or index >= 2:
            continue
        pick = frames[0]["cargo"][7 * index : 7 * index + 3]
        tcp = prev["tcp"]
        obs = (
            prev["q"]
            + tcp
            + [
                pick[0],
                0.12,
                pick[2],
                0.22 + 0.24 * index,
                0.12,
                0.40,
                int(bool(prev["held"])),
                int(layout == "guard"),
            ]
        )
        command = f["command"]
        delta = [(a - b) / 0.006 for a, b in zip(command[:3], tcp[:3])]
        delta += angular(tcp[3:], command[3:])
        yield obs, delta, ["move", "close", "open"].index(f["op"])


def train(folder):
    import torch
    from torch import nn

    torch.manual_seed(38)
    torch.set_num_threads(1)
    key = json.loads((ROOT / "unity/Assets/Resources/CellPlan.json").read_text(encoding="utf8"))[
        "id"
    ]

    def load(scenes):
        rows = []
        for scene in scenes:
            files = [folder / (scene + ".json"), *sorted(folder.glob(scene + "-*.json"))]
            for file in files:
                clip = json.loads(file.read_text(encoding="utf8"))
                print(scene, clip["result"]["mode"], file.name)
                rows.extend(examples(clip, key, scene))
        x, y, op = zip(*rows)
        return torch.tensor(x, dtype=torch.float32), torch.tensor(y), torch.tensor(op)

    x, y, op = load(["plain", "guard"])
    vx, vy, vop = load(["east"])
    model = nn.Sequential(
        nn.Linear(21, 48), nn.ReLU(), nn.Linear(48, 48), nn.ReLU(), nn.Linear(48, 9)
    )
    optimizer = torch.optim.Adam(model.parameters(), lr=0.004)
    loss_action = nn.CrossEntropyLoss(weight=torch.tensor([1.0, 25.0, 25.0]))
    best = float("inf")
    for epoch in range(400):
        pred = model(x)
        loss = (pred[:, :6] - y).square().mean() + 0.1 * loss_action(pred[:, 6:], op)
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()
        with torch.no_grad():
            valid = model(vx)
            score = (
                (valid[:, :6] - vy).square().mean() + 0.1 * loss_action(valid[:, 6:], vop)
            ).item()
            if score < best:
                best = score
                chosen = epoch + 1
                weights = [
                    {"w": m.weight.flatten().tolist(), "b": m.bias.tolist()}
                    for m in model
                    if isinstance(m, nn.Linear)
                ]
    print(
        f"Train frames={len(x)} validation frames={len(vx)} epoch={chosen} validation loss={best:.6f}"
    )
    (folder / "network.json").write_text(
        json.dumps({"version": "cell-1", "layers": weights}, allow_nan=False)
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--folder", type=Path, default=ROOT / "local-data/bc")
    train(parser.parse_args().folder)
