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


def pico_check(serial, host, key, folder, log):
    """Run the development APK against only this test's private loopback server."""
    def adb(*args):
        return subprocess.check_output(
            ["adb", "-s", serial, *args], timeout=25, encoding="utf8", errors="replace"
        ).strip()

    package = "com.zhizai.rehearsal"
    port = "tcp:" + host.rsplit(":", 1)[1]
    path = f"/sdcard/Android/data/{package}/files/zhizai-dock-check.json"
    config = Path(folder, "job.json")
    config.write_text(json.dumps({"mode": "dock-check", "url": host, "id": key}), encoding="utf8")
    if not adb("shell", "pm", "path", package):
        raise RuntimeError("Install the ZhiZai development APK first")
    adb("reverse", "--no-rebind", port, port)
    activity = package + "/com.unity3d.player.UnityPlayerActivity"
    try:
        adb("shell", "input", "keyevent", "KEYCODE_WAKEUP")
        adb("push", str(config), path)
        adb("shell", "am", "start", "-S", "-n", activity)
        deadline = time.monotonic() + 120
        pid = ""
        while time.monotonic() < deadline:
            time.sleep(1)
            if "mWakefulness=Asleep" in adb("shell", "dumpsys", "power"):
                adb("shell", "input", "keyevent", "KEYCODE_WAKEUP")
            if not pid:
                pid = adb("shell", f"pidof {package} || true")
                if not pid:
                    screens = adb("shell", "dumpsys activity activities | grep mResumedActivity || true")
                    if "HandDialogActivity" in screens:
                        continue
                    if "com.pvr.vrshell" in screens or "com.pvr.tobhome" in screens:
                        adb("shell", "am", "start", "-n", activity)
                    continue
            raw = adb("logcat", "-d", "-t", "20000", "--pid=" + pid, "-s", "Unity")
            log.write_text(raw, encoding="utf8")
            if "PORTAL_FAILED" in raw or ("E Unity" in raw and "Exception" in raw):
                raise RuntimeError(raw[-1200:])
            if "PORTAL_END" in raw:
                if f"DOCK_ORDER id={key} " not in raw or "check=True" not in raw:
                    raise RuntimeError("Wrong order or test mode")
                return
        raise TimeoutError(f"Check the headset prompt and {log}")
    finally:
        adb("reverse", "--remove", port)
        if adb("shell", f"cat {path} 2>/dev/null || true") == config.read_text(encoding="utf8"):
            adb("shell", "rm", path)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path, nargs="?")
    parser.add_argument("--pico", metavar="SERIAL", help="Run dock regression on this idle headset")
    parser.add_argument("--seed", type=int, default=17)
    parser.add_argument("--count", type=int, default=100)
    parser.add_argument("--door-height", type=int)
    parser.add_argument("--feed-lane", type=int, choices=(0, 1, 2), default=0)
    parser.add_argument("--revise", action="store_true", help="Exercise a superseded Windows dock link")
    parser.add_argument("--gantry", action="store_true")
    parser.add_argument("--dock", action="store_true", help="R6 handoff and whole-truck loading")
    parser.add_argument(
        "--photo", type=Path, help="Render the gantry and the first six docked pallets"
    )
    args = parser.parse_args()
    if bool(args.player) == bool(args.pico):
        parser.error("Choose a player executable or --pico SERIAL")
    if args.pico:
        if args.photo:
            parser.error("--photo requires a desktop player")
        args.dock = True
    if args.revise and (args.pico or args.photo or not args.dock):
        parser.error("--revise requires a desktop --dock run without --photo")
    if args.feed_lane:
        args.dock = True
    if args.dock:
        args.gantry = True
    if args.photo and not args.gantry:
        parser.error("--photo needs --gantry")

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
            sample = "gantry-sample" if args.gantry else "sample"
            order = call(f"{sample}?count={args.count}&seed={args.seed}")
            if args.feed_lane:
                order["feed_lane"] = args.feed_lane
            if args.door_height is not None:
                order["vehicle"]["door_height"] = args.door_height
            key = call("confirm", order)["id"]
            kind = "gantry" if args.gantry else "bulk"
            endpoint = f"plans/{key}/" + ("gantry" if args.gantry else "queue")
            initial = call(endpoint)
            current = key
            if args.revise:
                swap = {"first": "T001", "second": "T002"}
                current = call(f"plans/{key}/revisions", {"swaps": [swap]})["id"]
                revised = call(endpoint)
                assert revised["id"] == current != key
                assert revised["jobs"][0]["dy"] == initial["jobs"][1]["dy"]
                initial = revised
            if args.feed_lane:
                assert initial["feed_lane"] == args.feed_lane
            jobs = initial["jobs" if args.gantry else "batches"]
            assert not initial.get("manual") and not any(b["done"] for b in jobs)
            for run in range(2):
                log = Path("local-data", f"{kind}-{args.count}-{args.seed}-{run}.log").resolve()
                if args.feed_lane:
                    log = log.with_name(f"lane{args.feed_lane}-" + log.name)
                log.parent.mkdir(exist_ok=True)
                if args.pico:
                    log = log.with_name("pico-" + log.name)
                    pico_check(args.pico, host, key, tmp, log)
                else:
                    command = [
                        str(args.player.resolve()),
                        "-batchmode",
                        "-nographics",
                        "-robot",
                        "-dock" if args.dock else "-" + kind,
                        key,
                        "-" + kind + "-check",
                        "-zhizai-api",
                        host,
                        "-logFile",
                        str(log),
                    ]
                    if args.photo:
                        log = args.photo.resolve().with_suffix(".log")
                        args.photo.resolve().parent.mkdir(parents=True, exist_ok=True)
                        command = [
                            str(args.player.resolve()),
                            "-dock" if args.dock else "-gantry",
                            key,
                            "-gantry-photo",
                            str(args.photo.resolve()),
                            "-zhizai-api",
                            host,
                            "-screen-fullscreen",
                            "0",
                            "-screen-width",
                            "1366",
                            "-screen-height",
                            "768",
                            "-logFile",
                            str(log),
                        ]
                    startup = None
                    if os.name == "nt":
                        startup = subprocess.STARTUPINFO()
                        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
                    started = time.time()
                    subprocess.run(
                        command,
                        check=True,
                        timeout=70 if args.photo else max(180, args.count * 2),
                        startupinfo=startup,
                    )
                raw = log.read_text(encoding="utf-8", errors="replace")
                if args.dock and not run and not args.photo:
                    eligible = sum(
                        0 < b["grams"] <= 6000
                        and 160 <= b["length"] <= 550
                        and 160 <= b["width"] <= 480
                        and 80 <= b["height"] <= 340
                        for b in order["boxes"]
                    )
                    assert f"DOCK_RESULT rail={eligible} " in raw
                    if args.feed_lane:
                        assert f" lane={args.feed_lane} detours=" in raw
                    print("R6_OK", eligible)
                if args.photo:
                    assert "PORTAL_RECEIPT T001" in raw and "Exception" not in raw
                    assert call(f"plans/{key}/progress")["done"] == [j["pallet"] for j in jobs[:6]]
                    for suffix in [".png", "-truck.png"]:
                        output = Path(str(args.photo) + suffix).stat()
                        assert output.st_size > 28000 and output.st_mtime >= started - 1
                    print("RENDER_OK", args.photo)
                    return
                if args.gantry:
                    if args.revise:
                        assert f"DOCK_ORDER id={current} " in raw
                        assert not call(f"plans/{key}/progress")["done"]
                    status = call(f"plans/{current}/progress")
                    assert status["verified"] == args.count and not status["pending"]
                    if args.pico:
                        assert raw.count("DOCK_RESTORE ") == (len(jobs) if run else 0)
                        assert status["done"] == [j["pallet"] for j in jobs]
                        if args.feed_lane:
                            assert "LAB_OK" in raw and "CARRY_OK" in raw
                        print("PICO_OK", run, key, status["verified"], len(status["done"]))
                    assert f"PORTAL_END {args.count}/{args.count}" in raw
                    assert raw.count("PORTAL_RECEIPT") == (len(jobs) if run == 0 else 0)
                    assert "PORTAL_INTERLOCK_OK" in raw and "PORTAL_FAILED" not in raw
                    print("GANTRY_OK", run, args.count, len(jobs), len({j["truck"] for j in jobs}))
                    continue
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
