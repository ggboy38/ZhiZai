"""Single workstation API. Keep the service on loopback, including USB reverse."""

import json
import math
import os
import shutil
import sqlite3
import struct
import subprocess
import sys
import threading
from contextlib import contextmanager
from pathlib import Path
from typing import Annotated, Literal
from urllib.parse import urlsplit
from uuid import uuid4

from fastapi import FastAPI, HTTPException, Query, Request
from fastapi.responses import FileResponse, JSONResponse
from fastapi.staticfiles import StaticFiles
from pydantic import BaseModel, ConfigDict, Field, ValidationError, model_validator

from app.audit import HOME, forward, matches, relative

BASE = Path(__file__).resolve().parents[1]
ROOT = Path(os.environ.get("ZHIZAI_STUDIO", BASE / "local-data/studio"))
TASKS = json.loads((BASE / "unity/Assets/Resources/Tasks.json").read_text())["tasks"]
CAT = {t["kind"]: t for t in TASKS}
app = FastAPI(title="智载 · 示教工作站", version="2.0")
api = "/api/v2"
Key = Annotated[str, Field(pattern=r"^[0-9a-f]{32}$")]
Pose = Annotated[list[float], Field(min_length=7, max_length=7)]
Kind = Literal["pick", "correct", "orient", "avoid"]


class Model(BaseModel):
    model_config = ConfigDict(extra="forbid", allow_inf_nan=False)


class TaskInput(Model):
    kind: Kind
    x: float = Field(ge=-0.40, le=-0.28)
    z: float = Field(ge=0.36, le=0.45)
    yaw: float = Field(ge=-40, le=40)


class Task(Model):
    kind: Kind
    x: float
    z: float
    yaw: float
    id: str
    model: str
    version: Literal["studio-1"]
    size: Annotated[list[float], Field(min_length=3, max_length=3)]
    mass: float
    barrier: bool


class State(Model):
    q: list[float] = Field(min_length=6, max_length=6)
    tcp: Pose
    cargo: Pose
    held: bool


class Frame(Model):
    step: int
    time: float
    input_time: float
    input_seq: int
    grip: bool
    fine: bool
    trigger: bool
    tracked: bool
    hand: list[float] | None = None
    command: Pose
    op: Literal["move", "hold", "open", "close"]
    owner: Literal["human", "script", "assist"]
    fault: str
    after: State


class Marker(Model):
    name: str
    step: int
    time: float


def valid_rotation(p):
    return abs(sum(x * x for x in p[3:]) - 1) < 0.001


