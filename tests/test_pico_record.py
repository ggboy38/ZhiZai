"""PICO 真机验收记录校验的回归。"""

from checks.pico_record import CHECKS, validate


def record(**overrides):
    base = {
        "device_model": "PICO Neo3",
        "system_version": "5.4.0",
        "apk_sha256": "0" * 64,
        "tester": "qrc06",
        "date": "2026-12-21",
        "minutes": 5,
        "checks": {k: {"pass": True} for k in CHECKS},
        "notes": "",
    }
    base.update(overrides)
    return base


def test_complete_record_passes():
    assert validate(record()) == []


def test_missing_field():
    data = record()
    del data["tester"]
    assert validate(data) == ["缺少字段 tester"]


def test_device_and_version_format():
    assert "device_model 需以 PICO Neo3 开头" in validate(record(device_model="Quest 3"))
    assert "system_version 需为 x.y.z 形式" in validate(record(system_version="5.4"))


def test_apk_digest_format():
    assert "apk_sha256 需为 64 位小写十六进制" in validate(record(apk_sha256="abc"))


def test_minutes_minimum():
    assert "minutes 需为不小于 5 的整数（连续体感时长）" in validate(record(minutes=2))


def test_failed_check_requires_evidence():
    checks = {k: {"pass": True} for k in CHECKS}
    checks["ray_hit"] = {"pass": False}
    errors = validate(record(checks=checks))
    assert "检查项 ray_hit 未通过时必须填写 evidence" in errors
    checks["ray_hit"] = {"pass": False, "evidence": "右手射线偏移约 2 cm，录屏见附件"}
    assert validate(record(checks=checks)) == []


def test_missing_and_unknown_checks():
    checks = {k: {"pass": True} for k in CHECKS if k != "trigger"}
    checks["extra"] = {"pass": True}
    errors = validate(record(checks=checks))
    assert "缺少检查项 trigger（扳机执行）" in errors
    assert "未知检查项 extra" in errors
