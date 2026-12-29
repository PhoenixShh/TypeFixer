#!/usr/bin/env python3
"""Generate assets/TypeFixer.ico and preview PNGs for the TypeFixer 1.9.3 mark.

Requires Pillow (python -I packaging/make-icon.py). The checked-in assets/TypeFixer.ico
is the deliverable; this script only needs to be run again if the mark changes.
Mark: mockup 09 "Text Cursor" — three text lines with an accent typing cursor — drawn as
cream bars and an amber cursor on a dark rounded tile. Frames 16, 24, 32 use the simplified
small-size cut (thicker bars, larger cursor); 48, 64, 128, 256 use the full mark.
"""
import pathlib
import sys

from PIL import Image, ImageDraw

ROOT = pathlib.Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"
PREVIEW = ROOT / "work" / "logo"

TILE = (24, 25, 31, 255)       # #18191F
AMBER = (232, 178, 92, 255)    # #E8B25C
CREAM = (245, 241, 232, 255)   # #F5F1E8


def render(layout, master=1024):
    """Draw the mark at master resolution (supersampled) and return an RGBA image.

    layout: (bars, cursor, [bar radius, cursor radius]) in the 256 viewBox; each bar is
    (x0, y0, x1, y1) and the cursor is (x0, y0, x1, y1).
    """
    bars, cursor, (bar_radius, cursor_radius) = layout
    scale = master / 256.0
    img = Image.new("RGBA", (master, master), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    def rounded(box, r, fill):
        x0, y0, x1, y1 = (round(v * scale) for v in box)
        draw.rounded_rectangle((x0, y0, x1, y1), radius=round(r * scale), fill=fill)

    rounded((0, 0, 256, 256), 56, TILE)
    for bar in bars:
        rounded(bar, bar_radius, CREAM)
    rounded(cursor, cursor_radius, AMBER)
    return img


# 256-unit viewBox geometry (tile 0..256, content centred with ~32px margins).
# Full mark: the mockup 09 symbol scaled by 1.09.
FULL = (
    [(32, 43, 224, 67), (32, 98, 176, 122), (32, 152, 132, 176)],
    (196, 137, 224, 213),
    (12, 11),
)
# Small cut: thicker bars and a wider cursor so the mark stays legible at 16-32px.
SMALL = (
    [(30, 52, 226, 88), (30, 110, 186, 146), (30, 168, 128, 204)],
    (188, 140, 230, 222),
    (16, 15),
)


def main():
    PREVIEW.mkdir(parents=True, exist_ok=True)
    full = render(FULL)
    small = render(SMALL)

    frames = {}
    for size in (16, 24, 32):
        frames[size] = small.resize((size, size), Image.LANCZOS)
    for size in (48, 64, 128, 256):
        frames[size] = full.resize((size, size), Image.LANCZOS)

    ico_path = ASSETS / "TypeFixer.ico"
    # Pillow writes every provided frame as a PNG-compressed entry; Windows Vista+ supports
    # PNG frames at all sizes and the .NET/WPF icon decoder reads them correctly.
    frames[256].save(ico_path, format="ICO",
                     sizes=[(s, s) for s in sorted(frames)],
                     append_images=[frames[s] for s in sorted(frames) if s != 256])
    for size, frame in frames.items():
        frame.save(PREVIEW / f"typefixer-{size}.png")
    full.resize((384, 384), Image.LANCZOS).save(PREVIEW / "typefixer-preview.png")
    print(f"Wrote {ico_path} ({ico_path.stat().st_size} bytes) with frames {sorted(frames)}")


if __name__ == "__main__":
    sys.exit(main())
