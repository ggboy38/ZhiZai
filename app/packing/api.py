"""Confirmed fleet plans and their exact, independently audited stack-1 work orders."""

import csv
import hashlib
import io
import json
from contextlib import closing

from fastapi import APIRouter, HTTPException, Query, Response

from app.packing import Order, distribution, sample, solve
from app.packing.gantry import Receipt, make_job, trace
from app.robotics.contract import Key
from app.robotics.stack import BAYS, FEED, VERSION


def digest(obj):
    return hashlib.sha256(json.dumps(obj, sort_keys=True).encode()).hexdigest()


def job(parent, pallet):
    """Adapter: local deck surface is y=0. Do not re-solve or change columns."""
    plan_id = digest([parent, pallet["id"], VERSION])
    targets = []
    boxes = []
    lifts = [0, 0]
    cursor = 0
    events = []
    for i, b in enumerate(sorted(pallet["items"], key=lambda a: (a["layer"], a["column"]))):
        box = {
            "code": b["code"],
            "kg": b["grams"] // 1000,
            "stop": pallet["stop"],
            "lane": 1,
            "x": cursor,
            "length": b["length"] // 10,
            "width": b["width"] // 10,
            "height": b["height"] // 10,
        }
        cursor += box["length"]
        boxes.append(box)
        events.append({"lane": 1, "code": box["code"], "action": "卸货", "stop": box["stop"]})
        k = b["column"]
        h = b["height"]
        x, z = FEED[i]
        gx, gz = BAYS[k]
        if (gx, gz) != (110 + b["y"] + b["width"] / 2, 280 + b["x"] + b["length"] / 2) or lifts[
            k
        ] != b["z"] - 20:
            raise ValueError("工位坐标不一致")
        targets.append(
            {
                "code": box["code"],
                "kg": box["kg"],
                "stop": box["stop"],
                "source": i,
                "column": k,
                "layer": b["layer"],
                "support": b["support"],
                "travel_mm": max(240, *lifts) + h + 30,
                "size": [b["width"] / 1000, h / 1000, b["length"] / 1000],
                "feed": [x / 1000, h / 2000, z / 1000],
                "goal": [gx / 1000, (lifts[k] + h / 2) / 1000, gz / 1000],
            }
        )
        lifts[k] += h
    snapshot = {
        "order": {"length": cursor, "width": 16, "height": 11, "lanes": 1, "capacity": 12},
        "plan": {"boxes": boxes, "events": events[::-1], "moves": 0},
    }
    batch = {
        "plan_id": plan_id,
        "bulk_id": parent,
        "pallet": pallet["id"],
        "peak_mm": max(lifts),
        "task_id": plan_id + "-stack-" + VERSION,
        "version": VERSION,
        "layout": "stack",
        "status": "READY",
        "targets": targets,
        "reason": "",
    }
    return {"pallet": pallet["id"], "snapshot": snapshot, "batch": batch}


