"""Export frozen raw clips and validate a local LeRobotDataset v3 copy."""

import argparse
import json
import shutil
from pathlib import Path

from app import main, media


def pairs(clip):
    state = clip.initial
    for f in clip.frames:
        want = f.op == "close" if f.op in ("open", "close") else state.held
        yield state.q + state.tcp + [float(state.held)], f.command + [float(want)]
        state = f.after


def export(out, script=False, category=None):
    import av
    import numpy as np
    from lerobot.datasets.lerobot_dataset import LeRobotDataset

    with main.db() as db:
        rows = db.execute("""SELECT payload,(SELECT data FROM reviews WHERE reviews.id=clips.id
                          ORDER BY revision DESC LIMIT 1) FROM clips ORDER BY rowid""").fetchall()
    batch = []
    for raw, review in rows:
        c = main.Clip.model_validate_json(raw)
        if category and c.outcome != category:
            continue
        if script:
            if c.source != "script":
                continue
        elif (
            c.source != "pico"
            or c.mode != "formal"
            or not review
            or json.loads(review)["decision"] != "pass"
            or c.issues()
            or any(f.owner != "human" for f in c.frames)
            or (not category and c.outcome not in ("success", "corrected"))
        ):
            continue
        media.verify(main.ROOT / "media" / c.id, len(c.frames))
        batch.append((raw, c, review))
    if not batch:
        raise ValueError("No eligible recordings")
    out.mkdir(parents=True, exist_ok=False)
    features = {
        "observation.state": {
            "dtype": "float32",
            "shape": (14,),
            "names": [f"J{i}" for i in range(1, 7)]
            + ["x", "y", "z", "qx", "qy", "qz", "qw", "held"],
        },
        "action": {
            "dtype": "float32",
            "shape": (8,),
            "names": ["x", "y", "z", "qx", "qy", "qz", "qw", "vacuum"],
        },
    }
    for cam in media.CAMERAS:
        features["observation.images." + cam] = {
            "dtype": "video",
            "shape": (480, 640, 3),
            "names": ["height", "width", "channels"],
        }
    repo = "local/zhizai-script" if script else "local/zhizai-human"
    ds = LeRobotDataset.create(
        repo,
        30,
        features,
        root=out / "dataset",
        robot_type="zhizai-r6",
        vcodec="h264",
        video_backend="pyav",
    )
    manifest = []
    for idx, (raw, clip, review) in enumerate(batch):
        folder = out / "raw" / clip.id
        folder.mkdir(parents=True)
        (folder / "episode.json").write_bytes(raw)
        if review:
            (folder / "review.json").write_text(review, encoding="utf8")
        for name in ("overview.mp4", "wrist.mp4", "verified.json"):
            shutil.copyfile(main.ROOT / "media" / clip.id / name, folder / name)
        manifest.append(
            {
                "id": clip.id,
                "episode_index": idx,
                "length": len(clip.frames),
                "source": clip.source,
                "sha256": media.digest(folder / "episode.json"),
            }
        )
        with av.open(str(folder / "overview.mp4")) as a, av.open(str(folder / "wrist.mp4")) as b:
            for (state, action), overview, wrist in zip(
                pairs(clip), a.decode(video=0), b.decode(video=0), strict=True
            ):
                ds.add_frame(
                    {
                        "task": clip.task.kind,
                        "observation.state": np.asarray(state, dtype=np.float32),
                        "action": np.asarray(action, dtype=np.float32),
                        "observation.images.overview": overview.to_ndarray(format="rgb24"),
                        "observation.images.wrist": wrist.to_ndarray(format="rgb24"),
                    }
                )
        ds.save_episode(parallel_encoding=False)
    ds.finalize()
    (out / "manifest.json").write_text(json.dumps({"repo": repo, "episodes": manifest}, indent=2))
    validate(out)


