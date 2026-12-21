"""PICO 真机验收记录校验的回归。"""

import hashlib
import json
from pathlib import Path

import pytest

from checks.pico_record import CHECKS, main, validate


def record(**overrides):
    base = {
        "device_model": "PICO Neo3",
        "system_version": "5.4.0",
        "apk_sha256": "0" * 64,
        "tester": "synthetic-fixture",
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


@pytest.mark.parametrize(
    "field,value",
    [
        ("date", "2026-02-29"),
        ("date", "20261221"),
        ("date", None),
        ("tester", None),
        ("tester", 42),
        ("notes", False),
        ("minutes", True),
        ("system_version", "5.4.0junk"),
        ("apk_sha256", int("1" * 64)),
        ("apk_sha256", "a" * 64 + "\n"),
    ],
)
def test_bad_values(field, value):
    assert validate(record(**{field: value}))


@pytest.mark.parametrize(
    "item",
    [
        {"pass": 0},
        {"pass": 1},
        {"pass": None},
        {"pass": False, "evidence": None},
        {"pass": False, "evidence": []},
    ],
)
def test_check_types(item):
    data = record()
    data["checks"]["ray_hit"] = item
    assert validate(data)


def test_cli_result_and_apk(tmp_path, capsys):
    path = tmp_path / "record.json"
    apk = tmp_path / "example.apk"
    apk.write_bytes(b"fixture")
    data = record(apk_sha256=hashlib.sha256(apk.read_bytes()).hexdigest())
    path.write_text(json.dumps(data), encoding="utf-8-sig")
    command = ["pico_record", str(path), "--apk", str(apk)]
    assert main(command) == 0
    data["checks"]["ray_hit"] = {"pass": False, "evidence": "射线偏移，见片段 2"}
    path.write_text(json.dumps(data), encoding="utf-8")
    assert main(command) == 3
    assert "ray_hit" in capsys.readouterr().out
    apk.write_bytes(b"different")
    assert main(command) == 1
    assert "不一致" in capsys.readouterr().err


def test_cli_invalid_input(tmp_path):
    path = tmp_path / "record.json"
    command = ["pico_record", str(path)]
    assert main(command) == 2
    for raw in ("{", '{"pass":false,"pass":true}'):
        path.write_text(raw, encoding="utf-8")
        assert main(command) == 2
    for raw in ("null", "[]", "false"):
        path.write_text(raw, encoding="utf-8")
        assert main(command) == 1


def test_blank_template_cannot_certify_any_checks(capsys):
    doc = Path(__file__).resolve().parents[1] / "docs/pico-真机验收记录.md"
    template = json.loads(doc.read_text(encoding="utf-8").split("```json")[1].split("```")[0])
    assert template["checks"] == {key: {"pass": None} for key in CHECKS}
    assert validate(template)
    assert main(["pico_record", "--template"]) == 0
    assert json.loads(capsys.readouterr().out) == template


def test_help_and_prefilled_digest(tmp_path, capsys):
    assert main(["pico_record", "--help"]) == 0
    assert "--template" in capsys.readouterr().out
    apk = tmp_path / "app.apk"
    apk.write_bytes(b"fixture")
    assert main(["pico_record", "--template", "--apk", str(apk)]) == 0
    draft = json.loads(capsys.readouterr().out)
    assert draft["apk_sha256"] == hashlib.sha256(apk.read_bytes()).hexdigest()
    assert all(check["pass"] is None for check in draft["checks"].values())
