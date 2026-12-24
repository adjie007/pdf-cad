"""Menggambar logo Pdf CAD dan turunannya (ikon, splash, gambar installer) ke folder assets."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parent.parent / "assets"
NAVY, WHITE, FOLD, GRAY, ORANGE = "#14324f", "#ffffff", "#b9c9d9", "#8aa0b6", "#ff8a1f"


def mark(size):
    """Lembar dokumen (PDF) dengan polyline dan titik grip (CAD)."""
    s = 1024
    im = Image.new("RGBA", (s, s))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((0, 0, s - 1, s - 1), radius=200, fill=NAVY)
    d.polygon([(232, 144), (640, 144), (800, 304), (800, 880), (232, 880)], fill=WHITE)
    d.polygon([(640, 144), (800, 304), (640, 304)], fill=FOLD)
    for y in (232, 312):
        d.line((304, y, 540, y), fill=GRAY, width=32)
    path = [(320, 760), (432, 512), (608, 640), (720, 420)]
    d.line(path, fill=ORANGE, width=52, joint="curve")
    for x, y in path:
        d.rectangle((x - 54, y - 54, x + 54, y + 54), fill=WHITE, outline=NAVY, width=28)
    return im.resize((size, size), Image.LANCZOS)


def font(size, bold=False):
    return ImageFont.truetype("C:/Windows/Fonts/" + ("segoeuib.ttf" if bold else "segoeui.ttf"), size)


def panel(width, height, logo, title, subtitle):
    """Latar biru tua dengan logo di tengah dan nama di bawahnya."""
    im = Image.new("RGB", (width, height), NAVY)
    d = ImageDraw.Draw(im)
    top = (height - logo - title - subtitle - 24) // 2
    tile = mark(logo)
    d.rounded_rectangle(((width - logo) // 2 - 3, top - 3, (width + logo) // 2 + 2, top + logo + 2),
                        radius=logo // 5 + 3, outline=FOLD, width=3)
    im.paste(tile, ((width - logo) // 2, top), tile)
    d.text((width // 2, top + logo + 16), "Pdf CAD", font=font(title, True), fill=WHITE, anchor="ma")
    if subtitle:
        d.text((width // 2, top + logo + title + 28), "PDF ke DWG dan DXF", font=font(subtitle), fill=FOLD, anchor="ma")
    return im


if __name__ == "__main__":
    OUT.mkdir(exist_ok=True)
    mark(512).save(OUT / "logo.png")
    mark(256).save(OUT / "logo.ico", sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 256)])
    panel(480, 300, 128, 40, 18).save(OUT / "splash.png")
    panel(328, 628, 180, 54, 0).save(OUT / "wizard.bmp")
    mark(110).convert("RGB").save(OUT / "wizard-small.bmp")
