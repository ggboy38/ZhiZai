"""CI browser regression for the editor, rehearsal and exported manifest."""

import csv
import re
import socket
import subprocess
import sys
import time
from tempfile import TemporaryDirectory
from pathlib import Path
import os

from playwright.sync_api import sync_playwright, expect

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
            browser.close()
    finally:
        server.terminate()
        server.wait(timeout=10)
