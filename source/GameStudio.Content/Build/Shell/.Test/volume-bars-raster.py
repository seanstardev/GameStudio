"""Check painted bar/gap widths in volume-bars-browser.mjs screenshots, without packages."""
from pathlib import Path
import struct
import zlib


def middle_row(file):
    data = file.read_bytes()
    assert data[:8] == b"\x89PNG\r\n\x1a\n"
    position, compressed = 8, bytearray()
    while position < len(data):
        length = struct.unpack(">I", data[position:position + 4])[0]
        kind = data[position + 4:position + 8]
        chunk = data[position + 8:position + 8 + length]
        position += length + 12
        if kind == b"IHDR":
            width, height, depth, color, _, _, interlace = struct.unpack(">IIBBBBB", chunk)
        elif kind == b"IDAT":
            compressed.extend(chunk)
    assert depth == 8 and color in (2, 6) and interlace == 0
    pixel_bytes = 3 if color == 2 else 4
    raw, stride = zlib.decompress(compressed), width * pixel_bytes
    previous, offset = bytearray(stride), 0
    for y in range(height):
        filter_kind = raw[offset]
        offset += 1
        row = bytearray(raw[offset:offset + stride])
        offset += stride
        for x in range(stride):
            left = row[x - pixel_bytes] if x >= pixel_bytes else 0
            above = previous[x]
            corner = previous[x - pixel_bytes] if x >= pixel_bytes else 0
            if filter_kind == 1:
                prediction = left
            elif filter_kind == 2:
                prediction = above
            elif filter_kind == 3:
                prediction = (left + above) // 2
            elif filter_kind == 4:
                estimate = left + above - corner
                a, b, c = abs(estimate - left), abs(estimate - above), abs(estimate - corner)
                prediction = left if a <= b and a <= c else above if b <= c else corner
            else:
                assert filter_kind == 0
                prediction = 0
            row[x] = (row[x] + prediction) & 255
        if y == height // 2:
            return [tuple(row[x:x + 3]) for x in range(0, stride, pixel_bytes)]
        previous = row


folder = Path(__file__).resolve().parents[5] / "artifacts/check/volume-bars"
files = sorted(folder.glob("bars-*.png"))
assert len(files) >= 14, "Run volume-bars-browser.mjs first"
for file in files:
    runs = []
    for x, pixel in enumerate(middle_row(file)):
        if pixel not in [(107, 211, 227), (52, 79, 104)]:
            continue
        if not runs or x > runs[-1][-1] + 1:
            runs.append([x])
        else:
            runs[-1].append(x)
    widths = {len(run) for run in runs}
    gaps = {runs[index][0] - runs[index - 1][-1] - 1 for index in range(1, len(runs))}
    assert len(runs) == 24 and len(widths) == 1 and len(gaps) == 1, file.name
    print(f"PASS {file.name}: 24 bars, width {widths}, gap {gaps}")