class Clip(Model):
    id: Key
    operator_id: str = Field(min_length=1, max_length=48)
    source: Literal["pico", "desktop", "script"]
    mode: Literal["formal", "practice"]
    outcome: Literal["success", "corrected", "failed", "aborted"]
    task: Task
    initial: State
    frames: list[Frame] = Field(max_length=5400)
    events: list[Marker]

    @model_validator(mode="after")
    def check(self):
        before = self.initial
        if not matches(forward(HOME), before.tcp) or math.dist(before.q, HOME) > 0.0001:
            raise ValueError("initial pose")
        attachment = None
        previous = -1
        rejected = False
        limits = [
            (-1.52, 1.52),
            (-0.5, 2.1),
            (-2.72, -0.15),
            (-2.9, 2.9),
            (-1.48, 1.48),
            (-3.05, 3.05),
        ]
        if (
            before.held
            or math.dist(before.cargo[:3], [self.task.x, self.task.size[1] / 2, self.task.z])
            > 0.0001
        ):
            raise ValueError("initial state")
        if (
            not self.events
            or self.events[-1].name != self.outcome
            or self.events[-1].step != len(self.frames)
        ):
            raise ValueError("terminal marker")
        for i, f in enumerate(self.frames):
            a = f.after
            if not matches(forward(a.q), a.tcp):
                raise ValueError(f"forward kinematics at {i}")
            if before.held and not matches(relative(a.tcp, a.cargo), attachment):
                raise ValueError(f"rigid grip at {i}")
            if f.step != i or f.time < previous or f.input_time > f.time:
                raise ValueError(f"time or sequence at {i}")
            if not all(valid_rotation(p) for p in (f.command, a.tcp, a.cargo)):
                raise ValueError(f"rotation at {i}")
            if any(
                not lo - 0.00001 <= v <= hi + 0.00001 or abs(v - b) > 2.5 / 30 + 0.0001
                for v, b, (lo, hi) in zip(a.q, before.q, limits)
            ):
                raise ValueError(f"joint at {i}")
            if (f.op != "move" or f.fault) and math.dist(a.q, before.q) > 0.0001:
                raise ValueError(f"unexpected motion at {i}")
            if (not before.held or f.op != "move" or f.fault) and math.dist(
                a.cargo, before.cargo
            ) > 0.0001:
                raise ValueError(f"unexpected payload at {i}")
            held = before.held
            if f.op in ("close", "open"):
                if f.fault:
                    rejected = True
                else:
                    if held != (f.op == "open"):
                        raise ValueError(f"grip at {i}")
                    if f.op == "close":
                        contact = [a.cargo[0], a.cargo[1] + self.task.size[1] / 2, a.cargo[2]]
                        if (
                            math.dist(contact, a.tcp[:3]) > 0.00901
                            or abs(contact[1] - a.tcp[1]) > 0.00151
                            or abs(a.tcp[6]) < math.cos(math.radians(1.01))
                        ):
                            raise ValueError(f"grasp contact at {i}")
                        attachment = relative(a.tcp, a.cargo)
                    held = not held
            if a.held != held:
                raise ValueError(f"attachment at {i}")
            before = a
            previous = f.time
        if self.outcome in ("success", "corrected"):
            angle = math.radians(self.task.yaw) / 2
            target = [0.325, self.task.size[1] / 2, 0.42]
            if (
                not self.frames
                or self.frames[-1].op != "open"
                or self.frames[-1].fault
                or before.held
                or math.dist(before.cargo[:3], target) > 0.0121
                or abs(before.cargo[4] * math.sin(angle) + before.cargo[6] * math.cos(angle))
                < math.cos(math.radians(1.01))
                or rejected != (self.outcome == "corrected")
            ):
                raise ValueError("placement or correction")
        return self

    def issues(self):
        out = []
        if not self.frames:
            out.append("EMPTY")
        if any(e.name in ("tracking_lost", "focus_lost") for e in self.events):
            out.append("INTERRUPTED")
        if self.source == "pico" and any(
            not f.tracked or not f.hand or len(f.hand) != 7 or not valid_rotation(f.hand)
            for f in self.frames
        ):
            out.append("TRACKING")
        if self.source == "pico" and any(
            f.op in ("close", "open") and not f.trigger for f in self.frames
        ):
            out.append("MISSING_TRIGGER")
        if self.source == "pico":
            if not self.operator_id.strip() or self.operator_id == "local":
                out.append("UNASSIGNED_OPERATOR")
            if self.mode == "formal" and any(f.owner != "human" for f in self.frames):
                out.append("NON_MANUAL")
            if any(
                f.input_seq < 1
                or f.input_time < 0
                or (
                    i
                    and (
                        f.input_seq < self.frames[i - 1].input_seq
                        or f.input_time < self.frames[i - 1].input_time
                    )
                )
                for i, f in enumerate(self.frames)
            ):
                out.append("INPUT_ORDER")
        if self.task.kind == "correct" and self.outcome == "success":
            out.append("NO_CORRECTION")
        if self.outcome == "aborted":
            out.append("ABORTED")
        return out


@contextmanager
def db():
    ROOT.mkdir(parents=True, exist_ok=True)
    conn = sqlite3.connect(ROOT / "studio.sqlite", timeout=5)
    conn.row_factory = sqlite3.Row
    try:
        with conn:
            conn.executescript("""
            CREATE TABLE IF NOT EXISTS tasks(id TEXT PRIMARY KEY, payload TEXT);
            CREATE TABLE IF NOT EXISTS clips(id TEXT PRIMARY KEY, payload BLOB, summary TEXT);
            CREATE TABLE IF NOT EXISTS reviews(id TEXT, revision INTEGER, data TEXT, PRIMARY KEY(id,revision));
            """)
            yield conn
    finally:
        conn.close()


