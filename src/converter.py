"""Konversi halaman PDF ke DWG/DXF. Semua pekerjaan CAD dilakukan AutoCAD Core Console."""
import glob
import math
import os
import shutil
import subprocess
import tempfile
from dataclasses import dataclass
from pathlib import Path

# Bingkai yang menempel di tepi area tidak boleh ikut terpilih.
INSET_MM = 0.7
SAVED_VARS = '"PDFIMPORTFILTER" "PDFIMPORTMODE" "PDFIMPORTIMAGEPATH" "CMDDIA" "FILEDIA"'


class ConvertError(Exception):
    pass


@dataclass
class Area:
    """Milimeter kertas, titik nol di kiri bawah halaman."""
    left: float
    bottom: float
    right: float
    top: float


@dataclass
class Page:
    number: int
    ink: Area
    area: Area = None  # None berarti frame dan kop dipertahankan


def find_autocad():
    root = os.environ.get("ProgramFiles", r"C:\Program Files")
    hits = sorted(glob.glob(os.path.join(root, "Autodesk", "AutoCAD *", "accoreconsole.exe")), key=str.lower)
    if not hits:
        raise ConvertError("AutoCAD tidak ditemukan. Butuh AutoCAD 2017 atau lebih baru.")
    return hits[-1]


def convert(pdf, page, target, scale=1.0):
    target = Path(target).resolve()
    extension = _extension(target)
    with tempfile.TemporaryDirectory(prefix="pdfcad_", ignore_cleanup_errors=True) as work:
        result = Path(work, "result" + extension)
        folder = _ascii(target.stem) + "_images"
        _convert_page(Path(work), pdf, page, result, folder, target.parent / folder, None, scale)
        shutil.copyfile(result, target)


def convert_merged(pdf, pages, target, scale, progress):
    """Semua halaman dalam satu gambar, disusun dalam kisi. Kembalikan daftar halaman yang gagal."""
    target = Path(target).resolve()
    extension = _extension(target)
    with tempfile.TemporaryDirectory(prefix="pdfcad_", ignore_cleanup_errors=True) as work:
        image_root = _ascii(target.stem) + "_images"
        destination = target.parent / image_root
        parts, boxes, failed = [], [], []
        for index, page in enumerate(pages, 1):
            progress(f"Mengonversi halaman {page.number} ({index} dari {len(pages)})...")
            # Gambar tiap halaman diberi folder dan nama sendiri supaya tidak saling menimpa.
            key = f"p{page.number:03d}"
            folder = Path(work, key)
            folder.mkdir()
            part = folder / "page.dwg"
            try:
                boxes.append(_convert_page(folder, pdf, page, part, f"{image_root}\\{key}",
                                           destination / key, key + "_", scale))
                parts.append(part)
            except ConvertError as error:
                failed.append(f"Halaman {page.number}: {error}")
        if not parts:
            raise ConvertError(failed[0] if failed else "Tidak ada halaman untuk diekspor.")

        progress(f"Menggabungkan {len(parts)} halaman menjadi satu file...")
        _merge(Path(work), parts, boxes, target, extension)
        return failed


def _convert_page(work, pdf, page, result, image_folder, image_destination, name_prefix, scale):
    """Konversi satu halaman; kembalikan batas gambar [minX, minY, maxX, maxY]."""
    source = work / "in.pdf"
    shutil.copyfile(pdf, source)
    image_list = work / "images.txt"
    box_file = work / "box.txt"
    log = _run(work, _page_script(source, page, result, image_list, box_file, image_folder,
                                  name_prefix, work / "images", scale))
    if not result.exists() or not box_file.exists():
        _fail(log, f"Halaman {page.number} gagal dikonversi.")
    _copy_images(image_list, image_destination)
    return [float(v) for v in box_file.read_text().split()]


