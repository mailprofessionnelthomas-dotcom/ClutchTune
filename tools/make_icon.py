"""Génère src/TuneOptimization/Assets/tuneoptimization.ico (viseur rouge sur fond sombre), sans dépendance externe.

Usage : python tools/make_icon.py
"""
import math
import struct
import zlib
from pathlib import Path

BG = (17, 21, 28)
RED = (255, 59, 78)
OUT = Path(__file__).resolve().parent.parent / "src" / "TuneOptimization" / "Assets" / "tuneoptimization.ico"


def coverage(x: float, y: float, size: int) -> tuple[float, float]:
    """Retourne (alpha du fond, alpha du rouge) pour un point en coordonnées 0..size."""
    c = size / 2
    u, v = x - c, y - c
    # fond : carré arrondi
    half = size * 0.48
    rad = size * 0.22
    dx = max(abs(u) - (half - rad), 0)
    dy = max(abs(v) - (half - rad), 0)
    inside_bg = (dx * dx + dy * dy) <= rad * rad and abs(u) <= half and abs(v) <= half
    if not inside_bg:
        return 0.0, 0.0
    r = math.hypot(u, v)
    red = False
    # anneau
    if abs(r - size * 0.27) <= size * 0.045:
        red = True
    # traits du viseur (traversent l'anneau)
    t = size * 0.035
    if (abs(u) <= t and size * 0.14 <= abs(v) <= size * 0.40) or (abs(v) <= t and size * 0.14 <= abs(u) <= size * 0.40):
        red = True
    # point central
    if r <= size * 0.05:
        red = True
    return 1.0, (1.0 if red else 0.0)


def render(size: int) -> bytes:
    ss = 4
    rows = []
    for y in range(size):
        row = bytearray()
        for x in range(size):
            a_bg = a_red = 0.0
            for sy in range(ss):
                for sx in range(ss):
                    b, rr = coverage(x + (sx + 0.5) / ss, y + (sy + 0.5) / ss, size)
                    a_bg += b
                    a_red += rr
            n = ss * ss
            a_bg /= n
            a_red /= n
            if a_bg == 0:
                row += bytes((0, 0, 0, 0))
                continue
            mix = a_red / a_bg if a_bg else 0
            col = tuple(round(BG[i] * (1 - mix) + RED[i] * mix) for i in range(3))
            row += bytes((*col, round(255 * a_bg)))
        rows.append(bytes(row))
    return b"".join(rows)


def png(size: int, rgba: bytes) -> bytes:
    raw = b"".join(b"\x00" + rgba[y * size * 4:(y + 1) * size * 4] for y in range(size))

    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")


def dib(size: int, rgba: bytes) -> bytes:
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = bytearray()
    for y in range(size - 1, -1, -1):
        for x in range(size):
            r, g, b, a = rgba[(y * size + x) * 4:(y * size + x) * 4 + 4]
            pixels += bytes((b, g, r, a))
    mask_row = ((size + 31) // 32) * 4
    mask = bytes(mask_row * size)
    return header + bytes(pixels) + mask


def main() -> None:
    sizes = [256, 64, 48, 32, 16]
    images = []
    for s in sizes:
        data = render(s)
        images.append((s, png(s, data) if s >= 256 else dib(s, data)))
    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = b""
    blobs = b""
    for s, blob in images:
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
        blobs += blob
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_bytes(header + entries + blobs)
    print(f"Icône écrite : {OUT} ({OUT.stat().st_size} octets)")


if __name__ == "__main__":
    main()