@app.post(api + "/tasks")
def publish(body: TaskInput):
    if (body.kind == "orient") != (abs(body.yaw) >= 5) or (body.kind != "orient" and body.yaw != 0):
        raise HTTPException(422, "定向任务角度至少 5°，其他任务应为 0°")
    t = {**CAT[body.kind], **body.model_dump(), "id": uuid4().hex}
    with db() as c:
        c.execute("INSERT INTO tasks VALUES(?,?)", (t["id"], json.dumps(t)))
    return t


@app.get(api + "/tasks/current")
def current():
    with db() as c:
        r = c.execute("SELECT payload FROM tasks ORDER BY rowid DESC LIMIT 1").fetchone()
    if not r:
        raise HTTPException(404, "请先发布任务")
    return json.loads(r[0])


def store(raw: bytes, key: str):
    try:
        clip = Clip.model_validate_json(raw)
    except (ValidationError, IndexError) as exc:
        raise HTTPException(422, str(exc)[:400]) from exc
    if key != clip.id:
        raise HTTPException(409, "编号不匹配")
    with db() as c:
        task = clip.task
        r = c.execute("SELECT payload FROM tasks WHERE id=?", (task.id,)).fetchone()
        expected = json.loads(r[0]) if r else CAT.get(task.id)

        # Unity serializes single precision values, compare their IEEE 754 representation.
        def packed(v):
            if any(abs(n) > 100 for n in (v["x"], v["z"], v["yaw"], v["mass"], *v["size"])):
                raise HTTPException(422)
            return struct.pack("<7f", v["x"], v["z"], v["yaw"], v["mass"], *v["size"])

        if (
            not expected
            or packed(task.model_dump()) != packed(expected)
            or any(
                getattr(task, k) != expected[k]
                for k in ("id", "kind", "model", "barrier", "version")
            )
        ):
            raise HTTPException(409, "任务快照不匹配")
        summary = {
            "id": key,
            "kind": task.kind,
            "model": task.model,
            "source": clip.source,
            "actor": clip.operator_id,
            "mode": clip.mode,
            "outcome": clip.outcome,
            "count": len(clip.frames),
            "issues": clip.issues(),
            "manual": all(f.owner == "human" for f in clip.frames),
        }
        c.execute("INSERT OR IGNORE INTO clips VALUES(?,?,?)", (key, raw, json.dumps(summary)))
        if c.execute("SELECT payload FROM clips WHERE id=?", (key,)).fetchone()[0] != raw:
            raise HTTPException(409, "同一编号内容不同")
    return summary


@app.put(api + "/episodes/{key}/parts/{n}")
async def upload(key: Key, n: int, request: Request):
    if not 0 <= n < 16:
        raise HTTPException(413)
    buf = bytearray()
    async for chunk in request.stream():
        if len(buf) + len(chunk) > 1048576:
            raise HTTPException(413)
        buf.extend(chunk)
    if not buf:
        raise HTTPException(422)
    folder = ROOT / "parts" / key
    folder.mkdir(parents=True, exist_ok=True)
    part = folder / str(n)
    if part.exists():
        if part.read_bytes() != buf:
            raise HTTPException(409)
    else:
        tmp = folder / f"{n}.tmp"
        tmp.write_bytes(buf)
        tmp.replace(part)
    return {"part": n}


@app.put(api + "/episodes/{key}/finalize")
async def finalize(key: Key, request: Request):
    value = await request.body()
    if not value.isdigit() or len(value) > 2 or not 1 <= int(value) <= 16:
        raise HTTPException(422)
    parts = [ROOT / "parts" / key / str(i) for i in range(int(value))]
    missing = [i for i, p in enumerate(parts) if not p.exists()]
    if missing:
        raise HTTPException(409, {"missing": missing})
    return store(b"".join(p.read_bytes() for p in parts), key)