def _merge(work, parts, boxes, target, extension):
    cell_width = max(b[2] - b[0] for b in boxes) * 1.08
    cell_height = max(b[3] - b[1] for b in boxes) * 1.08
    columns = math.ceil(math.sqrt(len(parts)))
    result = work / ("merged" + extension)

    # INSUNITS 0 agar AutoCAD tidak mengubah ukuran halaman saat disisipkan.
    lines = ['(setq old (getvar "FILEDIA"))', '(setvar "FILEDIA" 0)', '(setvar "INSUNITS" 0)']
    for i in range(1, len(parts)):
        x = boxes[0][0] + (i % columns) * cell_width - boxes[i][0]
        y = boxes[0][1] - (i // columns) * cell_height - boxes[i][1]
        # Awalan * menyisipkan isi gambar sebagai objek biasa, bukan blok.
        lines.append(f'(command "_.-INSERT" "*{_slash(parts[i])}" "_non" "{_number(x)},{_number(y)}" 1 0)')
    lines += ['(setvar "INSUNITS" 4)', "_.ZOOM", "_E", "_.SAVEAS", *_save_options(extension),
              f'"{result}"', '(setvar "FILEDIA" old)', "_.QUIT", "_Y"]

    log = _run(work, lines, parts[0])
    if not result.exists():
        _fail(log, "Penggabungan halaman gagal.")
    shutil.copyfile(result, target)


def _page_script(source, page, result, image_list, box_file, image_folder, name_prefix, image_work, scale):
    ink, area = page.ink, page.area
    lines = [
        f"(setq old (mapcar 'getvar (list {SAVED_VARS})))",
        '(setvar "CMDDIA" 0)',
        '(setvar "FILEDIA" 0)',
        '(setvar "PDFIMPORTFILTER" 0)',
        '(setvar "PDFIMPORTMODE" 14)',
        f'(setvar "PDFIMPORTIMAGEPATH" "{_slash(image_work)}")',
        "_.-PDFIMPORT", "_File", f'"{source}"', str(page.number), "0,0", "1", "0",
        "_.ZOOM", "_E",
        # Satuan hasil impor tergantung PDF-nya, jadi posisi pada halaman dipetakan lewat
        # batas isi: batas tinta di pratinjau sama dengan batas gambar di AutoCAD.
        '(setq emin (getvar "EXTMIN") emax (getvar "EXTMAX"))',
        f"(setq kx (/ (- (car emax) (car emin)) {_number(ink.right - ink.left)}) "
        f"ky (/ (- (cadr emax) (cadr emin)) {_number(ink.top - ink.bottom)}))",
        # PDFIMPORT 2018 mengubah sebagian titik sangat kecil menjadi garis panjang ke arah titik nol:
        # titik 1 dan 3 sama, titik 2 hampir sama, ujungnya tepat setengah koordinat titik 2.
        "(setq s (ssget \"_X\" '((0 . \"LWPOLYLINE\") (90 . 4) (410 . \"Model\"))) junk (ssadd) i 0)",
        "(if s (repeat (sslength s) (setq e (ssname s i) v nil i (1+ i)) (foreach x (entget e) (if (= (car x) 10) (setq v (cons (cdr x) v)))) (setq v (reverse v) a (car v)) (if (and (equal a (cadr v) 0.05) (equal a (caddr v) 1e-6) (equal (cadddr v) (list (/ (car (cadr v)) 2.0) (/ (cadr (cadr v)) 2.0)) 1e-3) (> (distance a (cadddr v)) 1e-2)) (ssadd e junk))))",
        '(if (> (sslength junk) 0) (command "_.ERASE" junk ""))',
    ]

    if area:
        def point(x, y):
            return (f"(list (+ (car emin) (* kx {_number(x - ink.left)})) "
                    f"(+ (cadr emin) (* ky {_number(y - ink.bottom)})))")

        p1 = point(area.left + INSET_MM, area.bottom + INSET_MM)
        p2 = point(area.right - INSET_MM, area.top - INSET_MM)
        # Sisakan objek yang menyentuh area. Gambar raster hanya terpilih lewat tepinya,
        # jadi raster juga disisakan bila titik tengahnya ada di dalam area.
        lines += [
            f"(setq p1 {p1} p2 {p2} all (ssget \"_X\" '((410 . \"Model\"))) keep (ssget \"_C\" p1 p2) i 0)",
            "(if (and all keep) (repeat (sslength keep) (ssdel (ssname keep i) all) (setq i (1+ i))))",
            "(defun mid (d) (mapcar '(lambda (o u v) (+ o (/ (+ (* u (car (cdr (assoc 13 d)))) (* v (cadr (cdr (assoc 13 d))))) 2.0))) (cdr (assoc 10 d)) (cdr (assoc 11 d)) (cdr (assoc 12 d))))",
            '(if all (progn (setq i (1- (sslength all))) (while (>= i 0) (setq e (ssname all i) d (entget e)) (if (= (cdr (assoc 0 d)) "IMAGE") (progn (setq c (mid d)) (if (and (> (car c) (car p1)) (< (car c) (car p2)) (> (cadr c) (cadr p1)) (< (cadr c) (cadr p2))) (ssdel e all)))) (setq i (1- i)))))',
            '(if (and all (> (sslength all) 0)) (command "_.ERASE" all ""))',
        ]

    relative = image_folder.replace("\\", "\\\\")
    lines += [
        # PDF yang tidak membawa skala ukur masuk dalam inci; samakan ke milimeter.
        f"(setq total (* (if (< (max kx ky) 0.1) 25.4 1.0) {_number(scale)}))",
        '(if (not (equal total 1.0 1e-9)) (command "_.SCALE" "_ALL" "" "_non" "0,0" total "_.ZOOM" "_E"))',
        # Lepaskan definisi raster yang objeknya sudah terhapus (logo di kop).
        "(setq s (ssget \"_X\" '((0 . \"IMAGE\"))) used nil i 0 names nil)",
        "(if s (repeat (sslength s) (setq used (cons (cdr (assoc 340 (entget (ssname s i)))) used) i (1+ i))))",
        "(foreach x (dictsearch (namedobjdict) \"ACAD_IMAGE_DICT\") (cond ((= (car x) 3) (setq n (cdr x))) ((and (member (car x) '(350 360)) (not (member (cdr x) used))) (setq names (cons n names)))))",
        '(foreach n names (command "_.-IMAGE" "_Detach" n))',
        # Tautan raster dibuat relatif supaya file CAD bisa dipindahkan bersama foldernya.
        f"(setq f (open \"{_slash(image_list)}\" \"w\") s (ssget \"_X\" '((0 . \"IMAGE\"))) i 0)",
        '(if s (repeat (sslength s) (setq def (cdr (assoc 340 (entget (ssname s i)))) d (entget def) path (cdr (assoc 1 d))) (if (/= (substr path 1 1) ".") (progn (write-line path f) (entmod (subst (cons 1 (strcat ".\\\\'
        + relative
        + '\\\\" (vl-filename-base path) (vl-filename-extension path))) (assoc 1 d) d)))) (setq i (1+ i))))',
        "(close f)",
    ]

    if name_prefix:
        # Nama definisi gambar harus unik saat halaman digabung.
        lines += [
            '(setq dict (cdr (assoc -1 (dictsearch (namedobjdict) "ACAD_IMAGE_DICT"))) names nil)',
            "(if dict (foreach x (entget dict) (if (= (car x) 3) (setq names (cons (cdr x) names)))))",
            f'(foreach n names (dictrename dict n (strcat "{name_prefix}" n)))',
        ]

    lines += [
        "_.ZOOM", "_E",
        f'(setq f (open "{_slash(box_file)}" "w") emin (getvar "EXTMIN") emax (getvar "EXTMAX"))',
        '(write-line (strcat (rtos (car emin) 2 6) " " (rtos (cadr emin) 2 6) " " (rtos (car emax) 2 6) " " (rtos (cadr emax) 2 6)) f)',
        "(close f)",
        "_.SAVEAS", *_save_options(result.suffix.lower()), f'"{result}"',
        f"(mapcar 'setvar (list {SAVED_VARS}) old)",
        "_.QUIT", "_Y",
    ]
    return lines


def _run(work, lines, drawing=None):
    script = work / "run.scr"
    script.write_text("\n".join(lines) + "\n", encoding="mbcs")
    command = [find_autocad()]
    if drawing:
        command += ["/i", str(drawing)]
    command += ["/s", str(script)]
    try:
        done = subprocess.run(command, capture_output=True, timeout=600, cwd=work,
                              stdin=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
    except subprocess.TimeoutExpired:
        raise ConvertError("AutoCAD tidak selesai dalam 10 menit.") from None
    return done.stdout.decode("utf-16-le", errors="ignore")


def _copy_images(image_list, destination):
    if not image_list.exists():
        return
    for line in image_list.read_text(encoding="mbcs").splitlines():
        path = Path(line)
        if line and path.is_file():
            destination.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, destination / path.name)


def _fail(log, message):
    saved = Path(tempfile.gettempdir(), "pdfcad_log.txt")
    saved.write_text(log, encoding="utf-8")
    raise ConvertError(f"{message} Log: {saved}")


def _extension(target):
    extension = target.suffix.lower()
    if extension not in (".dwg", ".dxf"):
        raise ConvertError("Format keluaran harus .dwg atau .dxf.")
    return extension


def _save_options(extension):
    return ["DXF", "16"] if extension == ".dxf" else ["2018"]


def _number(value):
    return f"{value:.4f}".rstrip("0").rstrip(".")


def _slash(path):
    return str(path).replace("\\", "/")


def _ascii(name):
    """Nama folder gambar ditulis ke skrip AutoCAD, jadi hanya karakter aman."""
    return "".join(c if c.isascii() and (c.isalnum() or c in "-_. ") else "_" for c in name)
