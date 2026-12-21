"""Launch the Windows player against a temporary live service and saved snapshot."""

import argparse
import json
import os
import socket
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen

import uvicorn

from checks.six_box_fixture import six_box_plan


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path)
    parser.add_argument("--log", type=Path, required=True)
    parser.add_argument("--screenshot", type=Path)
    parser.add_argument("--robot", action="store_true")
    parser.add_argument(
        "--stack", action="store_true", help="verify six-box palletizing and replay"
    )
    parser.add_argument("--tool-view", action="store_true")
    parser.add_argument(
        "--evidence", type=Path, help="write a new synthetic auto clip for independent QA"
    )
    parser.add_argument("--count", type=int, choices=range(3, 7), default=6)
    args = parser.parse_args()
    if args.evidence and (not args.stack or args.evidence.exists()):
        parser.error("--evidence requires --stack and a new file")
    args.robot = args.robot or args.stack
    with tempfile.TemporaryDirectory() as tmp, socket.socket() as sock:
        os.environ["ZHIZAI_DB"] = str(Path(tmp) / "smoke.sqlite")
        sock.bind(("127.0.0.1", 0))
        url = f"http://127.0.0.1:{sock.getsockname()[1]}"
        server = uvicorn.Server(uvicorn.Config("app.main:app", log_level="warning"))
        worker = threading.Thread(target=server.run, kwargs={"sockets": [sock]}, daemon=True)
        worker.start()
        try:
            for _ in range(100):
                if server.started:
                    break
                time.sleep(0.05)
            if not server.started:
                raise RuntimeError("service did not start")
            record = six_box_plan()
            request = Request(
                url + "/api/plans",
                data=json.dumps({"order": record["order"], "choice": 2}).encode(),
                headers={"Content-Type": "application/json"},
                method="POST",
            )
            with urlopen(request, timeout=5) as answer:
                key = json.load(answer)["id"]
            if args.robot:
                sample = "batch-sample" if args.stack else "sample"
                with urlopen(
                    Request(url + "/api/robotics/" + sample, data=b"{}"), timeout=5
                ) as answer:
                    key = json.load(answer)["id"]
                if args.stack:
                    if args.count != 6:
                        payload = json.loads(
                            (
                                Path(__file__).resolve().parents[1]
                                / "unity/Assets/Resources/BatchOrder.json"
                            ).read_text(encoding="utf-8")
                        )
                        payload["order"]["boxes"] = payload["order"]["boxes"][: args.count]
                        with urlopen(
                            Request(
                                url + "/api/plans",
                                data=json.dumps(payload).encode(),
                                headers={"Content-Type": "application/json"},
                            ),
                            timeout=5,
                        ) as answer:
                            key = json.load(answer)["id"]
                    data = json.dumps({"plan_id": key, "layout": "stack"}).encode()
                    with urlopen(
                        Request(
                            url + "/api/robotics/tasks",
                            data=data,
                            headers={"Content-Type": "application/json"},
                        ),
                        timeout=5,
                    ) as answer:
                        batch = json.load(answer)
                        assert batch["status"] == "READY"
            command = [
                str(args.player.resolve()),
                "-logFile",
                str(args.log.resolve()),
                "-zhizai-api",
                url,
                "-zhizai-plan",
                key,
                "-robot-smoke" if args.robot else "-zhizai-smoke",
            ]
            if args.screenshot:
                if args.screenshot.exists():
                    raise RuntimeError("choose a new screenshot path")
                command += [
                    "-screen-width",
                    "1366",
                    "-screen-height",
                    "768",
                    "-zhizai-screenshot",
                    str(args.screenshot.resolve()),
                ]
            else:
                command += ["-batchmode", "-nographics"]
            if args.tool_view:
                command.append("-tool-view")
            subprocess.run(command, timeout=90 if args.stack else 40, check=True)
            output = args.log.read_text(encoding="utf-8", errors="replace")
            if args.robot:
                if "INDUSTRIAL_READY" not in output or "ROBOT_HTTP_OK" not in output:
                    raise RuntimeError("Robot test failed. Check the player log.")
                base = url + "/api/robotics/tasks"
                with urlopen(base + "?plan_id=" + key) as answer:
                    tasks = {t["layout"]: t["task_id"] for t in json.load(answer)}
                if args.stack:
                    with urlopen(base + "/" + tasks["stack"] + "/runs") as answer:
                        runs = json.load(answer)
                    assert {r["mode"] for r in runs} == {"auto", "replay"}
                    for r in runs:
                        assert (
                            r["success"]
                            and r["download"]
                            and r["placed"] == args.count
                            and r["blocks"] == 0
                        )
                        assert abs(r["path_m"] - batch["estimated_mm"] / 1000) < 0.005
                        with urlopen(url + "/api/robotics/demonstrations/" + r["id"]) as answer:
                            clip = json.load(answer)
                            frames = clip["frames"]
                        assert [f["held"] for f in frames if f["op"] == "close"] == [
                            b["code"] for b in batch["targets"]
                        ]
                        print("STACK_HTTP_OK", r["mode"], r["ticks"], r["path_m"], "m")
                        if r["mode"] == "auto":
                            if args.evidence:
                                with args.evidence.open("x", encoding="utf-8") as out:
                                    json.dump(clip, out, separators=(",", ":"))

                            # Exercise the real sync endpoint with the downloaded trace.
                            # Repeated submissions are idempotent. Missing final
                            # retraction must fail even if summary fields are forged.
                            def post_trace(record):
                                return urlopen(
                                    Request(
                                        base + "/" + tasks["stack"] + "/demonstrations",
                                        data=json.dumps(record).encode(),
                                        headers={"Content-Type": "application/json"},
                                    ),
                                    timeout=15,
                                )

                            with post_trace(clip) as answer:
                                assert json.load(answer)["id"] == r["id"]
                            end = max(i for i, f in enumerate(frames) if f["op"] == "open") + 9
                            clip["frames"] = frames[:end]
                            clip["result"].update(id="f" * 32, ticks=end)
                            try:
                                with post_trace(clip):
                                    raise AssertionError("missing retreat accepted")
                            except HTTPError as exc:
                                assert exc.code == 422 and "退让高度" in json.load(exc)["detail"]
                            with urlopen(base + "/" + tasks["stack"] + "/runs") as answer:
                                assert len(json.load(answer)) == 2
                            print("STACK_AUDIT_OK duplicate and incomplete retreat")
                    return
                for layout, modes in (
                    ("plain", {"test", "auto", "replay"}),
                    ("guard", {"test", "replay"}),
                ):
                    with urlopen(base + "/" + tasks[layout] + "/runs") as answer:
                        runs = json.load(answer)
                    assert {r["mode"] for r in runs if r["success"] and r["placed"] == 2} >= modes
                    if layout == "guard":
                        assert any(r["takeovers"] == 1 and r["blocks"] == 1 for r in runs)
                    print(
                        "ROBOT_HTTP_OK",
                        layout,
                        [(r["mode"], r["ticks"], r["blocks"]) for r in runs],
                    )
                return
            if "ZHIZAI_HTTP_OK" not in output:
                raise RuntimeError("The player did not confirm the live replay.")
            print("Windows read the stored plan and replayed stop 2; F was moved and restored.")
        finally:
            server.should_exit = True
            worker.join(5)


if __name__ == "__main__":
    if sys.platform != "win32":
        raise SystemExit("The smoke test requires the Windows standalone build.")
    main()
