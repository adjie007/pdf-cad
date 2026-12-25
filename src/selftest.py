"""Uji asap exe hasil build: perender PDF, jendela, dan koneksi pembaruan. Tidak butuh AutoCAD."""
import tempfile
import traceback
import urllib.error
from pathlib import Path

import pypdfium2

import pdfpage
import updater
from ui import App


def run(report):
    """Kembalikan 0 bila semua berjalan; hasilnya ditulis ke file report karena exe tidak punya konsol."""
    try:
        with tempfile.TemporaryDirectory() as work:
            sample = Path(work, "uji.pdf")
            document = pypdfium2.PdfDocument.new()
            document.new_page(842, 595).close()
            document.save(str(sample))
            document.close()

            pdfpage.detect_area(pdfpage.render(sample, 1))

            errors = []
            app = App(str(sample))
            app.report_callback_exception = lambda *info: errors.append("".join(traceback.format_exception(*info)))
            app.after(5000, app._quit)
            app.mainloop()
            if errors or app.page is None:
                raise RuntimeError("Jendela gagal memuat PDF: " + " ".join(errors))

        # Jawaban HTTP apa pun (termasuk batas permintaan) berarti HTTPS di dalam exe berfungsi.
        try:
            updater.check()
        except urllib.error.HTTPError:
            pass
    except Exception:
        Path(report).write_text(traceback.format_exc(), encoding="utf-8")
        return 1
    Path(report).write_text("ok\n", encoding="utf-8")
    return 0
