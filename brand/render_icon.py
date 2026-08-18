"""Render the TicPic pulse icon as PNG + multi-size ICO."""

from __future__ import annotations

import io
import struct
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

BG = (10, 10, 10, 255)          # #0A0A0A
ACCENT = (255, 111, 61, 255)    # #FF6F3D
REC = (255, 111, 61, 255)       # #FF6F3D

ROOT = Path(__file__).resolve().parent
APP_ASSETS = ROOT.parent / "Ticpic.App" / "Assets"


def render(size: int, squircle: bool) -> Image.Image:
    scale = 2 if size >= 512 else 4
    W = size * scale
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    plate_r = W * (0.225 if squircle else 0.0)
    if squircle:
        draw.rounded_rectangle((0, 0, W - 1, W - 1), radius=plate_r, fill=BG)
    else:
        draw.rectangle((0, 0, W - 1, W - 1), fill=BG)

    show_glow = size >= 48
    show_rings = size >= 32
    two_rings = size >= 48

    pad = W * (0.175 if size >= 32 else 0.15)
    stroke = W * (0.078 if size >= 32 else 0.11)
    frame = (pad, pad, W - pad - 1, W - pad - 1)
    frame_r = W * 0.145
    cx = cy = W / 2

    if show_glow:
        glow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        gd = ImageDraw.Draw(glow)
        gr = W * 0.30
        gd.ellipse((cx - gr, cy - gr, cx + gr, cy + gr), fill=(255, 111, 61, 56))
        rec_g = W * 0.16
        gd.ellipse((cx - rec_g, cy - rec_g, cx + rec_g, cy + rec_g), fill=(255, 111, 61, 48))
        glow = glow.filter(ImageFilter.GaussianBlur(radius=min(48, max(2, W * 0.06))))
        img = Image.alpha_composite(img, glow)
        draw = ImageDraw.Draw(img)

    draw.rounded_rectangle(frame, radius=frame_r, outline=ACCENT, width=max(1, round(stroke)))

    rec_r = W * (0.092 if size >= 32 else 0.145)
    ring1 = W * 0.152
    ring2 = W * 0.212
    ring_w = max(scale, round(W * 0.015))

    if show_rings:
        rings = [ring1] + ([ring2] if two_rings else [])
        for rr in rings:
            draw.ellipse((cx - rr, cy - rr, cx + rr, cy + rr), outline=REC, width=ring_w)

    draw.ellipse((cx - rec_r, cy - rec_r, cx + rec_r, cy + rec_r), fill=REC)

    return img.resize((size, size), Image.Resampling.LANCZOS)


def _bmp_icon_payload(im: Image.Image) -> bytes:
    im = im.convert("RGBA")
    w, h = im.size
    flipped = im.transpose(Image.FLIP_TOP_BOTTOM)
    bgra = bytearray()
    for r, g, b, a in flipped.getdata():
        bgra += bytes((b, g, r, a))
    mask_stride = ((w + 31) // 32) * 4
    and_mask = bytes(mask_stride * h)
    header = struct.pack(
        "<IIIHHIIIIII",
        40,
        w,
        h * 2,
        1,
        32,
        0,
        len(bgra),
        0, 0, 0, 0,
    )
    return header + bytes(bgra) + and_mask


def save_ico(path: Path, images: dict[int, Image.Image]) -> None:
    sizes = sorted(images)
    payloads = []
    for size in sizes:
        img = images[size]
        if size >= 256:
            buf = io.BytesIO()
            img.save(buf, format="PNG")
            payloads.append(buf.getvalue())
        else:
            payloads.append(_bmp_icon_payload(img))

    count = len(sizes)
    offset = 6 + 16 * count
    header = struct.pack("<HHH", 0, 1, count)
    entries = b""
    for size, data in zip(sizes, payloads):
        w = 0 if size >= 256 else size
        h = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    path.write_bytes(header + entries + b"".join(payloads))


def main() -> None:
    APP_ASSETS.mkdir(parents=True, exist_ok=True)

    preview = render(1024, squircle=True)
    preview.save(ROOT / "ticpic.png")
    preview.save(ROOT / "4-pulse-final.png")

    ico_sizes = (16, 20, 24, 32, 40, 48, 64, 128, 256)
    images = {s: render(s, squircle=False) for s in ico_sizes}
    save_ico(APP_ASSETS / "app.ico", images)
    save_ico(ROOT / "ticpic.ico", images)

    for s in (16, 32, 256):
        images[s].save(ROOT / f"preview-{s}.png")

    print(f"wrote {APP_ASSETS / 'app.ico'}")
    print(f"wrote {ROOT / 'ticpic.png'}")


if __name__ == "__main__":
    main()
