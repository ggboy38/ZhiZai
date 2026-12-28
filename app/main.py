"""Local HTTP API and the Web client share one origin."""

import csv
import hashlib
import io
import json
import os
import sqlite3
from contextlib import closing
from pathlib import Path

from fastapi import FastAPI, HTTPException, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse, Response
from fastapi.staticfiles import StaticFiles
from pydantic import Field

from app.packing.api import router as packing_router
from app.planning import Order, StrictModel, analyze
from app.robotics.api import router

app = FastAPI(title="智载空间", version="0.11.0")
PLAN_VERSION = "0.2.0"  # Stable content identifiers across client releases
ROOT = Path(__file__).resolve().parents[1]


@app.exception_handler(RequestValidationError)
async def invalid_input(request: Request, exc: RequestValidationError):
    error = exc.errors()[0]
    field = ".".join(str(v) for v in error["loc"][1:])
    message = error["msg"].removeprefix("Value error, ")
    return JSONResponse({"detail": f"{field} {message}".strip()}, status_code=422)


@app.post("/api/analyze")
def preview(order: Order):
    return analyze(order)


class Selection(StrictModel):
    order: Order
    choice: int = Field(ge=0)


def database():
    conn = sqlite3.connect(os.environ.get("ZHIZAI_DB", ROOT / "plans.sqlite"), timeout=5)
    conn.execute("CREATE TABLE IF NOT EXISTS plans (id TEXT PRIMARY KEY, payload TEXT NOT NULL)")
    return conn


@app.post("/api/plans")
def confirm(selection: Selection):
    result = analyze(selection.order)
    options = [result["initial"], *result["options"]]
    if selection.choice >= len(options):
        raise HTTPException(422, "请重新选择方案")
    record = {"version": PLAN_VERSION, **selection.model_dump(), "plan": options[selection.choice]}
    payload = json.dumps(record, sort_keys=True, ensure_ascii=False)
    digest = hashlib.sha256(payload.encode()).hexdigest()
    with closing(database()) as db, db:
        db.execute("INSERT OR IGNORE INTO plans VALUES(?,?)", (digest, payload))
    return {"id": digest}


@app.get("/api/plans/{plan_id}")
def read_plan(plan_id: str):
    with closing(database()) as db:
        row = db.execute("SELECT payload FROM plans WHERE id=?", (plan_id,)).fetchone()
    if not row:
        raise HTTPException(404, "未找到该装车记录")
    return json.loads(row[0])


@app.get("/api/plans/{plan_id}/manifest.csv")
def manifest(plan_id: str):
    record = read_plan(plan_id)
    buf = io.StringIO()
    writer = csv.writer(buf)
    writer.writerow(
        [
            "方案编号",
            "装车顺序",
            "通道",
            "箱号",
            "站次",
            "重量kg",
            "距前壁cm",
            "长cm",
            "宽cm",
            "高cm",
        ]
    )
    for i, b in enumerate(record["plan"]["boxes"], 1):
        writer.writerow(
            [
                plan_id,
                i,
                b["lane"],
                b["code"],
                b["stop"],
                b["kg"],
                b["x"],
                b["length"],
                b["width"],
                b["height"],
            ]
        )
    return Response(
        buf.getvalue().encode("utf-8-sig"),
        media_type="text/csv",
        headers={"Content-Disposition": f'attachment; filename="load-{plan_id[:10]}.csv"'},
    )


app.include_router(router(database, read_plan, lambda data: confirm(Selection(**data))))
app.include_router(packing_router(database))
app.mount("/", StaticFiles(directory=ROOT / "web", html=True))
