"""Check the final Unity 2022.3 ARM64 APK, including externally built Gradle exports."""

import argparse
import hashlib
import json
import re
from pathlib import Path
from zipfile import BadZipFile, ZipFile

ENGINE = re.compile(rb"(?<![0-9])2022\.3\.\d+f\d+(?:c\d+)?(?![0-9a-zA-Z])")
DATA = "assets/bin/Data/"
LIB = "lib/arm64-v8a/"


def verify(path: Path) -> str:
    with ZipFile(path) as apk:
        native = ENGINE.search(apk.read(LIB + "libunity.so"))
        with apk.open(DATA + "globalgamemanagers") as stream:
            editor = ENGINE.search(stream.read(128))
        if not native or not editor:
            raise ValueError("Unity 2022.3 version not found")
        if native[0] != editor[0]:
            raise ValueError(
                f"PICO_RUNTIME_MISMATCH editor={editor[0].decode()} Android={native[0].decode()}"
            )
        xr = json.loads(apk.read(DATA + "UnitySubsystems/PxrPlatform/UnitySubsystemsManifest.json"))
        for name in ("libil2cpp.so", "libpxr_api.so", "libPxrPlatform.so"):
            if not apk.getinfo(LIB + name).file_size:
                raise ValueError("Empty ARM64 module " + name)
        for group, expected in (("displays", "PICO Display"), ("inputs", "PICO Input")):
            if not any(s["id"] == expected for s in xr[group]):
                raise ValueError("Missing XR subsystem " + expected)
        broken = apk.testzip()
        if broken:
            raise ValueError("Invalid archive entry " + broken)
    return editor[0].decode()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    file = parser.parse_args().apk
    try:
        version = verify(file)
    except (OSError, ValueError, KeyError, BadZipFile) as exc:
        parser.exit(1, f"APK check failed: {exc}\n")
    print(f"PICO_APK_OK Unity={version} sha256={hashlib.sha256(file.read_bytes()).hexdigest()}")
