"""Memeriksa rilis terbaru di GitHub dan mengganti exe yang sedang berjalan."""
import hashlib
import json
import os
import subprocess
import sys
import urllib.request

try:
    from build_info import REPOSITORY, VERSION
except ImportError:  # dijalankan dari sumber, belum di-build
    REPOSITORY, VERSION = "", "0.0.0"

EXE, HASH = "PdfCAD.exe", "PdfCAD.exe.sha256"


def _version(text):
    parts = [int(p) for p in text.lstrip("v").split(".")]
    return tuple((parts + [0, 0, 0])[:3])


def _read(url):
    request = urllib.request.Request(url, headers={"User-Agent": "PdfCAD-Updater"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return response.read()


def check():
    """Kembalikan (versi, url exe, url hash), atau None bila tidak ada versi lebih baru."""
    if not REPOSITORY:
        return None
    release = json.loads(_read(f"https://api.github.com/repos/{REPOSITORY}/releases/latest"))
    try:
        latest = _version(release["tag_name"])
    except ValueError:
        return None
    if latest <= _version(VERSION):
        return None
    assets = {a["name"]: a["browser_download_url"] for a in release["assets"]}
    # Hanya unduh dari rilis repositori ini.
    prefix = f"https://github.com/{REPOSITORY}/releases/download/".lower()
    if not all(assets.get(name, "").lower().startswith(prefix) for name in (EXE, HASH)):
        return None
    return ".".join(map(str, latest)), assets[EXE], assets[HASH]


def can_install():
    # Saat dijalankan dari sumber, sys.executable adalah python.exe dan tidak boleh diganti.
    return getattr(sys, "frozen", False)


def install(exe_url, hash_url):
    if not can_install():
        raise RuntimeError("Pembaruan hanya bisa dipasang pada versi .exe.")
    exe = sys.executable
    fresh, old = exe + ".new", exe + ".old"
    data = _read(exe_url)
    expected = _read(hash_url).split()[0].decode("ascii").lower()
    if hashlib.sha256(data).hexdigest() != expected:
        raise RuntimeError("File pembaruan rusak (hash tidak cocok).")
    with open(fresh, "wb") as out:
        out.write(data)

    # Windows mengizinkan exe yang sedang berjalan diganti nama, tetapi tidak ditimpa.
    if os.path.exists(old):
        os.remove(old)
    os.rename(exe, old)
    try:
        os.rename(fresh, exe)
    except OSError:
        os.rename(old, exe)
        raise
    # Proses baru harus mengekstrak dirinya sendiri, bukan memakai folder milik proses lama.
    subprocess.Popen([exe], env={**os.environ, "PYINSTALLER_RESET_ENVIRONMENT": "1"})


def remove_old_version():
    if can_install():
        try:
            os.remove(sys.executable + ".old")
        except OSError:
            pass
