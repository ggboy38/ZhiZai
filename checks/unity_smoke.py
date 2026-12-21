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
from urllib.request import Request, urlopen

import uvicorn

from checks.six_box_fixture import six_box_plan


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path)
    parser.add_argument("--log", type=Path, required=True)
    parser.add_argument("--screenshot", type=Path)
    parser.add_argument("--robot", action="store_true")
    parser.add_argument("--tool-view", action="store_true")
    args = parser.parse_args()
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
                with urlopen(
                    Request(url + "/api/robotics/sample", data=b"{}"), timeout=5
                ) as answer:
                    key = json.load(answer)["id"]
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
            subprocess.run(command, timeout=40, check=True)
            output = args.log.read_text(encoding="utf-8", errors="replace")
            if args.robot:
                if "INDUSTRIAL_READY" not in output or "ROBOT_HTTP_OK" not in output:
                    raise RuntimeError("Robot test failed. Check the player log.")
                base = url + "/api/robotics/tasks"
                with urlopen(base + "?plan_id=" + key) as answer:
                    tasks = {t["layout"]: t["task_id"] for t in json.load(answer)}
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
