#!/usr/bin/env python3
"""Builds packaging/vmail.icns from the PNG icons (no macOS tools needed).

ICNS = "icns" + total length, then entries of (OSType, length, PNG data).
Usage: python3 packaging/tools/make-icns.py
"""
import pathlib
import struct

root = pathlib.Path(__file__).resolve().parent.parent
# OSType -> source PNG (pixel size). ic11-ic14 are the @2x Retina variants.
entries = [
    ("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256), ("ic09", 512),
    ("ic11", 32), ("ic12", 64), ("ic13", 256), ("ic14", 512),
]
chunks = b""
for ostype, size in entries:
    data = (root / f"vmail-{size}.png").read_bytes()
    chunks += ostype.encode("ascii") + struct.pack(">I", len(data) + 8) + data
(root / "vmail.icns").write_bytes(b"icns" + struct.pack(">I", len(chunks) + 8) + chunks)
print("vmail.icns scritto")
