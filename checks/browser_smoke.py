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

with TemporaryDirectory() as tmp:
    server = subprocess.Popen(
        [sys.executable, "-m", "uvicorn", "app.main:app", "--port", "8873"],
        env={**os.environ, "ZHIZAI_DB": str(Path(tmp) / "db.sqlite")},
    )
    try:
        for attempt in range(50):
            try:
                with socket.create_connection(("127.0.0.1", 8873), timeout=0.3):
                    break
            except OSError:
                time.sleep(0.2)
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch(executable_path=os.getenv("CHROMIUM_EXE"))
            page = browser.new_page()
            page.goto("http://127.0.0.1:8873/")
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
            browser.close()
    finally:
        server.terminate()
        server.wait(timeout=10)
