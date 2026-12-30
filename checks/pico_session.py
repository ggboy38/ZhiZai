"""Summarize one headset log capture. No inference of failed attempts or wearer identity."""

import json
import re
import sys
from pathlib import Path

SAMPLE = re.compile(r"\bVR_SAMPLE fps=(\d+(?:[.,]\d+)?) allocatedMiB=(\d+) boxes=(\d+)\b")


def summarize(log: str) -> dict:
    samples = []
    lessons = []
    recovered = []
    gaps = 0
    for line in log.splitlines():
        if match := SAMPLE.search(line):
            samples.append(
                {
                    "fps": float(match[1].replace(",", ".")),
                    "allocatedMiB": int(match[2]),
                    "boxes": int(match[3]),
                }
            )
        if "VR_LESSON " in line:
            result = json.loads(line.split("VR_LESSON ", 1)[1])
            if result["source"] == "vr":
                lessons.append(
                    {key: result[key] for key in ("box", "decision", "points", "rejections")}
                )
        if "DOCK_INPUT_GAP" in line:
            gaps += 1
        if match := re.search(r"\bDOCK_REACQUIRED ms=(\d+)", line):
            recovered.append(int(match[1]))
    return {
        "inputGaps": gaps,
        "reacquiredMs": recovered,
        "vrLessonEvents": lessons,
        "samples": samples,
        "minimumWindowFps": min((s["fps"] for s in samples), default=None),
        "peakSampledAllocatedMiB": max((s["allocatedMiB"] for s in samples), default=None),
    }


if __name__ == "__main__":
    data = Path(sys.argv[1]).read_bytes()
    encoding = "utf-16" if data.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig"
    print(json.dumps(summarize(data.decode(encoding)), ensure_ascii=False, indent=2))
