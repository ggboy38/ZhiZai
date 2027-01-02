"""Exercise the export guard against one shifted frame in each camera."""

import argparse
from pathlib import Path

from app.export import compare_views, luma
from app.media import CAMERAS


def shifted(files, current, i):
    for j, frame in enumerate(luma(files)):
        yield current if j == i else frame


def check(root):
    for cam in CAMERAS:
        files = sorted((root / "dataset/videos" / ("observation.images." + cam)).rglob("*.mp4"))
        frames = luma(files)
        previous = next(frames)
        for i, current in enumerate(frames):
            if ((current - previous) ** 2).mean() > 10:
                break
            previous = current
        else:
            raise ValueError(f"Need motion in {cam} to test alignment")

        try:
            compare_views(luma(files), shifted(files, current, i), cam, i + 2)
        except ValueError as exc:
            if str(exc) != f"Shifted {cam} frame {i}":
                raise
            print("Detected", exc)
        else:
            raise AssertionError(f"Missed {cam} offset at {i}")


if __name__ == "__main__":
    cli = argparse.ArgumentParser()
    cli.add_argument("root", type=Path)
    check(cli.parse_args().root)
