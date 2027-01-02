"""Standalone raw package inspection. Standard Python 3.12 only."""

import hashlib
import json
import sys
from pathlib import Path


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def inspect(root):
    episodes = json.loads((root / "manifest.json").read_text(encoding="utf8"))["episodes"]
    seen = set()
    for entry in episodes:
        key = entry["id"]
        if len(key) != 32 or any(c not in "0123456789abcdef" for c in key) or key in seen:
            raise ValueError("Invalid or duplicate episode")
        seen.add(key)
        folder = root / "raw" / key
        path = folder / "episode.json"
        if digest(path) != entry["sha256"]:
            raise ValueError(key)
        clip = json.loads(path.read_bytes())
        meta = json.loads((folder / "verified.json").read_bytes())
        if (
            key != clip["id"]
            or key != meta["id"]
            or not entry["length"] == len(clip["frames"]) == meta["count"]
        ):
            raise ValueError("Inconsistent clip or length")
        for name in ("overview", "wrist"):
            if digest(folder / (name + ".mp4")) != meta["sha256"][name]:
                raise ValueError(key + " " + name)
        state = clip["initial"]
        print(key, clip["source"], clip["task"]["kind"], clip["outcome"])
        for i, frame in enumerate(clip["frames"]):
            if frame["step"] != i:
                raise ValueError(f"Missing step {i}")
            if frame["op"] in ("open", "close"):
                print(i, frame["op"], frame["fault"], state["held"], "->", frame["after"]["held"])
            state = frame["after"]
    print(len(seen), "verified")


if __name__ == "__main__":
    inspect(Path(sys.argv[1]))