def router(database):
    api = APIRouter(prefix="/api/v2")

    def connect():
        db = database()
        db.execute(
            "CREATE TABLE IF NOT EXISTS bulk_plans(id TEXT PRIMARY KEY, payload TEXT NOT NULL)"
        )
        db.execute(
            "CREATE TABLE IF NOT EXISTS robot_tasks(id TEXT PRIMARY KEY, plan_id TEXT, status TEXT, data TEXT)"
        )
        db.execute(
            "CREATE TABLE IF NOT EXISTS robot_runs(id TEXT PRIMARY KEY, task TEXT, data TEXT, clip TEXT, created TEXT DEFAULT CURRENT_TIMESTAMP)"
        )
        db.execute("CREATE INDEX IF NOT EXISTS runs_by_task ON robot_runs(task)")
        db.execute(
            "CREATE TABLE IF NOT EXISTS portal_runs(plan TEXT, tray TEXT, data TEXT, PRIMARY KEY(plan,tray))"
        )
        return db

    @api.get("/sample")
    def fixture(count: int = Query(100, ge=1, le=500), seed: int = Query(0, ge=0, le=1000000)):
        return sample(count, seed)

    @api.get("/distribution")
    def mixed(count: int = Query(500, ge=1, le=500), seed: int = Query(17, ge=0, le=1000000)):
        return distribution(count, seed)

    @api.get("/gantry-sample")
    def gantry_sample(
        count: int = Query(500, ge=1, le=500), seed: int = Query(17, ge=0, le=1000000)
    ):
        order = distribution(count, seed)
        order.gantry = True
        for box in order.boxes:
            box.vacuum = True
        return order

    def checked(order):
        result = solve(order)
        if order.gantry and not result["missing"]:
            try:
                for i in range(len(result["pallets"])):
                    job = make_job(order, result, i)
                    trace(job)
                    result["pallets"][i]["paths"] = job["paths"]
            except ValueError as exc:
                raise HTTPException(409, str(exc)) from exc
        return result

    @api.post("/preview")
    def preview(order: Order):
        return checked(order)

    @api.post("/confirm")
    def confirm(order: Order):
        result = checked(order)
        if result["missing"]:
            raise HTTPException(409, "仍有未装货箱，无法确认")
        excluded = set() if order.gantry else {"gantry", "barriers"}
        if not order.feed_lane:
            excluded.add("feed_lane")  # Keep existing order IDs for standard lanes.
        payload = order.model_dump(exclude=excluded)
        record = {
            "version": "portal-1" if order.gantry else "bulk-1",
            "order": payload,
            "result": result,
        }
        key = digest(record)
        with closing(connect()) as db, db:
            db.execute("INSERT OR IGNORE INTO bulk_plans VALUES(?,?)", (key, json.dumps(record)))
            for p in result["pallets"]:
                if p["robot"]:
                    task = job(key, p)["batch"]
                    db.execute(
                        "INSERT OR IGNORE INTO robot_tasks VALUES(?,?,?,?)",
                        (task["task_id"], task["plan_id"], task["status"], json.dumps(task)),
                    )
        return {"id": key}

    @api.get("/plans/{key}")
    def read(key: Key):
        with closing(connect()) as db:
            row = db.execute("SELECT payload FROM bulk_plans WHERE id=?", (key,)).fetchone()
        if not row:
            raise HTTPException(404, "找不到批量订单")
        return json.loads(row[0])

    def portal_plan(key):
        plan = read(key)
        if plan["version"] != "portal-1":
            raise HTTPException(409, "此订单未选择龙门工位")
        return Order(**plan["order"]), plan["result"]

    def completed(db, key):
        return {row[0] for row in db.execute("SELECT tray FROM portal_runs WHERE plan=?", (key,))}

    @api.get("/plans/{key}/gantry")
    def gantry(key: Key):
        o, result = portal_plan(key)
        with closing(connect()) as db:
            done = completed(db, key)
        jobs = [
            dict(**make_job(o, result, i), done=t["id"] in done, stop=t["stop"])
            for i, t in enumerate(result["pallets"])
        ]
        return {
            "id": key,
            "jobs": jobs,
            **({"feed_lane": o.feed_lane} if o.feed_lane else {}),
            "vehicle": o.vehicle,
            "walls": o.barriers,
            "strategy": result["strategy"],
            "routes": result["routes"],
            "count": len(o.boxes),
        }

    @api.post("/plans/{key}/gantry/{tray}")
    def submit(key: Key, tray: str, receipt: Receipt):
        o, result = portal_plan(key)
        trays = [p["id"] for p in result["pallets"]]
        if tray not in trays:
            raise HTTPException(404, "未知托号")
        index = trays.index(tray)
        job = make_job(o, result, index)
        if trace(job) != receipt.values:
            raise HTTPException(422, "关节编码、抓放停留或移载行程不符")
        with closing(connect()) as db, db:
            db.execute("BEGIN IMMEDIATE")
            if not set(trays[:index]).issubset(completed(db, key)):
                raise HTTPException(409, "前序托盘尚未完成")
            db.execute(
                "INSERT OR IGNORE INTO portal_runs VALUES(?,?,?)",
                (key, tray, receipt.model_dump_json()),
            )
        return {"pallet": tray, "placed": len(job["items"]), "ticks": len(receipt.values)}

    @api.get("/plans/{key}/queue")
    def queue(key: Key):
        batches = []
        manual = []
        plan = read(key)
        if plan["version"] == "portal-1":
            raise HTTPException(409, "请使用龙门工位队列")
        with closing(connect()) as db:
            for p in plan["result"]["pallets"]:
                if not p["robot"]:
                    manual.append(p["id"])
                    continue
                j = job(key, p)
                rows = db.execute(
                    "SELECT data FROM robot_runs WHERE task=? AND clip IS NOT NULL ORDER BY rowid DESC",
                    (j["batch"]["task_id"],),
                )
                completed = next(
                    (
                        r
                        for (raw,) in rows
                        if (r := json.loads(raw))["success"]
                        and r["mode"] in ("auto", "desktop", "vr")
                    ),
                    None,
                )
                batches.append(dict(**j, done=completed is not None, run=completed))
        return {
            "id": key,
            "batches": batches,
            "manual": manual,
            "count": len(plan["order"]["boxes"]),
        }

    @api.get("/plans/{key}/progress")
    def progress(key: Key):
        plan = read(key)
        if plan["version"] == "portal-1":
            with closing(connect()) as db:
                done = completed(db, key)
            trays = plan["result"]["pallets"]
            return {
                "kind": "gantry",
                "feed_lane": plan["order"].get("feed_lane", 0),
                "count": len(plan["order"]["boxes"]),
                "manual": [],
                "done": sorted(done),
                "pending": [p["id"] for p in trays if p["id"] not in done],
                "verified": sum(len(p["items"]) for p in trays if p["id"] in done),
            }
        q = queue(key)
        return {
            "count": q["count"],
            "manual": q["manual"],
            "verified": sum(t["run"]["placed"] for t in q["batches"] if t["done"]),
            "done": [t["pallet"] for t in q["batches"] if t["done"]],
            "pending": [t["pallet"] for t in q["batches"] if not t["done"]],
        }

    @api.get("/plans/{key}/manifest.csv")
    def manifest(key: Key):
        stream = io.StringIO()
        writer = csv.writer(stream)
        writer.writerow(
            [
                "计划编号",
                "车次",
                "装车顺序",
                "托号",
                "站次",
                "箱号",
                "托内Xmm",
                "托内Ymm",
                "底部Zmm",
                "托前端Xmm",
                "托左端Ymm",
                "长mm",
                "宽mm",
                "高mm",
                "毛重g",
                "层",
                "支撑箱",
                "水平旋转",
                "工位",
            ]
        )
        plan = read(key)
        for i, p in enumerate(plan["result"]["pallets"], 1):
            for a in p["items"]:
                writer.writerow(
                    [
                        key,
                        p["truck"],
                        i,
                        p["id"],
                        p["stop"],
                        a["code"],
                        a["x"],
                        a["y"],
                        a["z"],
                        p["x"],
                        p["y"],
                        a["length"],
                        a["width"],
                        a["height"],
                        a["grams"],
                        a["layer"],
                        a["support"],
                        int(a["rotated"]),
                        "龙门移载"
                        if plan["version"] == "portal-1"
                        else "待预检"
                        if p["robot"]
                        else "人工",
                    ]
                )
        return Response(
            stream.getvalue().encode("utf-8-sig"),
            media_type="text/csv",
            headers={"Content-Disposition": f'attachment; filename="bulk-{key[:10]}.csv"'},
        )

    return api
