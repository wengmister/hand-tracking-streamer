"""Run against the working SDK. CSV checks also work with the published v1 SDK."""

import struct
import sys
from pathlib import Path
from importlib.util import find_spec

from hand_tracking_sdk import parse_line

root = Path(sys.argv[1])
for locale in ("en-US", "de-DE", "fr-FR", "ar-EG"):
    folder = root / locale
    wrist, joints = map(parse_line, (folder / "hand.csv").read_text().splitlines())
    assert wrist.data.x == -0.1804 and wrist.data.qy == -0.2
    assert joints.data.points[-1] == (20, -20, 5)
    for file, kind, flags, size in (
        ("left", 1, 15, 280), ("right", 2, 7, 280), ("head", 3, 1, 28),
        ("lost", 1, 0, 0), ("body", 4, 9, 220),
    ):
        name = file + ".bin"
        raw = (folder / name).read_bytes()
        assert raw == (root / "en-US" / name).read_bytes()
        assert struct.unpack_from("<4sBBHIIQ", raw) == (
            b"HTSB", 2, kind, flags, size, 11 if file == "lost" else 10, 0x0102030405060708
        )
        assert len(raw) == 24 + size
        if file in ("left", "right", "head"):
            assert round(struct.unpack_from("<f", raw, 24)[0], 4) == wrist.data.x
        if file in ("left", "right"):
            assert struct.unpack_from("<3f", raw, 292) == joints.data.points[-1]
        if file == "body":
            assert struct.unpack_from("<I", raw, 24)[0] == 32
            assert struct.unpack_from("<3f", raw, 88) == (5, -5, 1.25)
        if find_spec("hand_tracking_sdk.binary"):
            from hand_tracking_sdk.binary import decode_binary
            parts = decode_binary(raw)
            if file == "body":
                assert parts[0].points[5] == (5, -5, 1.25) and parts[0].points[4] is None
            elif file == "lost":
                assert parts[0].tracked is False
            elif file in ("left", "right"):
                assert parts[0].debug.high_confidence == (file == "left")
                assert parts[1].data.points == joints.data.points
    print(locale, "passed")
if not find_spec("hand_tracking_sdk.binary"):
    print("::warning::Legacy SDK checked CSV only. Set HTS_SDK_REF to a v2-capable SDK ref.")
