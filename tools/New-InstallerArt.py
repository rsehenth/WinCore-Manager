"""Compose the installer wizard images from the official logo. Run after the logo changes."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
LOGO = Image.open(ROOT / "src/WinCoreManager/Assets/logo.png").convert("RGBA")
OUT = ROOT / "installer/assets"
BACKGROUND, TEXT, MUTED = "#070F1E", "#F1F6FF", "#5CC4FF"  # Themes/Tokens.Dark.xaml


def font(name, size):
    return ImageFont.truetype(name, size)


def wizard(scale):
    w, h = round(164 * scale), round(314 * scale)
    image = Image.new("RGB", (w, h), BACKGROUND)
    mark = LOGO.resize((round(124 * scale),) * 2, Image.LANCZOS)
    image.paste(mark, ((w - mark.width) // 2, round(54 * scale)), mark)
    draw = ImageDraw.Draw(image)
    draw.text((w / 2, 204 * scale), "WinCore", font=font("segoeuib.ttf", round(24 * scale)), fill=TEXT, anchor="mm")
    draw.text((w / 2, 230 * scale), "Manager", font=font("segoeui.ttf", round(18 * scale)), fill=MUTED, anchor="mm")
    return image


OUT.mkdir(parents=True, exist_ok=True)
for percent in (100, 150, 200):
    wizard(percent / 100).save(OUT / f"wizard-{percent}.png", optimize=True)
    LOGO.resize((round(58 * percent / 100),) * 2, Image.LANCZOS).save(OUT / f"wizard-small-{percent}.png", optimize=True)
