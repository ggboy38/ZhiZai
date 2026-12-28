import json
from pathlib import Path
from unittest.mock import patch

import pytest

from bulk_start import pico_link


@pytest.mark.parametrize("other", [False, True])
def test_pico_usb_link_ownership(other):
    commands = []
    content = ""

    def adb(args, **kwargs):
        nonlocal content
        commands.append(args)
        if args[1] == "devices":
            return "unit1 device product:A7H10 model:Pico_Neo_3 device:PICOA7H10"
        assert args[1:3] == ["-s", "unit1"]
        if args[3:6] == ["shell", "pm", "path"]:
            return "package:test"
        if args[3] == "push":
            content = Path(args[4]).read_text(encoding="utf8")
        elif args[3:5] == ["shell", "rm"]:
            content = ""
        elif args[3] == "shell":
            return content
        return ""

    with patch("bulk_start.subprocess.check_output", side_effect=adb):
        with pico_link("http://127.0.0.1:8765", "f" * 64):
            assert json.loads(content) == {
                "mode": "dock",
                "url": "http://127.0.0.1:8765",
                "id": "f" * 64,
                "managedBy": "ZhiZai-USB",
            }
            if other:
                content = '{"mode":"dock","id":"manual"}'
        assert any(c[3:] == ["reverse", "--remove", "tcp:8765"] for c in commands)
        if other:
            assert json.loads(content)["id"] == "manual"
            with (
                pytest.raises(RuntimeError, match="手动连接文件"),
                pico_link("http://127.0.0.1:8765", "a" * 64),
            ):
                pytest.fail("must not replace a manual link")
        else:
            assert content == ""
