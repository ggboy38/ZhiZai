"""PICO 真机验收记录的格式校验。

真机验收记录由测试者在设备上填写后保存为 JSON，本脚本只做结构与取值检查，
不接触设备，也不代替人工录屏。用于 #2 与 #6 的证据归档。
"""

import json
import re
import sys
from pathlib import Path

DEVICE = re.compile(r"^PICO Neo3\b")
VERSION = re.compile(r"^\d+\.\d+\.\d+")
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

REQUIRED_TOP = ("device_model", "system_version", "apk_sha256", "tester", "date", "minutes", "checks", "notes")


def validate(record):
    """返回错误列表，空列表表示通过。"""
    errors = []
    for key in REQUIRED_TOP:
        if key not in record:
            errors.append(f"缺少字段 {key}")
    if errors:
        return errors

    if not DEVICE.match(str(record["device_model"])):
        errors.append("device_model 需以 PICO Neo3 开头")
    if not VERSION.match(str(record["system_version"])):
        errors.append("system_version 需为 x.y.z 形式")
    if not SHA256.match(str(record["apk_sha256"])):
        errors.append("apk_sha256 需为 64 位小写十六进制")
    if not str(record["tester"]).strip():
        errors.append("tester 不能为空")
    if not re.match(r"^\d{4}-\d{2}-\d{2}$", str(record["date"])):
        errors.append("date 需为 YYYY-MM-DD")
    if not isinstance(record["minutes"], int) or record["minutes"] < 5:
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
        if item["pass"] not in (True, False):
            errors.append(f"检查项 {key} 的 pass 需为布尔值")
        if item["pass"] is False and not str(item.get("evidence", "")).strip():
            errors.append(f"检查项 {key} 未通过时必须填写 evidence")

    unknown = set(checks) - set(CHECKS)
    if unknown:
        errors.append("未知检查项 " + "、".join(sorted(unknown)))
    return errors


def main(argv):
    if len(argv) != 2:
        print("用法: python -m checks.pico_record <记录.json>")
        return 2
    record = json.loads(Path(argv[1]).read_text(encoding="utf-8"))
    errors = validate(record)
    for e in errors:
        print("错误:", e)
    print("通过" if not errors else f"共 {len(errors)} 处问题")
    return 0 if not errors else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
