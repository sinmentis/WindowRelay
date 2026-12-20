"""Renders the WixUI artwork from the app icon and the social preview.

Run from the repository root after changing the brand art: python Installer/Assets/make-art.py
Writes Installer/Assets/dialog.bmp (493x312, Welcome/Finish pages) and banner.bmp (493x58, other pages).
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[2]
ASSETS = Path(__file__).resolve().parent
FONTS = Path("C:/Windows/Fonts")

NAVY = (10, 18, 38)
WHITE = (255, 255, 255)
CYAN = (90, 200, 250)
MUTED = (165, 182, 205)


def icon(size):
    ico = Image.open(ROOT / "src/WindowRelay/new-flat-icon.ico")
    ico.size = max(ico.info["sizes"])
    return ico.convert("RGBA").resize((size, size), Image.LANCZOS)


def scene(width, height, box=(960, 95, 1135, 410)):
    """Crops the TV picture of the social preview to cover width x height, darkened for legibility."""
    preview = Image.open(ROOT / "Docs/images/social-preview.png").convert("RGB")
    crop = preview.crop(box)
    scale = max(width / crop.width, height / crop.height)
    crop = crop.resize((round(crop.width * scale), round(crop.height * scale)), Image.LANCZOS)
    left = (crop.width - width) // 2
    crop = crop.crop((left, 0, left + width, height))
    shade = Image.new("RGB", (width, height), NAVY)
    darkened = Image.blend(crop, shade, 0.35)
    # Fade to solid navy towards the bottom, where the captions sit.
    fade = Image.linear_gradient("L").resize((width, height)).point(lambda v: max(0, v * 2 - 200))
    darkened.paste(shade, (0, 0), fade)
    return darkened


def wordmark(draw, x, y, size):
    font = ImageFont.truetype(str(FONTS / "seguisb.ttf"), size)
    draw.text((x, y), "Window", font=font, fill=WHITE)
    draw.text((x + draw.textlength("Window", font=font), y), "Relay", font=font, fill=CYAN)


def dialog():
    width, height, panel = 493, 312, 172
    image = Image.new("RGB", (width, height), WHITE)
    side = scene(panel, height)
    glow = Image.new("RGBA", (panel, height), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((-40, 10, panel + 40, 170), fill=(60, 150, 255, 70))
    glow = glow.filter(ImageFilter.GaussianBlur(30))
    side.paste(glow, (0, 0), glow)
    logo = icon(76)
    side.paste(logo, ((panel - logo.width) // 2, 44), logo)
    draw = ImageDraw.Draw(side)
    font = ImageFont.truetype(str(FONTS / "seguisb.ttf"), 22)
    wordmark(draw, (panel - draw.textlength("WindowRelay", font=font)) / 2, 130, 22)
    small = ImageFont.truetype(str(FONTS / "segoeui.ttf"), 12)
    for i, line in enumerate(("Windows 10 / 11", "Free & open source")):
        draw.text((panel / 2, 262 + i * 18), line, font=small, fill=MUTED, anchor="mm")
    image.paste(side, (0, 0))
    return image


def banner():
    width, height, area = 493, 58, 96
    image = Image.new("RGB", (width, height), WHITE)
    strip = scene(area, height, box=(720, 100, 1225, 400))
    fade = Image.linear_gradient("L").rotate(90).resize((area, height))
    image.paste(strip, (width - area, 0), fade)
    logo = icon(42)
    image.paste(logo, (width - logo.width - 12, (height - logo.height) // 2), logo)
    return image


dialog().save(ASSETS / "dialog.bmp")
banner().save(ASSETS / "banner.bmp")
