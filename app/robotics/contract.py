import json
from math import dist
from pathlib import Path
from typing import Annotated, Literal

from pydantic import Field, model_validator

from app.planning import StrictModel
from app.robotics.audit import HOME, forward, matches, relative
from app.robotics.stack import VERSION, audit_load, describe_stack

RESOURCES = Path(__file__).resolve().parents[2] / "unity/Assets/Resources"
CELL = json.loads((RESOURCES / "Cell.json").read_text(encoding="utf-8"))
Key = Annotated[str, Field(pattern=r"^[a-f0-9]{64}$")]
Layout = Literal["plain", "guard", "east", "west", "stack"]
Number = Annotated[float, Field(allow_inf_nan=False, ge=-4, le=4)]
Pose = Annotated[list[Number], Field(min_length=7, max_length=7)]
MAX_TICKS = 5400


class Task(StrictModel):
    plan_id: Key
    layout: Layout = "plain"

    @property
    def key(self):
        version = VERSION if self.layout == "stack" else CELL["version"]
        return f"{self.plan_id}-{self.layout}-{version}"


def describe(request, snapshot):
    if request.layout == "stack":
        return describe_stack(request, snapshot)
    order = snapshot["order"]
    boxes = sorted(snapshot["plan"]["boxes"], key=lambda b: (b["lane"], b["x"]))
    lane = order["width"] / order["lanes"]
    targets = []
    valid = len(boxes) <= 2 and len({b["lane"] for b in boxes}) == len(boxes)
    ox, _, oz = CELL["origin"]
    fx, _, fz = CELL["feed"]
    dz = {"east": 0.035, "west": -0.035}.get(request.layout, 0)
    for i, b in enumerate(boxes):
        x = round(ox + ((b["lane"] - 0.5) * lane - order["width"] / 2) / 100, 6)
        z = round(oz + (b["x"] + b["length"] / 2) / 100, 6)
        h = b["height"] / 200
        valid = valid and (
            b["kg"] <= CELL["maxKg"]
            and 10 <= b["width"] <= 18
            and 10 <= b["length"] <= 20
            and 8 <= b["height"] <= 14
            and 0.18 <= x <= 0.50
            and 0.34 <= z <= 0.41
            and (i == 0 or x - targets[0]["goal"][0] >= 0.209999)
        )
        targets.append(
            {
                "code": b["code"],
                "kg": b["kg"],
                "size": [b["width"] / 100, 2 * h, b["length"] / 100],
                "goal": [x, h, z],
                "feed": [fx + i * CELL["pitch"], h, fz + dz] if i < 2 else None,
            }
        )
    return dict(
        **request.model_dump(),
        task_id=request.key,
        version=CELL["version"],
        status="READY" if valid else "UNREACHABLE_TARGET",
        targets=targets,
        barrier={"center": CELL["barrier"], "size": CELL["barrierSize"]}
        if request.layout == "guard"
        else None,
    )


class Result(Task):
    id: str = Field(pattern=r"^[a-f0-9]{32}$")
    version: str = Field(max_length=32)
    mode: Literal["desktop", "vr", "auto", "replay", "test", "policy"]
    success: bool
    ticks: int = Field(ge=0, le=MAX_TICKS)
    blocks: int = Field(ge=0, le=MAX_TICKS)
    takeovers: int = Field(ge=0, le=MAX_TICKS)
    path_m: float = Field(allow_inf_nan=False, ge=0, le=2000)
    placed: int = Field(ge=0, le=6)
    reason: str = Field(max_length=128)

    def check(self, task):
        count = len(task["targets"])
        if (
            self.key != task["task_id"]
            or self.version != task["version"]
            or self.blocks > self.ticks
            or self.placed > count
            or self.success == bool(self.reason)
            or self.success
            and (self.placed != count or self.ticks < count * 10 or self.path_m <= 0)
        ):
            raise ValueError("结果与工位、箱数或状态不一致")


def pose(p):
    if abs(sum(x * x for x in p[3:]) - 1) > 0.001:
        raise ValueError("四元数未归一化")


class Frame(StrictModel):
    owner: Literal["auto", "vr", "desktop", "test", "policy", "replay"]
    tick: int = Field(ge=0, lt=MAX_TICKS)
    q: list[Number] = Field(min_length=6, max_length=6)
    tcp: Pose
    command: Pose
    op: Literal["move", "close", "open", "hold"]
    fault: str = Field(max_length=96)
    held: str = Field(max_length=20)
    cargo: list[Number] = Field(min_length=7, max_length=42)

    @model_validator(mode="after")
    def check_pose(self):
        pose(self.tcp)
        pose(self.command)
        if len(self.cargo) % 7:
            raise ValueError("货物位姿不完整")
        for j in range(0, len(self.cargo), 7):
            pose(self.cargo[j : j + 7])
        return self


