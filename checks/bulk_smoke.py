"""Exercise the shipped Unity player, live API and receipt-based resume in a private DB."""

import argparse
import json
import os
import socket
import subprocess
import tempfile
import threading
import time
from pathlib import Path
from urllib.request import Request, urlopen

import uvicorn


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path)
    parser.add_argument("--seed", type=int, default=17)
    parser.add_argument("--count", type=int, default=100)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp, socket.socket() as sock:
        os.environ["ZHIZAI_DB"] = str(Path(tmp) / "bulk.sqlite")
        sock.bind(("127.0.0.1", 0))
        host = f"http://127.0.0.1:{sock.getsockname()[1]}"
        server = uvicorn.Server(uvicorn.Config("app.main:app", log_level="warning"))
        thread = threading.Thread(target=server.run, kwargs={"sockets": [sock]}, daemon=True)
        thread.start()

        def call(path, data=None):
            req = Request(
                host + "/api/v2/" + path,
                data=None if data is None else json.dumps(data).encode(),
                headers={"Content-Type": "application/json"},
            )
            with urlopen(req, timeout=20) as reply:
                return json.load(reply)

        try:
            for _ in range(150):
                if server.started:
                    break
                time.sleep(0.05)
            order = call(f"sample?count={args.count}&seed={args.seed}")
            key = call("confirm", order)["id"]
            endpoint = f"plans/{key}/queue"
            initial = call(endpoint)
            assert not initial["manual"] and not any(b["done"] for b in initial["batches"])
            for run in range(2):
                log = Path("local-data", f"bulk-{args.count}-{args.seed}-{run}.log").resolve()
                log.parent.mkdir(exist_ok=True)
                command = [
                    str(args.player.resolve()),
                    "-batchmode",
                    "-nographics",
                    "-robot",
                    "-bulk",
                    key,
                    "-bulk-check",
                    "-zhizai-api",
                    host,
                    "-logFile",
                    str(log),
                ]
                startup = None
                if os.name == "nt":
                    startup = subprocess.STARTUPINFO()
                    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
                subprocess.run(
                    command, check=True, timeout=max(180, args.count * 2), startupinfo=startup
                )
                raw = log.read_text(encoding="utf-8", errors="replace")
                assert "ADAPTIVE_OK reused=2" in raw and "SIMULATION COMPLETE" in raw
                assert raw.count("BULK_RECEIPT") == (len(initial["batches"]) if run == 0 else 0)
                after = call(endpoint)
                status = call(f"plans/{key}/progress")
                assert status["verified"] == args.count and not status["pending"]
                receipts = [t["run"] for t in after["batches"]]
                assert sum(r["placed"] for r in receipts) == args.count
                assert all(r["mode"] == "auto" and not r["blocks"] for r in receipts)
                print(
                    "VERIFIED",
                    run,
                    "cartons",
                    args.count,
                    "trays",
                    len(receipts),
                    "ticks",
                    sum(r["ticks"] for r in receipts),
                    "metres",
                    round(sum(r["path_m"] for r in receipts), 3),
                )
        finally:
            server.should_exit = True
            thread.join(15)


if __name__ == "__main__":
    main()
