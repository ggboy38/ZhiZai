"""Build the redistributable Chinese UI subset from an installed OFL Noto Sans SC."""

import sys
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

base = Path(__file__).resolve().parents[1] / "unity/Assets"
source = TTFont(sys.argv[1])
if "Open Font License" not in source["name"].getDebugName(13):
    raise ValueError("Expected the OFL build of Noto Sans SC")
copyright_line = source["name"].getDebugName(0)
texts = [p.read_text(encoding="utf8") for p in (base / "Scripts").rglob("*.cs")]
chars = set(range(32, 127)) | {ord(c) for c in "".join(texts) if ord(c) > 127}
font = instantiateVariableFont(source, {"wght": 550})
sub = subset.Subsetter()
sub.populate(unicodes=chars)
sub.subset(font)
missing = chars - set(font.getBestCmap())
if missing:
    raise ValueError("Missing glyphs " + "".join(map(chr, missing)))
for rec in font["name"].names:
    if rec.nameID in (1, 4, 6, 16):
        rec.string = "DepotCN".encode(rec.getEncoding())
font.save(base / "Resources/DepotCN.ttf")
(base / "Resources/DepotCN-OFL.txt").write_text(
    copyright_line + "\n\n" + Path(sys.argv[2]).read_text(encoding="utf8"), encoding="utf8"
)
print("DEPOT_FONT", len(chars))