class Clip(StrictModel):
    result: Result
    frames: list[Frame] = Field(min_length=1, max_length=MAX_TICKS)

    def check(self, task):
        r = self.result
        r.check(task)
        items = task["targets"]
        if len(self.frames) != r.ticks or sum(bool(f.fault) for f in self.frames) != r.blocks:
            raise ValueError("帧计数不一致")
        held = ""
        last = None
        next_box = 0
        release = -10
        positions = [b["feed"] + [0, 0, 0, 1] for b in items]
        path = 0.0
        grasp = None
        takeovers = 0
        for i, f in enumerate(self.frames):
            if i != f.tick or len(f.cargo) != 7 * len(items):
                raise ValueError("时间或货物数量错误")
            if last and last.owner == "auto" and f.owner != last.owner:
                takeovers += 1
            previous = last.q if last else HOME
            if max(abs(a - b) for a, b in zip(f.q, previous)) > 2.5 / 30 + 0.0001:
                raise ValueError("关节超速")
            if not matches(forward(f.q), f.tcp) or (
                (f.op != "move" or f.fault) and dist(f.q, previous) > 0.0001
            ):
                raise ValueError("关节与吸盘位姿不一致")
            path += dist(f.tcp[:3], last.tcp[:3] if last else forward(HOME)[:3])
            if any(
                not lo <= q <= hi
                for q, lo, hi in zip(
                    f.q,
                    (-1.52, -0.5, -2.72, -2.9, -1.48, -3.05),
                    (1.52, 2.1, -0.15, 2.9, 1.48, 3.05),
                )
            ):
                raise ValueError("关节越界")
            for j, item in enumerate(items):
                p = f.cargo[j * 7 : j * 7 + 7]
                if held == item["code"]:
                    if not matches(relative(f.tcp, p), grasp):
                        raise ValueError("货物脱离吸盘")
                    if r.layout == "stack":
                        audit_load(items, positions, j, p, release=False)
                    positions[j] = p
                elif not matches(p, positions[j]):
                    raise ValueError("货物无约束移动")
            if not f.fault and f.op in ("open", "close"):
                if next_box >= len(items) or bool(held) != (f.op == "open") or i - release < 9:
                    raise ValueError("抓放顺序不合法")
                item = items[next_box]
                if f.op == "close":
                    x, y, z = item["feed"]
                    if (
                        dist(f.tcp[:3], [x, y * 2, z]) > 0.0091
                        or abs(f.tcp[1] - y * 2) > 0.00151
                        or abs(f.tcp[6]) < 0.99984
                    ):
                        raise ValueError("吸盘未对齐")
                    grasp = relative(f.tcp, positions[next_box])
                    held = item["code"]
                else:
                    if (
                        dist(positions[next_box][:3], item["goal"]) > 0.0121
                        or abs(positions[next_box][6]) < 0.99984
                    ):
                        raise ValueError("未到达目标")
                    if r.layout == "stack":
                        audit_load(items, positions, next_box, positions[next_box], release=True)
                    next_box += 1
                    release = i
                    held = ""
            if f.held != held:
                raise ValueError("货箱标识错误")
            if r.layout == "stack" and next_box == len(items) and i > release:
                target = items[-1]["goal"]
                if (
                    abs(f.tcp[0] - target[0]) > 0.0041
                    or abs(f.tcp[2] - target[2]) > 0.0041
                    or f.tcp[1] < last.tcp[1] - 0.00011
                ):
                    raise ValueError("末箱释放后须垂直退让")
            last = f
        if r.success and (held or next_box != len(items) or r.ticks - release < 9):
            raise ValueError("缺少释放或稳定期")
        if r.layout == "stack" and r.placed != next_box - int(r.ticks - release < 9):
            raise ValueError("堆叠计数与稳定期不一致")
        if (
            r.layout == "stack"
            and r.success
            and last.tcp[1] < items[-1]["travel_mm"] / 1000 - 0.00011
        ):
            raise ValueError("末箱退让高度不足")
        if abs(path - r.path_m) > 0.002 or (r.success and takeovers != r.takeovers):
            raise ValueError("轨迹与统计不一致")
