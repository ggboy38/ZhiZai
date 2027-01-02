"""Read an exported clip locally and list each completed pick/place pair."""

import argparse
import json
from pathlib import Path


def review(clip):
    frames = clip["frames"]
    result = clip["result"]
    if result["layout"] != "stack" or not result["success"] or result["ticks"] != len(frames):
        raise ValueError("需要完整、成功的多层轨迹")
    picked = None
    rows = []
    for tick, frame in enumerate(frames):
        if frame["tick"] != tick:
            raise ValueError("帧号不连续")
        if frame["fault"]:
            continue
        if frame["op"] == "close":
            if picked or not frame["held"]:
                raise ValueError("吸取状态错误")
            picked = (frame["held"], tick)
        if frame["op"] == "open":
            if not picked or frame["held"]:
                raise ValueError("释放状态错误")
            rows.append((*picked, tick))
            picked = None
    if (
        picked
        or not rows
        or len(rows) != result["placed"]
        or len({r[0] for r in rows}) != len(rows)
    ):
        raise ValueError("抓放配对或箱数异常")
    gap = frames[-1]["tcp"][1] - frames[rows[-1][2]]["tcp"][1]
    if gap < 0.029:
        raise ValueError("未见有效退让")
    return rows, round(gap * 1000, 1)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("clip", type=Path)
    args = parser.parse_args()
    rows, lift = review(json.loads(args.clip.read_text(encoding="utf-8-sig")))
    for code, start, stop in rows:
        print(f"{code}  吸取帧 {start}  释放帧 {stop}  持箱 {(stop - start) / 30:.2f} s")
    print(f"末箱退让 {lift} mm")


if __name__ == "__main__":
    main()