def luma(paths):
    import av

    for path in paths:
        with av.open(str(path)) as container:
            for i, frame in enumerate(container.decode(video=0)):
                if (frame.width, frame.height) != (640, 480) or abs(frame.time - i / 30) > 0.001:
                    raise ValueError(f"Invalid dimensions or timestamp {path} frame {i}")
                yield frame.to_ndarray(format="gray")[::2, ::2].astype("float32")


def compare_views(original, encoded, cam, count):
    # A large margin separates a neighbouring frame match from ordinary H.264 noise.
    previous = None
    current = next(original, None)
    for i in range(count):
        following = next(original, None)
        frame = next(encoded, None)
        if current is None or frame is None:
            raise ValueError(f"Missing {cam} frame {i}")
        error = ((frame - current) ** 2).mean()
        for adjacent in (previous, following):
            if adjacent is not None and ((frame - adjacent) ** 2).mean() + 2 < error * 0.65:
                raise ValueError(f"Shifted {cam} frame {i}")
        if error > 225:
            raise ValueError(f"Image mismatch {cam} frame {i}")
        previous, current = current, following
    if current is not None or next(encoded, None) is not None:
        raise ValueError(f"Extra {cam} frames after {count}")


def validate(out):
    import numpy as np
    from lerobot.datasets.lerobot_dataset import LeRobotDataset

    index = json.loads((out / "manifest.json").read_text())
    if index["repo"] not in {"local/zhizai-script", "local/zhizai-human"}:
        raise ValueError("Unknown dataset")
    ds = LeRobotDataset(index["repo"], root=out / "dataset", video_backend="pyav")
    n = 0
    seen = set()
    for position, entry in enumerate(index["episodes"]):
        key = entry["id"]
        if (
            len(key) != 32
            or any(c not in "0123456789abcdef" for c in key)
            or key in seen
            or entry["episode_index"] != position
        ):
            raise ValueError(f"Invalid manifest entry {position}")
        seen.add(key)
        raw = out / "raw" / entry["id"]
        if media.digest(raw / "episode.json") != entry["sha256"]:
            raise ValueError("Raw hash")
        clip = main.Clip.model_validate_json((raw / "episode.json").read_bytes())
        if clip.id != key or clip.source != entry["source"]:
            raise ValueError(f"Episode identity {key}")
        media.verify(raw, len(clip.frames))
        if len(clip.frames) != entry["length"]:
            raise ValueError("Length")
        for i, (obs, act) in enumerate(pairs(clip)):
            row = ds.hf_dataset[n]
            if (
                int(row["episode_index"]) != entry["episode_index"]
                or int(row["frame_index"]) != i
                or abs(float(row["timestamp"]) - i / 30) > 0.0001
            ):
                raise ValueError(f"Index at {n}")
            np.testing.assert_allclose(row["observation.state"], obs, atol=1e-6)
            np.testing.assert_allclose(row["action"], act, atol=1e-6)
            if i in (0, len(clip.frames) - 1) or clip.frames[i].op in ("close", "open"):
                sample = ds[n]
                for cam in media.CAMERAS:
                    if tuple(sample["observation.images." + cam].shape) != (3, 480, 640):
                        raise ValueError(cam)
            n += 1
    if len(ds) != n:
        raise ValueError("Frame count")
    for cam in media.CAMERAS:
        original = (out / "raw" / e["id"] / f"{cam}.mp4" for e in index["episodes"])
        encoded = sorted((out / "dataset/videos" / ("observation.images." + cam)).rglob("*.mp4"))
        compare_views(luma(original), luma(encoded), cam, n)
    report = {"episodes": len(index["episodes"]), "frames": n, "cameras": 2, "repo": index["repo"]}
    (out / "checked.json").write_text(json.dumps(report))
    print(report)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    parser.add_argument("--scripts", action="store_true")
    parser.add_argument("--validate", action="store_true")
    parser.add_argument("--category", choices=["corrected", "success", "failed"])
    args = parser.parse_args()
    if args.validate:
        validate(args.output.resolve())
    else:
        export(args.output.resolve(), args.scripts, args.category)
