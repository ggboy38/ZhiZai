"""Rebuild training views from recorded state, never from replaying commands."""

import hashlib
import json
import os
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory

from app import main

CAMERAS = ("overview", "wrist")


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def render(key, player):
    clip = main.lookup(key)
    count = len(clip["frames"])
    if not count:
        raise ValueError("Empty trajectory")
    dest = main.ROOT / "media" / key
    dest.mkdir(parents=True, exist_ok=True)
    if (dest / "verified.json").exists():
        verify(dest, count)
        return
    with TemporaryDirectory(dir=dest) as tmp:
        work = Path(tmp)
        raw = work / "raw.json"
        raw.write_text(json.dumps(clip, ensure_ascii=False), encoding="utf8")
        log = dest / "render.log"
        subprocess.run(
            [
                str(player),
                "-batchmode",
                "-logFile",
                str(log),
                "-render-clip",
                str(raw),
                "-frames",
                str(work),
            ],
            check=True,
            timeout=900,
        )
        if f"STUDIO_RENDER_OK {count}" not in log.read_text(encoding="utf8", errors="replace"):
            raise ValueError(f"Unity render failed. See {log}")
        hashes = {}
        for cam in CAMERAS:
            if len(list(work.glob(cam + "*.jpg"))) != count:
                raise ValueError(cam + " count mismatch")
            for n in range(count):
                if not (work / f"{cam}{n:05d}.jpg").is_file():
                    raise ValueError(f"{cam} missing {n}")
            out = work / f"{cam}.mp4"
            subprocess.run(
                [
                    "ffmpeg",
                    "-loglevel",
                    "error",
                    "-framerate",
                    "30",
                    "-i",
                    str(work / (cam + "%05d.jpg")),
                    "-pix_fmt",
                    "yuv420p",
                    "-c:v",
                    "libx264",
                    "-crf",
                    "16",
                    "-g",
                    "15",
                    "-movflags",
                    "+faststart",
                    str(out),
                ],
                check=True,
            )
            hashes[cam] = digest(out)
            out.replace(dest / out.name)
        info = {
            "id": key,
            "count": count,
            "fps": 30,
            "source": "unity_offline",
            "timing": "frame i = state before step i",
            "units": "metres, radians, Unity base XYZ, quaternion xyzw",
            "sha256": hashes,
            "resolution": [640, 480],
            "overview": {
                "fov_y": 46,
                "position": [0.16, 1.12, -0.9],
                "look_at": [0, 0.17, 0.39],
                "up": [0, 1, 0],
            },
            "wrist": {
                "fov_y": 92,
                "relative_to": "tcp",
                "position": [0.045, 0.055, 0],
                "look_at": [0, -0.025, 0],
                "up": [0, 0, 1],
            },
        }
        marker = work / "verified.json"
        marker.write_text(json.dumps(info, indent=2))
        marker.replace(dest / marker.name)


def verify(folder, count):
    info = json.loads((folder / "verified.json").read_text())
    if info["count"] != count or info["id"] != folder.name:
        raise ValueError("media identity mismatch")
    for cam in CAMERAS:
        if digest(folder / (cam + ".mp4")) != info["sha256"][cam]:
            raise ValueError(cam + " checksum mismatch")


def run():
    import argparse

    parser = argparse.ArgumentParser()
    parser.add_argument("--import-dir", type=Path)
    parser.add_argument("--player", type=Path, default=main.BASE / "unity/dist/Windows/ZhiZai.exe")
    args = parser.parse_args()
    if args.import_dir:
        for path in sorted(args.import_dir.glob("*.json")):
            raw = path.read_bytes()
            clip = main.Clip.model_validate_json(raw)
            if clip.source != "script":
                raise ValueError("Only script fixtures allowed")
            main.store(raw, clip.id)
    lock = main.ROOT / "render.lock"
    with main.db() as db:
        keys = [r[0] for r in db.execute("SELECT id FROM clips")]
    with lock.open("x") as handle:
        handle.write(str(os.getpid()))
    try:
        for key in keys:
            if main.lookup(key)["frames"]:
                render(key, args.player.resolve())
                print("checked", key, flush=True)
    finally:
        lock.unlink()


if __name__ == "__main__":
    run()
