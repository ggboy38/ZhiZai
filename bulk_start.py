"""One local instance for Web planning and Windows batch simulation."""

import argparse
import json
import re
import socket
import subprocess
import threading
import time
import uuid
import webbrowser
from pathlib import Path
from urllib.request import Request, urlopen

import uvicorn

ROOT = Path(__file__).resolve().parent


def main():
    parser = argparse.ArgumentParser()
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--demo", type=int, choices=[100, 500])
    group.add_argument("--gantry", type=int, choices=[100, 500])
    parser.add_argument("--dock", action="store_true", help="Use R6 infeed for portal orders")
    parser.add_argument("--web-only", action="store_true", help="Print URL and serve without GUI")
    args = parser.parse_args()
    player = ROOT / "Windows/ZhiZai.exe"
    if not player.is_file():
        player = ROOT / "unity/dist/Windows/ZhiZai.exe"
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        host = f"http://127.0.0.1:{sock.getsockname()[1]}"
        server = uvicorn.Server(uvicorn.Config("app.main:app", log_level="warning"))
        thread = threading.Thread(target=server.run, kwargs={"sockets": [sock]}, daemon=True)
        thread.start()

        def api(path, data=None):
            req = Request(
                host + "/api/v2/" + path,
                data=None if data is None else json.dumps(data).encode(),
                headers={"Content-Type": "application/json"},
            )
            with urlopen(req, timeout=30) as reply:
                return json.load(reply)

        process = None
        try:
            for _ in range(300):
                if server.started:
                    break
                time.sleep(0.05)
            else:
                raise RuntimeError("本地服务启动超时")
            url = host + "/bulk.html"
            key = ""
            if args.demo or args.gantry:
                sample = "gantry-sample" if args.gantry else "sample"
                order = api(f"{sample}?count={args.demo or args.gantry}&seed=17")
                order["reference"] = f"run-{args.demo or args.gantry}-{uuid.uuid4().hex[:12]}"
                key = api("confirm", order)["id"]
                url += "?plan=" + key
            print("批量工作台", url, flush=True)
            if not args.web_only:
                webbrowser.open(url)
            if args.web_only or not player.is_file():
                if not args.web_only:
                    print("仅运行 Web。联动需要 Windows/ZhiZai.exe 或本地 Unity 构建。")
                thread.join()
                return
            print("保持本窗口开启。Unity 失焦暂停，返回后按 PAUSE 继续。")
            while True:
                if not key:
                    value = input("粘贴已确认的整单编号或链接，回车启动，输入 q 退出 > ").strip()
                    if value.lower() == "q":
                        break
                    match = re.fullmatch(r"(?:https?://[^?]+\?plan=)?([a-f0-9]{64})", value)
                    if not match:
                        print("编号应为 64 位小写十六进制字符")
                        continue
                    key = match[1]
                if process is not None and process.poll() is None:
                    print("已有 Unity 作业，请先退出客户端。")
                else:
                    try:
                        queue = api(f"plans/{key}/progress")
                        if queue["pending"]:
                            flag = "-gantry" if queue.get("kind") == "gantry" else "-bulk"
                            if args.dock and flag == "-gantry":
                                flag = "-dock"
                            print("续作编号", key, flush=True)
                            process = subprocess.Popen(
                                [str(player), "-robot", flag, key, "-zhizai-api", host]
                            )
                        else:
                            print("无待执行工位任务。人工托数", len(queue["manual"]))
                    except OSError as e:
                        print("启动失败，请检查本地计划和客户端", e)
                key = ""
        except (EOFError, KeyboardInterrupt):
            pass
        finally:
            server.should_exit = True
            thread.join(10)


if __name__ == "__main__":
    main()
