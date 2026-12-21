"""PICO 真机验收记录的格式校验。

真机验收记录由测试者在设备上填写后保存为 JSON，本脚本只做结构与取值检查，
不接触设备，也不代替人工录屏。用于 #2 与 #6 的证据归档。
"""

import hashlib
import json
import re
import sys
from datetime import date
from pathlib import Path

DEVICE = re.compile(r"PICO Neo3(?: [^\r\n]+)?")
VERSION = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+")
SHA256 = re.compile(r"^[0-9a-f]{64}$")

CHECKS = {
    "binocular_display": "双眼画面",
    "head_tracking": "头部跟踪",
    "ray_hit": "右手射线与按钮命中",
    "trigger": "扳机执行",
    "next": "Next 逐箱",
    "next_stop": "Next Stop 跳站",
    "reset": "Reset",
    "reload": "Reload",
    "offline_recovery": "断网恢复",
    "tracking_loss_pause": "丢失跟踪暂停",
    "re_enable": "恢复后重新使能",
    "trigger_exclusive": "扳机互斥",
    "two_parcel_place": "两箱放置",
}

REQUIRED_TOP = (
    "device_model",
    "system_version",
    "apk_sha256",
    "tester",
    "date",
    "minutes",
    "checks",
    "notes",
)


def nonempty(value):
    return isinstance(value, str) and bool(value.strip())


def validate(record):
    """仅判断记录格式。带证据的失败也是有效记录。"""
    if not isinstance(record, dict):
        return ["记录顶层需为对象"]
    errors = []
    for key in REQUIRED_TOP:
        if key not in record:
            errors.append(f"缺少字段 {key}")
    if errors:
        return errors

    if not isinstance(record["device_model"], str) or not DEVICE.fullmatch(record["device_model"]):
        errors.append("device_model 需以 PICO Neo3 开头")
    if not isinstance(record["system_version"], str) or not VERSION.fullmatch(
        record["system_version"]
    ):
        errors.append("system_version 需为 x.y.z 形式")
    if not isinstance(record["apk_sha256"], str) or not SHA256.fullmatch(record["apk_sha256"]):
        errors.append("apk_sha256 需为 64 位小写十六进制")
    if not nonempty(record["tester"]):
        errors.append("tester 不能为空")
    if not isinstance(record["notes"], str):
        errors.append("notes 需为文本")
    try:
        if date.fromisoformat(record["date"]).isoformat() != record["date"]:
            raise ValueError
    except (TypeError, ValueError):
        errors.append("date 需为真实日期 YYYY-MM-DD")
    if type(record["minutes"]) is not int or record["minutes"] < 5:
        errors.append("minutes 需为不小于 5 的整数（连续体感时长）")

    checks = record["checks"]
    if not isinstance(checks, dict):
        return errors + ["checks 需为对象"]

    for key, label in CHECKS.items():
        if key not in checks:
            errors.append(f"缺少检查项 {key}（{label}）")
            continue
        item = checks[key]
        if not isinstance(item, dict) or "pass" not in item:
            errors.append(f"检查项 {key} 需包含 pass 字段")
            continue
        if not isinstance(item["pass"], bool):
            errors.append(f"检查项 {key} 的 pass 需为布尔值")
        if item["pass"] is False and not nonempty(item.get("evidence")):
            errors.append(f"检查项 {key} 未通过时必须填写 evidence")
        elif "evidence" in item and not isinstance(item["evidence"], str):
            errors.append(f"检查项 {key} 的 evidence 需为文本")

    unknown = set(checks) - set(CHECKS)
    if unknown:
        errors.append("未知检查项 " + "、".join(sorted(map(str, unknown))))
    return errors


def unique_fields(pairs):
    row = {}
    for key, value in pairs:
        if key in row:
            raise ValueError(f"重复字段 {key}")
        row[key] = value
    return row


def main(argv):
    usage = "用法: python -m checks.pico_record <记录.json 或 --template> [--apk <安装包.apk>]"
    if argv[1:] in (["-h"], ["--help"]):
        print(usage)
        print("--template 生成空白 JSON。--apk 计算或核对本地安装包摘要。")
        return 0
    if len(argv) != 2 and not (len(argv) == 4 and argv[2] == "--apk"):
        print(usage)
        return 2
    try:
        digest = ""
        if len(argv) == 4:
            with Path(argv[3]).open("rb") as apk:
                digest = hashlib.file_digest(apk, "sha256").hexdigest()
        if argv[1] == "--template":
            template = dict.fromkeys(REQUIRED_TOP, "")
            template.update(
                device_model="PICO Neo3",
                apk_sha256=digest,
                minutes=None,
                checks={key: {"pass": None} for key in CHECKS},
            )
            print(json.dumps(template, indent=2))
            return 0
        record = json.loads(
            Path(argv[1]).read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields
        )
        errors = validate(record)
        if not errors and digest and digest != record["apk_sha256"]:
            errors.append("apk_sha256 与指定安装包不一致")
    except (OSError, ValueError) as exc:
        print("无法读取记录或安装包", exc, file=sys.stderr)
        return 2
    if errors:
        for error in errors:
            print("错误", error, file=sys.stderr)
        return 1
    failed = [key for key in CHECKS if not record["checks"][key]["pass"]]
    print("记录格式有效。", "安装包摘要一致。" if len(argv) == 4 else "未比对安装包。")
    if failed:
        print("记录中未通过的检查项", "、".join(failed))
        return 3
    print(f"记录中 {len(CHECKS)} 项均标记通过。录屏和真机结果仍需人工核实。")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
