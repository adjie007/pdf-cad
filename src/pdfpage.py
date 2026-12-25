"""Render halaman PDF untuk pratinjau dan deteksi bingkai."""
import re
import threading
from dataclasses import dataclass

import pypdfium2
from PIL import Image

from converter import Area, ConvertError

RENDER_WIDTH = 1600
# Deret piksel gelap, dengan toleransi celah 3 piksel.
DARK_RUN = re.compile(rb"\x01(?:\x00{0,3}\x01)*")
# PDFium tidak aman dipakai dari beberapa thread sekaligus.
_lock = threading.Lock()


@dataclass
class Rendered:
    image: Image.Image
    width_mm: float
    height_mm: float
    page_count: int

    @property
    def ink(self):
        """Kotak terkecil yang memuat semua isi halaman."""
        box = self.image.convert("L").point(lambda v: 255 if v < 240 else 0).getbbox()
        if not box:
            raise ConvertError("Halaman ini kosong.")
        left, top, right, bottom = box
        width, height = self.image.size
        return Area(left * self.width_mm / width, (height - bottom) * self.height_mm / height,
                    right * self.width_mm / width, (height - top) * self.height_mm / height)


def render(path, number):
    with _lock:
        document = pypdfium2.PdfDocument(str(path))
        try:
            count = len(document)
            if not 1 <= number <= count:
                raise ConvertError(f"PDF ini hanya punya {count} halaman.")
            page = document[number - 1]
            width, height = page.get_size()  # poin, rotasi sudah diterapkan
            image = page.render(scale=RENDER_WIDTH / width).to_pil().convert("RGB")
            page.close()
        finally:
            document.close()
    return Rendered(image, width * 25.4 / 72, height * 25.4 / 72, count)


def parse_pages(text, count):
    """"1,3,5-8" menjadi [1, 3, 5, 6, 7, 8]."""
    numbers = set()
    for part in filter(None, (p.strip() for p in text.split(","))):
        match = re.fullmatch(r"(\d+)(?:\s*-\s*(\d+))?", part)
        first, last = (int(match[1]), int(match[2] or match[1])) if match else (0, 0)
        if not 1 <= first <= last <= count:
            raise ConvertError(f"Pilihan halaman \"{part}\" tidak valid. Contoh: 1,3,5-8 (1 sampai {count}).")
        numbers.update(range(first, last + 1))
    if not numbers:
        raise ConvertError("Belum ada halaman yang dipilih.")
    return sorted(numbers)


def format_pages(numbers):
    """Kebalikan parse_pages: halaman berurutan diringkas menjadi rentang."""
    runs = []
    for number in sorted(numbers):
        if runs and number == runs[-1][1] + 1:
            runs[-1][1] = number
        else:
            runs.append([number, number])
    return ",".join(str(a) if a == b else f"{a}-{b}" for a, b in runs)


def detect_area(page):
    """Area gambar = bingkai terdalam.

    Hanya garis vertikal yang hampir setinggi halaman dihitung, agar garis tabel dan
    isi foto tidak ikut. Ujung garis itu menentukan batas atas dan bawah.
    """
    width, height = page.image.size
    mask = page.image.convert("L").point(lambda v: 1 if v < 210 else 0)
    columns = mask.transpose(Image.Transpose.TRANSPOSE).tobytes()

    def border(x):
        runs = DARK_RUN.finditer(columns[x * height:(x + 1) * height])
        longest = max(runs, key=lambda m: m.end() - m.start(), default=None)
        if longest and longest.end() - longest.start() > height * 0.9:
            return longest.start(), longest.end() - 1
        return None

    left, right, top, bottom = 0, width, 0, height
    for x in range(width // 2, -1, -1):
        span = border(x)
        if span:
            left, (top, bottom) = x, span
            break
    for x in range(width // 2, width):
        span = border(x)
        if span:
            right = x
            if left == 0:
                top, bottom = span
            break
    return Area(left * page.width_mm / width, (height - bottom) * page.height_mm / height,
                right * page.width_mm / width, (height - top) * page.height_mm / height)
