import json
from contextlib import closing
from typing import Literal

from fastapi import APIRouter, HTTPException, Query
from fastapi.routing import APIRoute

from app.robotics.contract import CELL, RESOURCES, Clip, Key, Result, Task, describe


class BoundedRoute(APIRoute):
    def get_route_handler(self):
        inner = super().get_route_handler()

        async def bounded(request):
            limit = 8192
            if request.url.path.endswith("/demonstrations"):
                limit = (
                    12_000_000
                    if request.url.path.endswith("-stack-stack-1/demonstrations")
                    else 6_000_000
                )
            if request.method == "POST":
                body = bytearray()
                async for chunk in request.stream():
                    if len(chunk) + len(body) > limit:
                        raise HTTPException(413, "记录过大")
                    body.extend(chunk)
                request._body = bytes(body)
            return await inner(request)

        return bounded


def router(database, read_plan, confirm_sample):
    api = APIRouter(prefix="/api/robotics", route_class=BoundedRoute)

    def connect():
        db = database()
        db.execute("""CREATE TABLE IF NOT EXISTS robot_tasks(
            id TEXT PRIMARY KEY, plan_id TEXT, status TEXT, data TEXT)""")
        db.execute("""CREATE TABLE IF NOT EXISTS robot_runs(
            id TEXT PRIMARY KEY, task TEXT, data TEXT, clip TEXT, created TEXT DEFAULT CURRENT_TIMESTAMP)""")
        db.execute("CREATE INDEX IF NOT EXISTS robot_by_task ON robot_runs(task)")
        return db

    @api.post("/sample")
    def sample():
        return confirm_sample(CELL["payload"])

    @api.post("/batch-sample")
    def batch_sample():
        return confirm_sample(
            json.loads((RESOURCES / "BatchOrder.json").read_text(encoding="utf-8"))
        )

    @api.post("/tasks")
    def create(req: Task):
        task = describe(req, read_plan(req.plan_id))
        with closing(connect()) as db, db:
            db.execute(
                "INSERT OR IGNORE INTO robot_tasks VALUES(?,?,?,?)",
                (req.key, req.plan_id, task["status"], json.dumps(task)),
            )
        return task

    @api.get("/tasks")
    def tasks(
        plan_id: Key | None = None,
        status: Literal["READY", "UNREACHABLE_TARGET"] | None = None,
        limit: int = Query(30, ge=1, le=100),
        offset: int = Query(0, ge=0, le=1000000),
    ):
        with closing(connect()) as db:
            rows = db.execute(
                """SELECT data FROM robot_tasks WHERE
                (? IS NULL OR plan_id=?) AND (? IS NULL OR status=?)
                ORDER BY rowid DESC LIMIT ? OFFSET ?""",
                (plan_id, plan_id, status, status, limit, offset),
            )
            return [json.loads(row[0]) for row in rows]

    def lookup(db, task_id):
        row = db.execute("SELECT data FROM robot_tasks WHERE id=?", (task_id,)).fetchone()
        if not row:
            raise HTTPException(404, "找不到任务")
        return json.loads(row[0])

    @api.get("/tasks/{task_id}")
    def detail(task_id: str):
        with closing(connect()) as db:
            return lookup(db, task_id)

    def save(task_id, result, clip=None):
        with closing(connect()) as db, db:
            task = lookup(db, task_id)
            if task["status"] != "READY":
                raise HTTPException(409, "目标超出工作站范围")
            if task["layout"] == "stack" and result.success and clip is None:
                raise HTTPException(422, "多层作业完成记录必须提交完整轨迹")
            try:
                (clip or result).check(task)
            except ValueError as e:
                raise HTTPException(422, str(e)) from e
            data = result.model_dump_json()
            blob = clip.model_dump_json() if clip else None
            db.execute(
                "INSERT OR IGNORE INTO robot_runs(id,task,data,clip) VALUES(?,?,?,?)",
                (result.id, task_id, data, blob),
            )
            saved = db.execute(
                "SELECT task,data,clip FROM robot_runs WHERE id=?", (result.id,)
            ).fetchone()
            if saved != (task_id, data, blob):
                raise HTTPException(409, "该记录 ID 已有其他内容")
        return {"id": result.id}

    @api.post("/tasks/{task_id}/runs")
    def post_run(task_id: str, result: Result):
        return save(task_id, result)

    @api.post("/tasks/{task_id}/demonstrations")
    def post_demo(task_id: str, clip: Clip):
        return save(task_id, clip.result, clip)

    def history(key, only_demo):
        with closing(connect()) as db:
            lookup(db, key)
            rows = db.execute(
                """SELECT data,created,clip IS NOT NULL FROM robot_runs
                WHERE task=? AND (?=0 OR clip IS NOT NULL) ORDER BY rowid DESC LIMIT 100""",
                (key, only_demo),
            )
            return [
                dict(**json.loads(data), created=date, download=bool(download))
                for data, date, download in rows
            ]

    @api.get("/tasks/{task_id}/runs")
    def runs(task_id: str):
        return history(task_id, False)

    @api.get("/tasks/{task_id}/demonstrations")
    def demos(task_id: str):
        return history(task_id, True)

    @api.get("/demonstrations/{demo_id}")
    def download(demo_id: str):
        with closing(connect()) as db:
            row = db.execute("SELECT clip FROM robot_runs WHERE id=?", (demo_id,)).fetchone()
            if not row or not row[0]:
                raise HTTPException(404, "找不到轨迹")
            return json.loads(row[0])

    return api
