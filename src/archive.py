"""Mengekstrak hanya file PDF dari arsip ke folder sementara."""
import os
import shutil
import subprocess
import zipfile
from pathlib import Path

from converter import ConvertError

EXTENSIONS = (".zip", ".rar", ".7z")
MAX_FILES = 500
MAX_BYTES = 2 * 1024 ** 3


def is_archive(path):
    return Path(path).suffix.lower() in EXTENSIONS


def extract(archive, destination):
    """Kembalikan daftar (nama di arsip, jalur hasil ekstrak), terurut menurut nama."""
    archive, destination = Path(archive).resolve(), Path(destination)
    destination.mkdir(parents=True, exist_ok=True)
    reader = _extract_zip if archive.suffix.lower() == ".zip" else _extract_with_tool
    found = reader(archive, destination)
    if not found:
        raise ConvertError("Tidak ada file PDF di dalam arsip ini.")
    return sorted(found, key=lambda item: item[0].lower())


def _extract_zip(archive, destination):
    found, total = [], 0
    with zipfile.ZipFile(archive) as bundle:
        for entry in bundle.infolist():
            if entry.is_dir() or not entry.filename.lower().endswith(".pdf"):
                continue
            total += entry.file_size
            _check_limits(len(found) + 1, total)
            # Jalur di dalam arsip tidak dipakai untuk menulis, hanya nama filenya.
            name = entry.filename.replace("\\", "/").split("/")[-1]
            name = "".join("_" if c in '<>:"|?*' or ord(c) < 32 else c for c in name)
            folder = destination / str(len(found))
            folder.mkdir()
            try:
                with bundle.open(entry) as source, open(folder / name, "wb") as target:
                    shutil.copyfileobj(source, target)
            except (RuntimeError, NotImplementedError, zipfile.BadZipFile):
                raise ConvertError("Arsip tidak bisa dibaca. Arsip berkata sandi belum didukung.") from None
            found.append((entry.filename, folder / name))
    return found


def _extract_with_tool(archive, destination):
    """RAR dan 7z dibaca tar.exe bawaan Windows, atau 7-Zip / WinRAR bila tar tidak sanggup."""
    system = Path(os.environ.get("SystemRoot", r"C:\Windows"), "System32")
    programs = Path(os.environ.get("ProgramFiles", r"C:\Program Files"))
    tools = [
        (system / "tar.exe", lambda d: ["-xf", str(archive), "-C", str(d), "--include", "*.[pP][dD][fF]"]),
        (programs / "7-Zip" / "7z.exe", lambda d: ["x", "-r", "-y", "-p-", f"-o{d}", str(archive), "*.pdf"]),
        (programs / "WinRAR" / "UnRAR.exe", lambda d: ["x", "-r", "-y", "-p-", str(archive), "*.pdf", f"{d}\\"]),
    ]
    for attempt, (exe, arguments) in enumerate(tools):
        if not exe.is_file():
            continue
        # Tiap percobaan memakai folder baru supaya sisa ekstrak gagal tidak ikut terbaca.
        folder = destination / f"x{attempt}"
        folder.mkdir()
        try:
            # stdin ditutup agar permintaan kata sandi langsung gagal, bukan menunggu.
            done = subprocess.run([str(exe), *arguments(folder)], stdin=subprocess.DEVNULL,
                                  capture_output=True, timeout=300, creationflags=subprocess.CREATE_NO_WINDOW)
        except subprocess.TimeoutExpired:
            continue
        if done.returncode != 0:
            # tar menganggap "tidak ada yang cocok" sebagai kegagalan; itu berarti arsip tanpa PDF.
            if b"Not found in archive" in done.stderr and b"ncrypt" not in done.stderr:
                return []
            continue
        files = [p for p in folder.rglob("*") if p.is_file() and p.suffix.lower() == ".pdf"]
        _check_limits(len(files), sum(p.stat().st_size for p in files))
        return [(str(p.relative_to(folder)), p) for p in files]
    raise ConvertError("Arsip tidak bisa diekstrak. Arsip berkata sandi belum didukung; "
                       "untuk format lain pasang 7-Zip.")


def _check_limits(files, size):
    if files > MAX_FILES or size > MAX_BYTES:
        raise ConvertError("Arsip terlalu besar (maksimal 500 PDF atau 2 GB).")
