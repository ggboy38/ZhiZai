"""CI browser regression for the editor, rehearsal and exported manifest."""

import csv
import os
import re
import socket
import subprocess
import sys
import time
from pathlib import Path
from tempfile import TemporaryDirectory

from playwright.sync_api import expect, sync_playwright

with socket.socket() as probe:
    probe.bind(("127.0.0.1", 0))
    port = probe.getsockname()[1]

with TemporaryDirectory() as tmp:
    server = subprocess.Popen(
        [sys.executable, "-m", "uvicorn", "app.main:app", "--port", str(port)],
        env={**os.environ, "ZHIZAI_DB": str(Path(tmp) / "db.sqlite")},
    )
    try:
        for attempt in range(50):
            try:
                with socket.create_connection(("127.0.0.1", port), timeout=0.3):
                    break
            except OSError:
                time.sleep(0.2)
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch(executable_path=os.getenv("CHROMIUM_EXE"))
            page = browser.new_page()
            page.goto(f"http://127.0.0.1:{port}/")
            expect(page.locator(".choice")).to_have_count(2)
            page.click("#open")
            file = page.locator("#file")
            error = page.locator("#error")
            data = page.locator("#data")
            for content, message in ((b"x" * 65537, "64 KB"), (b"\xff", "UTF-8")):
                file.set_input_files(
                    {"name": "invalid.csv", "mimeType": "text/csv", "buffer": content}
                )
                expect(error).to_contain_text(message)
                expect(data).to_have_value("")
            header = "箱号,站次,重量kg,长cm,宽cm,高cm,通道"
            first = "001,1,20,40,40,40,1"
            for second, message in [
                (first, "与第 2 行重复"),
                ("X,1,-2,30,30,30,1", "第 3 行「重量kg」"),
                ("X,100,2,30,30,30,1", "第 3 行「站次」"),
                ("X,1,30,30,30,1", "第 3 行应为 7 列"),
            ]:
                data.fill(f"{header}\n{first}\n{second}")
                page.click("#submit")
                expect(error).to_contain_text(message)
            valid_csv = f"{header}\r\n{first}"
            file.set_input_files(
                {
                    "name": "valid.csv",
                    "mimeType": "text/csv",
                    "buffer": valid_csv.encode("utf-8-sig"),
                }
            )
            expect(data).to_have_value(valid_csv.replace("\r\n", "\n"))
            expect(error).to_have_text("")
            page.click("#submit")
            expect(page.locator("#mass")).to_contain_text("1 箱")
            page.click("#open")
            page.click("#sample")
            expect(page.locator("#field-lanes")).to_have_value("1")
            page.fill("#field-capacity", "99")
            page.click("#submit")
            expect(page.locator("#error")).to_contain_text("超出额定载重")
            page.fill("#field-capacity", "200")
            page.click("#submit")
            expect(page.locator(".choice")).to_have_count(4)
            page.locator(".choice").nth(2).click()
            page.select_option("#station", "3")
            expect(page.locator("#action")).to_contain_text("暂移 F")
            with page.expect_download() as download:
                page.click("#save")
            expect(page.locator("#saved-plan-id")).to_have_value(re.compile(r"^[0-9a-f]{64}$"))
            with download.value.path().open(encoding="utf-8-sig") as stream:
                rows = list(csv.reader(stream))
            assert [r[3] for r in rows[1:]] == list("ECDFAB")
            assert rows[1][0] == page.locator("#saved-plan-id").input_value()
            page.click("a[href^='robot.html?plan=']")
            page.click("#create")
            expect(page.locator("#note")).to_contain_text("UNREACHABLE_TARGET")
            page.select_option("#layout", "guard")
            page.click("#sample")
            expect(page.locator("#summary")).to_contain_text("P02")
            expect(page.locator("#summary")).to_contain_text("460, 60, 400")
            expect(page.locator("#records")).to_contain_text("尚未上传")
            page.click("#batch")
            expect(page.locator("#route-table tbody tr")).to_have_count(6)
            expect(page.locator(".tower .tier")).to_have_count(6)
            expect(page.locator("#summary")).to_contain_text("290 mm")
            expect(page.locator(".footing").first).to_contain_text("6 / 6 kg")
            page.click("#sample")
            expect(page.locator("#pallet")).to_be_hidden()
            expect(page.locator("#layout")).to_have_value("plain")
            page.set_viewport_size({"width": 1440, "height": 975})
            errors = []
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.goto(f"http://127.0.0.1:{port}/bulk.html")
            expect(page.locator("#sub")).to_contain_text("12 种尺寸")
            expect(page.locator("#metrics")).to_contain_text("100 / 20")
            if os.getenv("BULK_PREVIEW"):
                page.screenshot(path="local-data/first070.png", full_page=True)
            page.click("#focus")
            expect(page.locator("#focus")).to_have_text("整车查看")
            page.select_option("#preset", "a100")
            expect(page.locator("#sub")).to_contain_text("3 种尺寸")
            page.locator("#timeline button").nth(1).click()
            expect(page.locator("#metrics")).to_contain_text("1187.5 mm")
            page.locator("#timeline button").last.click()
            expect(page.locator("#meta")).to_contain_text("卸空")
            page.click("#commit")
            expect(page.locator("#runs")).to_contain_text("0 / 100")
            page.reload()
            expect(page.locator("#manifest")).to_be_visible()
            page.select_option("#preset", "fleet")
            expect(page.locator("#truck option")).to_have_count(5)
            page.select_option("#truck", "4")
            page.select_option("#preset", "general")
            expect(page.locator("#dispatch")).to_contain_text("人工")
            expect(page.locator("#sub")).to_contain_text("32 种尺寸")
            expect(page.locator("#sub")).to_contain_text("55 托")
            expect(page.locator("#sub")).to_contain_text("4 车")
            if os.getenv("BULK_PREVIEW"):
                page.screenshot(path="local-data/distribution070.png", full_page=True)
            page.click("#edit")
            page.fill("#vehicle-capacity", "10")
            page.locator("#form button.primary").click()
            expect(page.locator("#why")).to_contain_text("500 箱未装入")
            expect(page.locator("#commit")).to_be_disabled()
            page.select_option("#preset", "portal")
            expect(page.locator("#routePanel")).to_be_visible()
            page.select_option("#piece", "1")
            expect(page.locator("#pathMap polyline")).to_have_count(1)
            page.click("#edit")
            page.select_option("#feedLane", "2")
            page.locator("#form button.primary").click()
            expect(page.locator("#dispatch")).to_contain_text("狭窄侧通道")
            page.click("#edit")
            expect(page.locator("#feedLane")).to_have_value("2")
            page.select_option("#gate", "closed")
            page.locator("#form button.primary").click()
            expect(page.locator("#error")).to_contain_text("载货路径封闭")
            page.click("#close")
            page.click("#commit")
            expect(page.locator("#runs")).to_contain_text("0 / 500")
            link = page.locator("#headset")
            expect(link).to_be_visible()
            config = link.evaluate("a => JSON.parse(decodeURIComponent(a.href.split(',')[1]))")
            assert config == {
                "mode": "dock",
                "url": f"http://127.0.0.1:{port}",
                "id": page.locator("#key").inner_text(),
            }
            if os.getenv("BULK_PREVIEW"):
                page.screenshot(path="local-data/gantry080.png", full_page=True)
            revision = page.request.post(
                f"http://127.0.0.1:{port}/api/v2/plans/{config['id']}/revisions",
                data={"swaps": [{"first": "T001", "second": "T002"}]},
            )
            assert revision.ok, revision.text()
            current = revision.json()["id"]
            assert current != config["id"]
            page.click("#refresh")
            expect(page.locator("#key")).to_have_text(current)
            expect(page.locator("#manifest")).to_have_attribute("href", f"/api/v2/plans/{current}/manifest.csv")
            url = f"http://127.0.0.1:{port}/api/v2/plans/{current}"
            order = page.request.get(url).json()["order"]
            item = next(b for b in order["boxes"] if b["grams"] <= 6000)
            cargo = {k: item[k] for k in ("code", "length", "width", "height", "grams", "limit", "stop")}
            jobs = page.request.get(url + "/gantry").json()["jobs"]
            truck = next(j["truck"] for j in jobs if any(b["code"] == item["code"] for b in j["items"]))
            report = {"truck": truck, "scenario": 0, "items": [dict(cargo, slot=0, bottom=0)]}
            response = page.request.post(url + "/direct", data=report)
            assert response.ok, response.text()
            page.click("#refresh")
            expect(page.locator("#directRun")).to_contain_text("直装仿真复核")
            expect(page.locator("#runs")).to_contain_text("0 / 500")
            assert not errors, errors
            browser.close()
    finally:
        server.terminate()
        server.wait(timeout=10)
