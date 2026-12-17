"""Build the application icon and the embedded scrcpy archive.

Requires Pillow. The source scrcpy folder must be extracted from the official
release archive downloaded by tools/fetch-backend.ps1.
"""

from __future__ import annotations

import hashlib
import zipfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "CrispMirror" / "Assets"
SCRCPY_DIR = ROOT / "_download" / "scrcpy" / "scrcpy-win64-v5.1"
SCRCPY_ZIP = ROOT / "_download" / "scrcpy-win64-v5.1.zip"
EMBED_ZIP = ASSETS / "scrcpy-win64-v5.1.zip"


def vertical_gradient(size: int, top: tuple[int, int, int], bottom: tuple[int, int, int]) -> Image.Image:
    image = Image.new("RGB", (1, size))
    for y in range(size):
        t = y / max(1, size - 1)
        image.putpixel((0, y), tuple(round(top[i] + (bottom[i] - top[i]) * t) for i in range(3)))
    return image.resize((size, size), Image.Resampling.BICUBIC)


def build_icon() -> Image.Image:
    scale = 3
    size = 512 * scale

    # Soft cyan-to-blue tile with generous rounding; it stays legible down to 16 px.
    tile = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    gradient = vertical_gradient(size, (20, 115, 255), (5, 191, 222)).convert("RGBA")
    corner_mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(corner_mask).rounded_rectangle(
        (int(16 * scale), int(16 * scale), int(496 * scale), int(496 * scale)),
        radius=int(128 * scale),
        fill=255,
    )
    tile.paste(gradient, (0, 0), corner_mask)

    # Broad top-left highlight gives the tile depth without adding visual noise.
    glow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    glow_draw = ImageDraw.Draw(glow)
    glow_draw.ellipse((-20 * scale, -115 * scale, 385 * scale, 290 * scale), fill=(255, 255, 255, 54))
    glow = glow.filter(ImageFilter.GaussianBlur(44 * scale))
    tile.alpha_composite(Image.composite(glow, Image.new("RGBA", (size, size), (0, 0, 0, 0)), corner_mask))

    draw = ImageDraw.Draw(tile)
    s = scale

    # Phone body: a crisp white outline with a screen and a play glyph.
    phone_box = (166 * s, 92 * s, 358 * s, 420 * s)
    draw.rounded_rectangle(phone_box, radius=46 * s, outline=(255, 255, 255, 255), width=24 * s)
    screen_box = (204 * s, 138 * s, 320 * s, 356 * s)
    draw.rounded_rectangle(screen_box, radius=22 * s, fill=(255, 255, 255, 245))
    play = [(241 * s, 197 * s), (241 * s, 304 * s), (307 * s, 250 * s)]
    draw.polygon(play, fill=(15, 129, 245, 255))
    # Small speaker pill and home indicator.
    draw.rounded_rectangle((231 * s, 115 * s, 293 * s, 124 * s), radius=5 * s, fill=(255, 255, 255, 230))
    draw.rounded_rectangle((241 * s, 380 * s, 283 * s, 390 * s), radius=5 * s, fill=(255, 255, 255, 235))

    # Cast arcs in the upper-right communicate "mirroring" without clutter at 16 px.
    arc_layer = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    arc_draw = ImageDraw.Draw(arc_layer)
    center_x, center_y = 382 * s, 152 * s
    for radius, width in ((32, 18), (62, 18), (92, 18)):
        box = (
            center_x - radius * s,
            center_y - radius * s,
            center_x + radius * s,
            center_y + radius * s,
        )
        arc_draw.arc(box, 272, 358, fill=(255, 255, 255, 242), width=width * s)
    arc_draw.ellipse(
        (center_x - 12 * s, center_y - 12 * s, center_x + 12 * s, center_y + 12 * s),
        fill=(255, 255, 255, 255),
    )
    tile.alpha_composite(arc_layer)

    return tile.resize((512, 512), Image.Resampling.LANCZOS)


def save_icon(icon: Image.Image) -> None:
    ASSETS.mkdir(parents=True, exist_ok=True)
    icon.save(ASSETS / "logo.png", optimize=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    icon.save(ASSETS / "app.ico", format="ICO", sizes=[(s, s) for s in sizes])


def build_embedded_archive() -> None:
    if not SCRCPY_DIR.is_dir():
        raise SystemExit(f"Missing extracted scrcpy folder: {SCRCPY_DIR}")
    required = [
        "adb.exe",
        "AdbWinApi.dll",
        "AdbWinUsbApi.dll",
        "avcodec-63.dll",
        "avformat-63.dll",
        "avutil-61.dll",
        "libusb-1.0.dll",
        "LICENSE.txt",
        "scrcpy-server",
        "scrcpy.exe",
        "SDL3.dll",
        "swresample-7.dll",
    ]
    skipped = {"open_a_terminal_here.bat", "scrcpy-noconsole.vbs", "disconnected.png"}
    EMBED_ZIP.parent.mkdir(parents=True, exist_ok=True)
    if SCRCPY_ZIP.is_file():
        release_sha256 = hashlib.sha256(SCRCPY_ZIP.read_bytes()).hexdigest()
    else:
        release_sha256 = "unavailable"
    with zipfile.ZipFile(EMBED_ZIP, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for relative in required:
            source = SCRCPY_DIR / relative
            if not source.is_file():
                raise SystemExit(f"Missing scrcpy runtime file: {source}")
            archive.write(source, arcname=relative)
        for extra in sorted(SCRCPY_DIR.iterdir()):
            if extra.is_file() and not extra.name.startswith(".") and extra.name not in required and extra.name not in skipped:
                archive.write(extra, arcname=extra.name)
        archive.writestr(
            "BACKEND_INFO.txt",
            "scrcpy 5.1 official Windows x64 release\n"
            "Source: https://github.com/Genymobile/scrcpy/releases/tag/v5.1\n"
            f"Release archive SHA-256: {release_sha256}\n"
            "License: Apache-2.0 (see LICENSE.txt)\n",
        )
    print(f"Embedded archive: {EMBED_ZIP} ({EMBED_ZIP.stat().st_size:,} bytes)")
    if SCRCPY_ZIP.exists():
        actual = zipfile.ZipFile(SCRCPY_ZIP).namelist()
        print(f"Official archive entries: {len(actual)}")


def main() -> None:
    icon = build_icon()
    save_icon(icon)
    print(f"Wrote {ASSETS / 'logo.png'} and {ASSETS / 'app.ico'}")
    build_embedded_archive()


if __name__ == "__main__":
    main()