def lookup(key):
    with db() as c:
        r = c.execute("SELECT payload FROM clips WHERE id=?", (key,)).fetchone()
    if not r:
        raise HTTPException(404)
    return json.loads(r[0])


@app.get(api + "/episodes/{key}")
def detail(key: Key):
    return lookup(key)


def media_ready(key):
    return (ROOT / "media" / key / "verified.json").exists()


def exportable(summary, category):
    outcomes = ("corrected", "success") if category == "accepted" else (category,)
    return (
        summary["source"] == "pico"
        and summary["mode"] == "formal"
        and summary["manual"]
        and not summary["issues"]
        and summary["outcome"] in outcomes
        and media_ready(summary["id"])
    )


@app.get(api + "/episodes")
def history(
    offset: int = Query(0, ge=0),
    limit: int = Query(25, ge=1, le=100),
    kind: str = "",
    source: str = "",
    outcome: str = "",
    actor: str = "",
):
    rows = []
    with db() as c:
        for row in (
            c.execute("""SELECT summary,(SELECT data FROM reviews WHERE reviews.id=clips.id
                                  ORDER BY revision DESC LIMIT 1) FROM clips ORDER BY rowid DESC""")
        ):
            d = json.loads(row[0])
            if any(
                v and v != d[k]
                for k, v in {
                    "kind": kind,
                    "source": source,
                    "outcome": outcome,
                    "actor": actor,
                }.items()
            ):
                continue
            d["review"] = json.loads(row[1]) if row[1] else {"revision": 0, "decision": "pending"}
            d["media"] = media_ready(d["id"])
            d["qualified"] = d["review"]["decision"] == "pass" and exportable(d, "accepted")
            rows.append(d)
    return {
        "total": len(rows),
        "qualified": sum(d["qualified"] for d in rows),
        "items": rows[offset : offset + limit],
    }


@app.get(api + "/episodes/{key}/reviews")
def review_history(key: Key):
    with db() as c:
        if not c.execute("SELECT 1 FROM clips WHERE id=?", (key,)).fetchone():
            raise HTTPException(404)
        return [
            json.loads(r[0])
            for r in c.execute("SELECT data FROM reviews WHERE id=? ORDER BY revision DESC", (key,))
        ]


class Review(Model):
    reviewer: str = Field(min_length=1, max_length=48, pattern=r"\S")
    decision: Literal["pass", "return", "isolate"]
    reason: str = Field(min_length=1, max_length=256, pattern=r"\S")
    revision: int = Field(ge=0)
    start: int = 0
    end: int | None = None


@app.post(api + "/episodes/{key}/reviews")
def review(key: Key, body: Review):
    clip = Clip.model_validate(lookup(key))
    if (
        body.start < 0
        or body.start > (len(clip.frames) if body.end is None else body.end)
        or (body.end is not None and body.end > len(clip.frames))
    ):
        raise HTTPException(422, "区间错误")
    if body.end is not None and body.end == body.start and clip.frames:
        raise HTTPException(422, "请选择至少一个控制步")
    if body.decision == "pass" and (body.start != 0 or body.end not in (None, len(clip.frames))):
        raise HTTPException(422, "区间标注仅用于退回或隔离，通过需审核整条记录")
    if body.decision == "pass" and (clip.issues() or not media_ready(key)):
        raise HTTPException(409, "缺少已验证画面或原始记录异常")
    with db() as c:
        c.execute("BEGIN IMMEDIATE")
        rev = c.execute("SELECT count(*) FROM reviews WHERE id=?", (key,)).fetchone()[0]
        if body.revision != rev:
            raise HTTPException(409, "审核版本已变化")
        body.revision += 1
        c.execute("INSERT INTO reviews VALUES(?,?,?)", (key, body.revision, body.model_dump_json()))
    return body


