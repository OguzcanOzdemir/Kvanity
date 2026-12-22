"""Draws the Kvanity logo: a K built from QR modules. Writes assets/*.svg, *.png and *.ico.

The same geometry is drawn at run time by src/Shared/Ui/Logo.cs - keep the two in step.
Sender (blue): the spare module leaves the K at the top right. Receiver (green): it arrives at the bottom right.
"""
import io
import os
import struct
from PIL import Image, ImageDraw

OUT = os.path.join(os.path.dirname(__file__), "..", "assets")
U = 16.0  # tile is 16 x 16 units
CELL = 2.0
X0, Y0 = 3.0, 3.0
STEM = (X0, Y0, CELL, CELL * 5)
ARMS = [(3, 0), (2, 1), (1, 2), (2, 3), (3, 4)]
LOGOS = {
    "sender":   dict(tile="#2457E6", mark="#FFFFFF", spare="#FFC53D", at=(4, 0)),
    "receiver": dict(tile="#0B7D56", mark="#FFFFFF", spare="#FFC53D", at=(4, 4)),
}

def shapes(l):
    yield (0, 0, U, U, 3.6, l["tile"])
    yield (*STEM, 0.45, l["mark"])
    for c, r in ARMS:
        yield (X0 + c * CELL, Y0 + r * CELL, CELL, CELL, 0.45, l["mark"])
    c, r = l["at"]
    yield (X0 + c * CELL, Y0 + r * CELL, CELL, CELL, 0.45, l["spare"])

def raster(l, size):
    k = 8
    im = Image.new("RGBA", (size * k, size * k), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    s = size * k / U
    for x, y, w, h, r, col in shapes(l):
        d.rounded_rectangle([x * s, y * s, (x + w) * s - 1, (y + h) * s - 1], r * s, fill=col)
    return im.resize((size, size), Image.LANCZOS)

def ico(images):
    """Classic 32-bit bitmaps up to 128 px and PNG for 256 px: the mix every Windows component can read."""
    blobs = []
    for im in images:
        n = im.width
        if n >= 256:
            b = io.BytesIO()
            im.save(b, "PNG")
            blobs.append(b.getvalue())
            continue
        px = im.transpose(Image.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
        mask = bytes(((n + 31) // 32) * 4 * n)
        blobs.append(struct.pack("<IiiHHIIiiII", 40, n, n * 2, 1, 32, 0, len(px) + len(mask), 0, 0, 0, 0) + px + mask)
    out, off = struct.pack("<HHH", 0, 1, len(images)), 6 + 16 * len(images)
    for im, b in zip(images, blobs):
        out += struct.pack("<BBBBHHII", im.width % 256, im.width % 256, 0, 0, 1, 32, len(b), off)
        off += len(b)
    return out + b"".join(blobs)

os.makedirs(OUT, exist_ok=True)
for name, l in LOGOS.items():
    body = "".join(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{c}"/>' for x, y, w, h, r, c in shapes(l))
    open(f"{OUT}/{name}.svg", "w").write(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16">{body}</svg>\n')
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    ims = [raster(l, s) for s in sizes]
    ims[-1].save(f"{OUT}/{name}.png")
    open(f"{OUT}/{name}.ico", "wb").write(ico(ims))
