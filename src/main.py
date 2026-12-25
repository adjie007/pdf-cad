"""Titik masuk Pdf CAD.

Tanpa argumen membuka jendela. Mode baris perintah:
    PdfCAD.exe --convert input.pdf halaman keluaran.dwg [--keep]
"""
import ctypes
import os
import sys


def command_line(args):
    import converter
    import pdfpage

    try:
        pdf, number, target = args[0], int(args[1]), args[2]
        rendered = pdfpage.render(pdf, number)
        area = None if "--keep" in args else pdfpage.detect_area(rendered)
        converter.convert(pdf, converter.Page(number, rendered.ink, area), target)
    except Exception as error:
        print(f"gagal: {error}")
        return 1
    print(f"ok {target}")
    return 0


def main():
    args = sys.argv[1:]
    if len(args) >= 4 and args[0] == "--convert":
        return command_line(args[1:])
    ctypes.windll.shcore.SetProcessDpiAwareness(1)
    if len(args) == 2 and args[0] == "--selftest":
        import selftest
        return selftest.run(args[1])

    from ui import App

    App(args[0] if len(args) == 1 and os.path.isfile(args[0]) else None).mainloop()
    return 0


if __name__ == "__main__":
    sys.exit(main())
