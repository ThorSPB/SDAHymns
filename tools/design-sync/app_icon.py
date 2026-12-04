#!/usr/bin/env python3
"""
The app icon from the design repo's brand SVGs: src/SDAHymns.Desktop/Assets/app.ico (16-256 px) and
app-256.png. The small sizes (16-40) come from brand/app-icon-small.svg, the rest from brand/app-icon.svg
(the design draws a simpler mark for small sizes). Never edit the .ico by hand: change the SVGs (D9).

  python3 tools/design-sync/app_icon.py [DESIGN_DIR]

Needs cairosvg and Pillow (a venv: python3 -m venv v && v/bin/pip install cairosvg pillow).
"""
import io
import pathlib
import sys

import cairosvg
from PIL import Image

REPO = pathlib.Path(__file__).resolve().parents[2]
DESIGN = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else pathlib.Path.home() / "projects/sdahymns-penpot")
ASSETS = REPO / "src/SDAHymns.Desktop/Assets"
SMALL = [16, 20, 24, 32, 40]
LARGE = [48, 64, 96, 128, 256]


def render(svg: pathlib.Path, size: int) -> Image.Image:
    png = cairosvg.svg2png(url=str(svg), output_width=size, output_height=size)
    return Image.open(io.BytesIO(png)).convert("RGBA")


def main() -> None:
    master = DESIGN / "brand/app-icon.svg"
    small = DESIGN / "brand/app-icon-small.svg"
    if not small.exists():
        small = master
    images = [render(small, s) for s in SMALL] + [render(master, s) for s in LARGE]
    ASSETS.mkdir(parents=True, exist_ok=True)
    biggest = images[-1]
    # Pillow writes each size it is given from the images passed in append_images (exact pixels, no
    # rescaling of one master), as PNG-compressed entries.
    biggest.save(ASSETS / "app.ico", format="ICO", sizes=[(i.width, i.height) for i in images], append_images=images[:-1])
    biggest.save(ASSETS / "app-256.png")
    print(f"app.ico: {', '.join(str(i.width) for i in images)} px -> {ASSETS / 'app.ico'}")


if __name__ == "__main__":
    main()
