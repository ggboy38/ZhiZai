import json
from zipfile import ZipFile

import pytest

from checks.pico_apk import DATA, LIB, verify


def package(path, editor, player, inputs=True):
    with ZipFile(path, "w") as apk:
        apk.writestr(DATA + "globalgamemanagers", bytes(48) + editor + b"\0")
        apk.writestr(LIB + "libunity.so", b"\0" + player + b" (build)")
        for name in ("libil2cpp.so", "libpxr_api.so", "libPxrPlatform.so"):
            apk.writestr(LIB + name, b"fixture")
        manifest = {
            "displays": [{"id": "PICO Display"}],
            "inputs": [{"id": "PICO Input"}] if inputs else [],
        }
        apk.writestr(
            DATA + "UnitySubsystems/PxrPlatform/UnitySubsystemsManifest.json", json.dumps(manifest)
        )


def test_reject_mixed_editor_android_versions(tmp_path):
    apk = tmp_path / "fixture.apk"
    package(apk, b"2022.3.62f1", b"2022.3.62f1c1")
    with pytest.raises(ValueError, match="PICO_RUNTIME_MISMATCH"):
        verify(apk)
    package(apk, b"2022.3.62f1c1", b"2022.3.62f1c1")
    assert verify(apk) == "2022.3.62f1c1"


def test_missing_pico_input(tmp_path):
    apk = tmp_path / "fixture.apk"
    package(apk, b"2022.3.62f1", b"2022.3.62f1", inputs=False)
    with pytest.raises(ValueError, match="PICO Input"):
        verify(apk)
