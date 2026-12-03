# Gera os recursos de marca a partir das artes aprovadas (os originais não são alterados).
# Uso (na raiz do repositório): python -I tools/New-BrandAssets.py "<pasta com LOGO.png, banner.png, limpeza-light.png>"
import pathlib
import sys

from PIL import Image, ImageChops, ImageDraw

ASSETS = pathlib.Path(__file__).resolve().parent.parent / "src" / "WinCoreManager" / "Assets"
SOURCE = pathlib.Path(sys.argv[1])


def clean_logo():
    logo = Image.open(SOURCE / "LOGO.png").convert("RGBA")
    # Resíduos da remoção do fundo: mantém só a placa conectada ao centro.
    solid = logo.getchannel("A").point(lambda a: 255 if a > 40 else 0)
    ImageDraw.floodfill(solid, (logo.width // 2, logo.height // 2), 128)
    plate = solid.point(lambda v: 255 if v == 128 else 0)
    logo.putalpha(ImageChops.multiply(logo.getchannel("A"), plate))
    left, top, right, bottom = plate.getbbox()
    side = int(max(right - left, bottom - top) * 1.02)
    cx, cy = (left + right) // 2, (top + bottom) // 2
    return logo.crop((cx - side // 2, cy - side // 2, cx + side // 2, cy + side // 2))


def small_frame(size):
    """Derivação para 16/20 px: placa, escudo e W do mesmo desenho, sem a engrenagem (ilegível)."""
    s = 1024
    plate = Image.new("RGBA", (s, s))
    top, bottom = (21, 170, 255), (0, 62, 190)
    for y in range(s):
        t = y / s
        ImageDraw.Draw(plate).line([(0, y), (s, y)], fill=tuple(int(a + (b - a) * t) for a, b in zip(top, bottom)) + (255,))
    mask = Image.new("L", (s, s))
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=230, fill=255)
    plate.putalpha(mask)
    draw = ImageDraw.Draw(plate)
    shield = [(512, 50), (950, 190), (900, 660), (512, 985), (124, 660), (74, 190)]
    draw.polygon(shield, fill=(0, 70, 185, 255), outline=(110, 222, 255, 255), width=64)
    w = [(232, 445), (410, 440), (480, 620), (575, 462), (675, 462), (770, 620), (840, 440), (1018, 440),
         (865, 808), (752, 808), (622, 600), (498, 808), (385, 808)]
    # coordenadas traçadas no LOGO original (1254 px); o W ocupa 90% da largura do quadro pequeno
    scale = 0.9 * s / (1018 - 232)
    draw.polygon([((x - 625) * scale + s / 2, (y - 624) * scale + s / 2) for x, y in w], fill=(240, 251, 255, 255))
    return plate.resize((size, size), Image.LANCZOS)


def ramp(size, start, end, horizontal):
    """Alfa que sobe nos primeiros `start` e desce nos últimos `end` do eixo, para a faixa não parecer colada."""
    length = size[0] if horizontal else size[1]
    values = []
    for i in range(length):
        t = i / (length - 1)
        v = min(1.0, t / start, (1 - t) / end)
        values.append(round(255 * v * v * (3 - 2 * v)))
    line = Image.new("L", (length, 1) if horizontal else (1, length))
    line.putdata(values)
    return line.resize(size)


def main():
    logo = clean_logo()
    logo.resize((512, 512), Image.LANCZOS).save(ASSETS / "logo.png", optimize=True)

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [small_frame(n) if n <= 20 else logo.resize((n, n), Image.LANCZOS) for n in sizes]
    frames[-1].save(ASSETS / "app.ico", format="ICO", sizes=[(n, n) for n in sizes], append_images=frames[:-1])

    # Faixa do cabeçalho: recorte vertical com o emblema inteiro; 240 px cobre 104 px a 200% de DPI.
    banner = Image.open(SOURCE / "banner.png").convert("RGB").crop((0, 80, 2172, 540))
    banner = banner.resize((round(240 * banner.width / banner.height), 240), Image.LANCZOS)
    banner.putalpha(ImageChops.multiply(ramp(banner.size, 0.55, 0.07, True), ramp(banner.size, 0.26, 0.28, False)))
    banner.save(ASSETS / "Nebula" / "banner.png", optimize=True)

    cleanup = Image.open(SOURCE / "limpeza-light.png").convert("RGB")
    cleanup.resize((660, round(660 * cleanup.height / cleanup.width)), Image.LANCZOS).save(
        ASSETS / "Nebula" / "limpeza-light.png", optimize=True)


main()