@app.get(api + "/episodes/{key}/media/{camera}")
def media(key: Key, camera: Literal["overview", "wrist"]):
    if not media_ready(key):
        raise HTTPException(404)
    return FileResponse(ROOT / "media" / key / f"{camera}.mp4")


@app.middleware("http")
async def local_only(request: Request, call_next):
    host = request.url.hostname
    origin = request.headers.get("origin")
    if host not in {"localhost", "127.0.0.1", "testserver"} or (
        origin and urlsplit(origin).netloc != request.url.netloc
    ):
        return JSONResponse({"detail": "仅限本机同源请求"}, status_code=403)
    return await call_next(request)


class JobRequest(Model):
    action: Literal["render", "export", "fixtures"]
    category: Literal["accepted", "success", "corrected", "failed"] = "accepted"


job_lock = threading.Lock()


def process_job(folder, job):
    log = folder / "worker.log"
    try:
        env = os.environ.copy()
        env.update(HF_HUB_OFFLINE="1", HF_DATASETS_OFFLINE="1")
        if job.action == "render":
            cmd = [sys.executable, "-m", "app.media"]
        else:
            runtime = env.get("ZHIZAI_EXPORT_PYTHON")
            if not runtime and (BASE / "local-data/cpu/torch").is_dir():
                runtime = str(BASE / ".venv/Scripts/python.exe")
                env["PYTHONPATH"] = os.pathsep.join(
                    str(BASE / k)
                    for k in (
                        "local-data/cpu",
                        "local-data/data-libs",
                        ".studio-env/Lib/site-packages",
                    )
                )
                env["HF_HOME"] = str(BASE / "local-data/hf")
            if not runtime:
                raise RuntimeError("请先配置 ZHIZAI_EXPORT_PYTHON")
            cmd = [runtime, "-m", "app.export", str(folder / "delivery")]
            if job.action == "fixtures":
                cmd.append("--scripts")
            if job.category != "accepted":
                cmd.extend(["--category", job.category])
        with log.open("wb") as f:
            subprocess.run(cmd, env=env, cwd=BASE, stdout=f, stderr=subprocess.STDOUT, check=True)
        if job.action != "render":
            shutil.make_archive(str(folder / "delivery"), "zip", folder / "delivery")
        (folder / "done").write_text(job.action)
    except (OSError, RuntimeError, subprocess.SubprocessError) as exc:
        (folder / "failed").write_text(str(exc), encoding="utf8")
    finally:
        job_lock.release()


@app.post(api + "/jobs")
def create_job(job: JobRequest):
    if job.action == "export":
        with db() as c:
            rows = c.execute("""SELECT summary FROM clips c
                WHERE (SELECT json_extract(data,'$.decision') FROM reviews
                       WHERE id=c.id ORDER BY revision DESC LIMIT 1)='pass'""")
            if not any(exportable(json.loads(row[0]), job.category) for row in rows):
                raise HTTPException(409, "该类别没有可导出的 PICO 人工示教")
    if not job_lock.acquire(blocking=False):
        raise HTTPException(409, "已有作业运行中")
    key = uuid4().hex
    folder = ROOT / "jobs" / key
    try:
        folder.mkdir(parents=True)
        (folder / "request.json").write_text(job.model_dump_json())
        threading.Thread(target=process_job, args=(folder, job), daemon=True).start()
    except (OSError, RuntimeError):
        job_lock.release()
        raise
    return {"id": key}


@app.get(api + "/jobs/{key}")
def job_status(key: Key):
    folder = ROOT / "jobs" / key
    if not folder.is_dir():
        raise HTTPException(404)
    if (folder / "failed").exists():
        return {"status": "failed"}
    if (folder / "done").exists():
        return {"status": "done", "download": (folder / "delivery.zip").exists()}
    return {"status": "running"}


@app.get(api + "/jobs/{key}/download")
def download_job(key: Key):
    if not job_status(key).get("download"):
        raise HTTPException(404)
    return FileResponse(ROOT / "jobs" / key / "delivery.zip", filename=f"zhizai-{key[:8]}.zip")


app.mount("/", StaticFiles(directory=BASE / "web", html=True))
