"""#3 清单交接与订单导入边界的回归。

核对导出清单的表头、字段含义和与快照的一致性，以及导入错误定位是否指向具体字段。
"""

import csv
import io

import pytest
from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)

HEADER = [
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


@pytest.fixture
def order():
    return {
        "length": 300,
        "width": 160,
        "height": 80,
        "capacity": 600,
        "lanes": 2,
        "boxes": [
            {"code": "A", "stop": 1, "kg": 30, "length": 50, "width": 40, "height": 40, "lane": 1},
            {"code": "B", "stop": 2, "kg": 20, "length": 60, "width": 40, "height": 40, "lane": 1},
            {"code": "C", "stop": 1, "kg": 25, "length": 40, "width": 40, "height": 40, "lane": 2},
        ],
    }


@pytest.fixture
def db(monkeypatch, tmp_path):
    monkeypatch.setenv("ZHIZAI_DB", str(tmp_path / "manifest.sqlite"))


@pytest.fixture
def plan_id(db, order):
    return client.post("/api/plans", json={"order": order, "choice": 0}).json()["id"]


def manifest_rows(plan_id):
    body = client.get(f"/api/plans/{plan_id}/manifest.csv").content
    assert body.startswith(b"\xef\xbb\xbf")  # UTF-8 BOM，Excel 直接打开不乱码
    return list(csv.reader(io.StringIO(body.decode("utf-8-sig"))))


def test_manifest_header_and_row_count(plan_id, order):
    table = manifest_rows(plan_id)
    assert table[0] == HEADER
    assert len(table) == len(order["boxes"]) + 1


def test_manifest_matches_saved_snapshot(plan_id):
    snapshot = client.get(f"/api/plans/{plan_id}").json()
    table = manifest_rows(plan_id)
    assert all(row[0] == plan_id for row in table[1:])
    assert [int(row[1]) for row in table[1:]] == list(range(1, len(table)))
    for row, box in zip(table[1:], snapshot["plan"]["boxes"], strict=True):
        assert row[2] == str(box["lane"])
        assert row[3] == box["code"]
        assert row[4] == str(box["stop"])
        assert row[5] == str(box["kg"])
        assert row[6] == str(box["x"])
        assert row[7] == str(box["length"])
        assert row[8] == str(box["width"])
        assert row[9] == str(box["height"])


def test_manifest_distance_is_front_wall_offset(plan_id):
    table = manifest_rows(plan_id)
    lane1 = [int(row[6]) for row in table[1:] if row[2] == "1"]
    assert lane1 == [0, 50]  # 首箱贴前壁，第二箱距前壁为第一箱长度
    lane2 = [int(row[6]) for row in table[1:] if row[2] == "2"]
    assert lane2 == [0]


def test_manifest_filename_and_content_type(plan_id):
    response = client.get(f"/api/plans/{plan_id}/manifest.csv")
    assert response.headers["content-type"].startswith("text/csv")
    assert f"load-{plan_id[:10]}.csv" in response.headers["content-disposition"]


def test_selected_manifest_changes_order_and_preserves_original(plan_id, order):
    before = manifest_rows(plan_id)
    recommended = client.post("/api/plans", json={"order": order, "choice": 1}).json()["id"]
    assert recommended != plan_id
    rows = manifest_rows(recommended)[1:]
    assert [(row[3], row[6]) for row in rows] == [("B", "0"), ("A", "60"), ("C", "0")]
    assert manifest_rows(plan_id) == before


@pytest.mark.parametrize(
    "field,value,expected",
    [
        ("length", 0, "length"),
        ("lanes", 4, "lanes"),
        ("capacity", 0, "capacity"),
    ],
)
def test_import_error_points_at_field(db, order, field, value, expected):
    order[field] = value
    response = client.post("/api/analyze", json=order)
    assert response.status_code == 422
    assert expected in response.json()["detail"]


def test_duplicate_and_overweight_messages(db, order):
    duplicated = {**order, "boxes": [order["boxes"][0], order["boxes"][0]]}
    assert "重复" in client.post("/api/analyze", json=duplicated).json()["detail"]
    heavy = {**order, "capacity": 70}
    assert "超出额定载重 5 kg" in client.post("/api/analyze", json=heavy).json()["detail"]
